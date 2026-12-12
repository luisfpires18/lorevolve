using System.Text.RegularExpressions;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Media;

namespace LorEvolve.Api.Features.Restore;

/// <summary>
/// One picture that passed validation: what the writer needs to store it again under new ids. The
/// thumbnail is already cut, by the same gate an upload goes through; the original is read back out
/// of the archive when it is written, so it is never held here.
/// </summary>
internal sealed record ValidatedImage(
    Guid EntityId,
    string MediaPath,
    string ContentType,
    string Extension,
    int Width,
    int Height,
    long ByteSize,
    byte[] Thumbnail);

/// <summary>
/// One map's picture that passed validation (issue #52): what the writer needs to store it again under new ids, with the
/// display copy already fitted by the same gate an upload goes through. Keyed by the map's id in the file.
/// </summary>
internal sealed record ValidatedMapImage(
    Guid MapId,
    string MediaPath,
    string ContentType,
    string Extension,
    int Width,
    int Height,
    long ByteSize,
    byte[] Display);

/// <summary>
/// A backup that can be restored: the payload in the current shape (<see cref="BackupNormalization"/>),
/// every picture proven readable, and what the author is shown before they commit to it.
/// </summary>
internal sealed record RestorableBackup(
    int FormatVersion,
    DateTime GeneratedAt,
    UniverseBackupPayload Payload,
    IReadOnlyDictionary<Guid, ValidatedImage> Images,
    int RecordCount,
    BackupPreviewCounts Counts,
    ValidatedImage? Artwork = null,
    IReadOnlyDictionary<Guid, ValidatedImage>? AppearanceImages = null,
    IReadOnlyDictionary<Guid, ValidatedMapImage>? MapImages = null,
    IReadOnlyDictionary<(Guid EntityId, Guid FieldId), ValidatedImage>? FieldImages = null);

/// <summary>
/// Decides whether a parsed backup can be reconstructed, without writing anything anywhere.
///
/// <para><b>Structural, not semantic.</b> Every check here is one the destination already depends on:
/// an id is unique, a reference resolves to something of the right kind in the same file, an enum is
/// one LorEvolve knows, text fits its column, a unique index would not be broken, a document is one the
/// article editor may render, two live rows do not claim one place. Nothing is judged for sense - no
/// relationship read from its name, no era guessed from a label, no Canon re-decided - because a
/// fictional world that looks inconsistent is still the author's world.</para>
///
/// <para><b>Everything a reference could reach is in the file.</b> Every id the writer will translate
/// has to be listed here first, so no restored row can point at anything outside the universe being
/// created - not at the universe the backup came from, not at another account's. A reference to
/// something the file does not hold is refused rather than dropped.</para>
///
/// <para><b>Stored history is the exception, deliberately.</b> An entry version records the ids of the
/// field, option, era and entry it showed at the time, with no key behind them (ADR 0013): the field
/// may since have been deleted. Those ids are not required to resolve, and the writer gives each one
/// a fresh id of its own rather than keeping the source's, so history cannot point outside the
/// restored universe either.</para>
///
/// <para>The pictures are decoded in full - not just identified - and cut into thumbnails by
/// <see cref="ImagePreparation"/>, so a picture that would fail the restore fails the validation.</para>
/// </summary>
internal static partial class BackupValidation
{
    public static async Task<RestorableBackup> ValidateAsync(OpenedBackup opened, CancellationToken cancellationToken)
    {
        var version = opened.Backup.FormatVersion;
        var projected = BackupNormalization.Project(opened.Backup.Payload, version);

        var issues = new BackupIssueList();
        new ContentChecks(projected, version, issues, opened).Run();
        issues.ThrowIfAny();

        var payload = BackupNormalization.Normalize(projected, version);
        var records = CountRecords(payload);

        if (records > BackupRestoreLimits.MaxRecords)
        {
            throw BackupRejectedException.One(
                BackupRejection.TooLarge,
                BackupIssueCodes.TooLarge,
                $"This backup holds {records:N0} records. LorEvolve restores at most {BackupRestoreLimits.MaxRecords:N0} at once.");
        }

        var images = await CheckImagesAsync(payload, opened, issues, cancellationToken);
        var appearanceImages = await CheckAppearanceImagesAsync(payload, opened, issues, cancellationToken);
        var artwork = await CheckArtworkAsync(payload.Universe, opened, issues, cancellationToken);
        var mapImages = await CheckMapImagesAsync(payload, opened, issues, cancellationToken);
        var fieldImages = await CheckFieldImagesAsync(payload, opened, issues, cancellationToken);
        await CheckFieldAudiosAsync(payload, opened, issues, cancellationToken);
        issues.ThrowIfAny();

        return new RestorableBackup(
            version,
            opened.Backup.GeneratedAt,
            payload,
            images,
            records,
            BackupPreviewCounts.Of(payload, images.Count + appearanceImages.Count + fieldImages.Count),
            artwork,
            appearanceImages,
            mapImages,
            fieldImages);
    }

    internal static string Entry(BackupEntity entity) => $"the entry {Quote(entity.Name)}";

    internal static string Quote(string? text) =>
        text is null ? "(unnamed)" : text.Length <= 60 ? $"\"{text}\"" : $"\"{text[..57]}...\"";

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    internal static partial Regex AccentColorPattern();

    [GeneratedRegex("^[0-9a-f]{64}$")]
    internal static partial Regex FingerprintPattern();
}
