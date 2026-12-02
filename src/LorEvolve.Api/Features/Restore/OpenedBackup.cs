using System.IO.Compression;
using LorEvolve.Api.Features.Export;

namespace LorEvolve.Api.Features.Restore;

/// <summary>
/// One uploaded backup, opened and parsed: the document, and a way to read each picture beside it.
/// Nothing has been decided about whether its content can be restored - that is
/// <see cref="BackupValidation"/>'s - only that it is a readable LorEvolve backup of a version this
/// build knows.
///
/// Pictures are read one at a time and only on request, each against its own bound, so holding
/// one of these costs the document and nothing more.
/// </summary>
internal sealed class OpenedBackup(
    UniverseBackup backup,
    ZipArchive? archive,
    IReadOnlyDictionary<string, ZipArchiveEntry> media) : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    private long _mediaBytesRead;

    public UniverseBackup Backup { get; } = backup;

    /// <summary>Every file in the archive other than the document and directory entries, by exact path.</summary>
    public IReadOnlyCollection<string> MediaPaths => (IReadOnlyCollection<string>)media.Keys;

    /// <summary>The size the archive declares for a file, or null when it holds no such file.</summary>
    public long? MediaLength(string path) => media.TryGetValue(path, out var entry) ? entry.Length : null;

    /// <summary>
    /// The bytes of one picture, exactly as stored. Bounded by the archive's own declared size and
    /// by <see cref="BackupRestoreLimits.MaxMediaBytes"/>, whichever is smaller - so an entry that
    /// inflates beyond what it claims is refused rather than followed.
    ///
    /// <see cref="ZipArchive"/> is not safe for concurrent reads, so reads queue here; decoding and
    /// storing what was read is the caller's and may overlap.
    /// </summary>
    public async Task<byte[]> ReadMediaAsync(string path, CancellationToken cancellationToken)
    {
        if (archive is null || !media.TryGetValue(path, out var entry))
        {
            throw BackupRejectedException.One(
                BackupRejection.Damaged,
                BackupIssueCodes.MissingMedia,
                "A picture the backup names is not in the archive.");
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var bytes = await BackupArchiveReader.ReadEntryAsync(entry, BackupRestoreLimits.MaxMediaBytes, cancellationToken);

            if (Interlocked.Add(ref _mediaBytesRead, bytes.Length) > BackupRestoreLimits.MaxUncompressedBytes)
            {
                throw BackupArchiveReader.TooLarge();
            }

            return bytes;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        archive?.Dispose();
        _gate.Dispose();
    }
}
