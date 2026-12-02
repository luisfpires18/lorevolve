using System.IO.Compression;
using LorEvolve.Api.Features.Export;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The archive entries <see cref="BackupArchiveReader"/> reads: the inventory, safe names and bounded reads.</summary>
internal static partial class BackupArchiveReader
{
    /// <summary>
    /// Every entry's name, kind and declared size, checked before anything is read. Returns the
    /// document and the other files; directory entries - which some tools add when re-zipping -
    /// are allowed and ignored.
    /// </summary>
    private static (ZipArchiveEntry? Document, Dictionary<string, ZipArchiveEntry> Media) Inventory(ZipArchive archive)
    {
        System.Collections.ObjectModel.ReadOnlyCollection<ZipArchiveEntry> entries;
        try
        {
            entries = archive.Entries;
        }
        catch (InvalidDataException)
        {
            throw Damaged("The archive's table of contents could not be read. It may be incomplete or damaged.");
        }

        if (entries.Count > BackupRestoreLimits.MaxArchiveEntries)
        {
            throw BackupRejectedException.One(
                BackupRejection.TooLarge,
                BackupIssueCodes.TooLarge,
                $"The archive holds more files than a LorEvolve backup can - at most {BackupRestoreLimits.MaxArchiveEntries - 1:N0} pictures and its backup.json.");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var media = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        ZipArchiveEntry? document = null;
        long declared = 0;

        foreach (var entry in entries)
        {
            var name = entry.FullName;

            if (!IsSafeName(name) || IsLink(entry))
            {
                throw BackupRejectedException.One(
                    BackupRejection.Unsafe,
                    BackupIssueCodes.UnsafeEntry,
                    "The archive holds a file with a path LorEvolve will not read, such as one that is absolute, climbs out of the archive or is a link. LorEvolve never writes one.");
            }

            if (!names.Add(name))
            {
                throw BackupRejectedException.One(
                    BackupRejection.Unsafe,
                    BackupIssueCodes.UnsafeEntry,
                    "The archive lists the same file twice, so which copy is the real one cannot be told.");
            }

            if (name.EndsWith('/'))
            {
                if (entry.Length != 0)
                {
                    throw BackupRejectedException.One(
                        BackupRejection.Unsafe,
                        BackupIssueCodes.UnsafeEntry,
                        "The archive holds a folder entry with content in it.");
                }

                continue;
            }

            if (entry.IsEncrypted)
            {
                throw Damaged("The archive is encrypted. LorEvolve backups never are.");
            }

            var bound = name == BackupArchive.DocumentPath
                ? BackupRestoreLimits.MaxDocumentBytes
                : BackupRestoreLimits.MaxMediaBytes;

            if (entry.Length < 0 || entry.Length > bound)
            {
                throw TooLarge();
            }

            declared += entry.Length;
            if (declared > BackupRestoreLimits.MaxUncompressedBytes)
            {
                throw TooLarge();
            }

            if (name == BackupArchive.DocumentPath)
            {
                document = entry;
            }
            else
            {
                media[name] = entry;
            }
        }

        return (document, media);
    }

    /// <summary>
    /// A relative path of plain segments: no drive, no root, no backslash, no control character,
    /// no empty, <c>.</c> or <c>..</c> segment, and a folder entry only by its trailing slash.
    /// </summary>
    internal static bool IsSafeName(string name)
    {
        if (name.Length == 0 || name.Length > BackupRestoreLimits.MaxEntryNameLength)
        {
            return false;
        }

        foreach (var character in name)
        {
            if (char.IsControl(character) || character is '\\' or ':')
            {
                return false;
            }
        }

        var path = name.EndsWith('/') ? name[..^1] : name;

        if (path.Length == 0)
        {
            return false;
        }

        foreach (var segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or "..")
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A Unix symbolic link, as a ZIP made on Linux or macOS marks one in its external attributes.</summary>
    private static bool IsLink(ZipArchiveEntry entry) => ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000;

    /// <summary>
    /// One entry's bytes, read into memory and never onto disk. The entry must yield exactly the
    /// size it declares: fewer is a truncated file, and more - checked by asking for one byte past
    /// the end - is an entry that inflates beyond its header, which is refused before it is followed.
    /// </summary>
    internal static async Task<byte[]> ReadEntryAsync(ZipArchiveEntry entry, long bound, CancellationToken cancellationToken)
    {
        if (entry.Length > bound)
        {
            throw TooLarge();
        }

        var bytes = new byte[entry.Length];

        try
        {
            await using var stream = entry.Open();
            await stream.ReadExactlyAsync(bytes, cancellationToken);

            var probe = new byte[1];
            if (await stream.ReadAsync(probe, cancellationToken) != 0)
            {
                throw Damaged("A file in the archive is larger than the archive says it is.");
            }
        }
        catch (EndOfStreamException)
        {
            throw Damaged("A file in the archive is shorter than the archive says it is. The backup may be incomplete.");
        }
        catch (InvalidDataException)
        {
            throw Damaged("A file in the archive could not be read. The backup may be damaged.");
        }

        return bytes;
    }
}
