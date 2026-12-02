using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using LorEvolve.Api.Features.Export;

namespace LorEvolve.Api.Features.Restore;

/// <summary>
/// Opens an uploaded file as a LorEvolve backup, treating every byte of it as hostile.
///
/// <para><b>Nothing is extracted.</b> No entry is ever written to a filesystem, so no entry's name is
/// ever used to build a path, and a name that climbs out of the archive has nowhere to climb to.
/// Names are still checked - a backup LorEvolve wrote has a precise layout, and an archive carrying
/// <c>../</c>, an absolute path or a symbolic link was not written by LorEvolve - but the defence is
/// that bytes are only ever read into memory, each against a bound.</para>
///
/// <para><b>Sizes are checked against what is read, not what is declared.</b> The table of contents
/// is counted from its end record before the platform reads it, each entry's declared size must
/// be within its bound before a byte is inflated, and every read stops one byte past the declared
/// size - so a decompression bomb, a lying header and a truncated entry all fail the same way,
/// early and with nothing allocated beyond the limit.</para>
///
/// <para><b>The version is read before the shape.</b> The envelope's <c>format</c> and
/// <c>formatVersion</c> are read with a forward-only reader first, so a file from a newer LorEvolve is
/// told it is newer rather than that it is damaged - its payload may not parse as this build's
/// records at all.</para>
///
/// <para>The platform's ZIP support is enough: stored and deflated entries, ZIP64, no encryption.
/// Anything else it cannot open is a damaged backup, which is what it would be to any LorEvolve.</para>
/// </summary>
internal static partial class BackupArchiveReader
{
    private static readonly byte[] ZipLocalHeader = [0x50, 0x4b, 0x03, 0x04];

    private static readonly byte[] ZipEmptyArchive = [0x50, 0x4b, 0x05, 0x06];

    /// <summary>The export's own options, with a depth bound and no room for a doubled property.</summary>
    private static readonly JsonSerializerOptions ReadOptions = new(UniverseBackupJson.Options)
    {
        MaxDepth = BackupRestoreLimits.MaxJsonDepth,
        AllowDuplicateProperties = false,
    };

    public static async Task<OpenedBackup> OpenAsync(Stream file, CancellationToken cancellationToken)
    {
        if (file.Length > BackupRestoreLimits.MaxUploadBytes)
        {
            throw TooLarge();
        }

        var head = new byte[4];
        file.Position = 0;
        var headLength = await file.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken);
        file.Position = 0;

        if (headLength == 4 && (head.AsSpan().SequenceEqual(ZipLocalHeader) || head.AsSpan().SequenceEqual(ZipEmptyArchive)))
        {
            return await OpenArchiveAsync(file, cancellationToken);
        }

        if (headLength > 0 && LooksLikeJson(head.AsSpan(0, headLength)))
        {
            return await OpenDocumentAsync(file, cancellationToken);
        }

        throw NotABackup();
    }

    // ---------- Archive ----------

    private static async Task<OpenedBackup> OpenArchiveAsync(Stream file, CancellationToken cancellationToken)
    {
        CheckTableOfContents(file);

        ZipArchive archive;
        try
        {
            archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException)
        {
            throw Damaged("The archive could not be opened. It may be incomplete or damaged.");
        }

        try
        {
            var (document, media) = Inventory(archive);

            if (document is null)
            {
                throw Damaged("The archive holds no backup.json, so it is not a complete LorEvolve backup.");
            }

            var bytes = await ReadEntryAsync(document, BackupRestoreLimits.MaxDocumentBytes, cancellationToken);
            var backup = Parse(bytes, isArchive: true);

            return new OpenedBackup(backup, archive, media);
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reads the ZIP's end record - never more than the last 65,557 bytes - and refuses an archive
    /// whose table of contents is too long before the platform allocates an entry for each line of it.
    /// </summary>
    private static void CheckTableOfContents(Stream file)
    {
        const int EndRecordSize = 22;
        const int Zip64LocatorSize = 20;
        const int Zip64RecordSize = 56;

        var length = file.Length;
        if (length < EndRecordSize)
        {
            throw Damaged("The archive is incomplete.");
        }

        var tailLength = (int)Math.Min(length, EndRecordSize + ushort.MaxValue);
        var tail = new byte[tailLength];
        file.Position = length - tailLength;
        file.ReadExactly(tail);

        var at = -1;
        for (var index = tailLength - EndRecordSize; index >= 0; index--)
        {
            if (tail[index] == 0x50 && tail[index + 1] == 0x4b && tail[index + 2] == 0x05 && tail[index + 3] == 0x06)
            {
                at = index;
                break;
            }
        }

        if (at < 0)
        {
            throw Damaged("The archive is incomplete: its table of contents is missing.");
        }

        ulong entries = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(at + 10));
        ulong directoryBytes = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(at + 12));

        if (entries == ushort.MaxValue || directoryBytes == uint.MaxValue)
        {
            // ZIP64: the real numbers are in a second record the locator just before this one points at.
            var locatorAt = length - tailLength + at - Zip64LocatorSize;
            if (locatorAt < 0)
            {
                throw Damaged("The archive is incomplete: its table of contents is missing.");
            }

            var locator = new byte[Zip64LocatorSize];
            file.Position = locatorAt;
            file.ReadExactly(locator);

            if (BinaryPrimitives.ReadUInt32LittleEndian(locator) != 0x07064b50)
            {
                throw Damaged("The archive is incomplete: its table of contents is missing.");
            }

            var recordAt = BinaryPrimitives.ReadUInt64LittleEndian(locator.AsSpan(8));
            if (recordAt > (ulong)(length - Zip64RecordSize))
            {
                throw Damaged("The archive is incomplete: its table of contents is missing.");
            }

            var record = new byte[Zip64RecordSize];
            file.Position = (long)recordAt;
            file.ReadExactly(record);

            if (BinaryPrimitives.ReadUInt32LittleEndian(record) != 0x06064b50)
            {
                throw Damaged("The archive is incomplete: its table of contents is missing.");
            }

            entries = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(32));
            directoryBytes = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(40));
        }

        file.Position = 0;

        if (entries > BackupRestoreLimits.MaxArchiveEntries || directoryBytes > BackupRestoreLimits.MaxCentralDirectoryBytes)
        {
            throw BackupRejectedException.One(
                BackupRejection.TooLarge,
                BackupIssueCodes.TooLarge,
                $"The archive holds more files than a LorEvolve backup can - at most {BackupRestoreLimits.MaxArchiveEntries - 1:N0} pictures and its backup.json.");
        }
    }
}
