using System.IO.Compression;
using System.Text.Json;
using LorEvolve.Api.Features.Export;

namespace LorEvolve.Api.Features.Restore;

/// <summary>A single-document backup and the parse every backup ends in, for <see cref="BackupArchiveReader"/>.</summary>
internal static partial class BackupArchiveReader
{
    // ---------- A single document (versions 1 and 2) ----------

    private static async Task<OpenedBackup> OpenDocumentAsync(Stream file, CancellationToken cancellationToken)
    {
        if (file.Length > BackupRestoreLimits.MaxDocumentBytes)
        {
            throw TooLarge();
        }

        var bytes = new byte[file.Length];
        file.Position = 0;
        await file.ReadExactlyAsync(bytes, cancellationToken);

        return new OpenedBackup(Parse(bytes, isArchive: false), archive: null, new Dictionary<string, ZipArchiveEntry>());
    }

    // ---------- The document ----------

    /// <summary>The envelope first, then - only for a version this build reads - the whole payload.</summary>
    private static UniverseBackup Parse(byte[] bytes, bool isArchive)
    {
        var json = SkipByteOrderMark(bytes);
        var (format, version) = ReadEnvelope(json);

        if (!UniverseBackup.IsKnownFormat(format))
        {
            throw NotABackup();
        }

        if (version is not { } formatVersion)
        {
            throw Damaged("The backup does not say which format version it is.");
        }

        if (formatVersion > BackupFormatSupport.MaxVersion)
        {
            throw BackupRejectedException.One(
                BackupRejection.UnsupportedVersion,
                BackupIssueCodes.UnsupportedVersion,
                $"This backup was made by a newer LorEvolve (format version {formatVersion}). This LorEvolve restores backups up to format version {BackupFormatSupport.MaxVersion}. Update LorEvolve, then try again.");
        }

        if (formatVersion < BackupFormatSupport.MinVersion)
        {
            throw BackupRejectedException.One(
                BackupRejection.UnsupportedVersion,
                BackupIssueCodes.UnsupportedVersion,
                $"Format version {formatVersion} is not a version LorEvolve has ever written, so this backup cannot be restored.");
        }

        if (isArchive && formatVersion < BackupFormatSupport.FirstArchiveVersion)
        {
            throw Damaged($"A format version {formatVersion} backup is a single .json file, but this one is inside an archive. It was not written by LorEvolve.");
        }

        if (!isArchive && formatVersion >= BackupFormatSupport.FirstArchiveVersion)
        {
            throw BackupRejectedException.One(
                BackupRejection.NotABackup,
                BackupIssueCodes.NotABackup,
                "This is the backup.json from inside a LorEvolve backup. Choose the .zip file LorEvolve downloaded instead - it also holds the pictures.");
        }

        UniverseBackup? backup;
        try
        {
            backup = JsonSerializer.Deserialize<UniverseBackup>(json, ReadOptions);
        }
        catch (JsonException exception)
        {
            throw Damaged(exception.Path is { Length: > 0 } path
                ? $"backup.json could not be read: something at {path} is not what a LorEvolve backup holds there."
                : "backup.json could not be read. It may be damaged.");
        }

        if (backup?.Payload is null)
        {
            throw Damaged("backup.json holds no universe.");
        }

        return backup;
    }

    /// <summary>
    /// The two envelope members, read forward-only without building anything. Reading to the end
    /// also proves the whole document is well-formed JSON within the depth bound.
    /// </summary>
    private static (string? Format, int? Version) ReadEnvelope(ReadOnlySpan<byte> json)
    {
        string? format = null;
        int? version = null;

        try
        {
            var reader = new Utf8JsonReader(json, new JsonReaderOptions { MaxDepth = BackupRestoreLimits.MaxJsonDepth });

            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                throw NotABackup();
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString();
                reader.Read();

                if (string.Equals(name, "format", StringComparison.OrdinalIgnoreCase) && reader.TokenType == JsonTokenType.String)
                {
                    format = reader.GetString();
                }
                else if (string.Equals(name, "formatVersion", StringComparison.OrdinalIgnoreCase)
                    && reader.TokenType == JsonTokenType.Number
                    && reader.TryGetInt32(out var number))
                {
                    version = number;
                }
                else
                {
                    reader.Skip();
                }
            }

            if (reader.TokenType != JsonTokenType.EndObject || reader.Read())
            {
                throw new JsonException();
            }
        }
        catch (JsonException)
        {
            if (UniverseBackup.IsKnownFormat(format))
            {
                throw Damaged("backup.json is not complete, well-formed JSON. The backup may be damaged.");
            }

            throw NotABackup();
        }

        return (format, version);
    }

    private static ReadOnlySpan<byte> SkipByteOrderMark(byte[] bytes) =>
        bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? bytes.AsSpan(3) : bytes;

    private static bool LooksLikeJson(ReadOnlySpan<byte> head)
    {
        var start = head.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;

        for (var index = start; index < head.Length; index++)
        {
            var value = head[index];
            if (value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
            {
                continue;
            }

            return value == (byte)'{';
        }

        // Only whitespace in the first bytes: not enough to say, so let the envelope reader decide.
        return head.Length > start;
    }

    private static BackupRejectedException NotABackup() =>
        BackupRejectedException.One(
            BackupRejection.NotABackup,
            BackupIssueCodes.NotABackup,
            "This file is not a LorEvolve backup. Choose the .zip file LorEvolve downloaded from a universe's Settings.");

    internal static BackupRejectedException Damaged(string message) =>
        BackupRejectedException.One(BackupRejection.Damaged, BackupIssueCodes.Damaged, message);

    internal static BackupRejectedException TooLarge() =>
        BackupRejectedException.One(
            BackupRejection.TooLarge,
            BackupIssueCodes.TooLarge,
            $"This backup is larger than LorEvolve restores: at most {BackupRestoreLimits.MaxUploadBytes / (1024 * 1024)} MB as a file, "
                + $"{BackupRestoreLimits.MaxDocumentBytes / (1024 * 1024)} MB of backup.json and {BackupRestoreLimits.MaxMediaBytes / (1024 * 1024)} MB per picture.");
}
