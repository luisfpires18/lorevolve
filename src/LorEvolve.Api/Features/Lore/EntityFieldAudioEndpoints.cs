using System.Security.Claims;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.CanonIntegrity;
using LorEvolve.Api.Features.Media;
using LorEvolve.Api.Features.Storage;
using LorEvolve.Api.Features.Universes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Lore;

/// <summary>
/// The MP3 of one audio field on one entry: set it, read it, remove it. The image field's pipeline
/// (<see cref="EntityFieldImageEndpoints"/>): the server decides what is an MP3, the object is written under a new id before the
/// row names it, growth is held against the universe owner's storage first, and the superseded object is swept only after the
/// commit. Serves Lore and project entries alike. Not versioned: a revision holds no track.
///
///   universes/{universeId}/entities/{entityId}/fields/{fieldId}/{assetId}/audio.mp3
/// </summary>
public static partial class EntityFieldAudioEndpoints
{
    public const long MaxUploadBytes = 20L * 1024 * 1024;

    public const string ContentType = "audio/mpeg";

    private const long RequestBodyCeiling = MaxUploadBytes + 1024 * 1024;

    internal const string LoggerName = "LorEvolve.EntityFieldAudios";

    public static string KeyFor(Guid universeId, Guid entityId, Guid fieldId, Guid assetId) =>
        $"universes/{universeId:D}/entities/{entityId:D}/fields/{fieldId:D}/{assetId:D}/audio.mp3";

    public static IEndpointRouteBuilder MapEntityFieldAudioEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/universes/{universeId:guid}/entities/{entityId:guid}/field-audio/{fieldId:guid}")
            .WithTags("Entity field audio")
            .RequireAuthorization();

        // PUT for the reasons the entry picture's upload gives: a cross-site form cannot send it.
        group.MapPut("/", UploadAsync)
            .WithName("SetEntityFieldAudio")
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(RequestBodyCeiling))
            .WithMetadata(new RequestFormLimitsAttribute { MultipartBodyLengthLimit = RequestBodyCeiling });

        group.MapDelete("/", RemoveAsync).WithName("RemoveEntityFieldAudio");
        group.MapGet("/{assetId:guid}", ReadAsync).WithName("ReadEntityFieldAudio");

        return endpoints;
    }

    /// <summary>
    /// True when the bytes start like an MP3: an ID3v2 tag, or an MPEG audio frame sync (11 set bits). The extension and the
    /// declared content type are never trusted.
    /// </summary>
    internal static bool LooksLikeMp3(ReadOnlySpan<byte> head) =>
        (head.Length >= 3 && head[0] == (byte)'I' && head[1] == (byte)'D' && head[2] == (byte)'3')
        || (head.Length >= 2 && head[0] == 0xFF && (head[1] & 0xE0) == 0xE0);

    /// <summary>Deletes every track of a field that is being deleted and answers their keys, to sweep after the commit.</summary>
    internal static async Task<string[]> DropFieldAsync(LorEvolveDbContext db, Guid fieldId, CancellationToken cancellationToken)
    {
        var tracks = db.EntityFieldAudios.Where(audio => audio.FieldDefinitionId == fieldId);
        var keys = await tracks.Select(audio => audio.ObjectKey).ToListAsync(cancellationToken);
        if (keys.Count == 0)
        {
            return [];
        }

        await tracks.ExecuteDeleteAsync(cancellationToken);
        return [.. keys];
    }

    /// <summary>True when the entry is live in this universe and the field is an unarchived Audio field of its type.</summary>
    internal static async Task<bool> IsAudioFieldOfAsync(
        LorEvolveDbContext db, Guid universeId, Guid entityId, Guid fieldId, CancellationToken cancellationToken) =>
        await FindOwnerAsync(db, universeId, entityId, fieldId, cancellationToken) is not null;

    /// <summary>
    /// An MP3 whose object is already stored becomes the field's track inside the caller's transaction: an approved AI change's
    /// held file. Under the writer lock the entry and field must still be live, the hold is consumed first, and a track already
    /// there is replaced, its key noted for the route to sweep after its commit
    /// (<see cref="EntityFieldImageEndpoints.SweepDroppedAsync"/>). False when the entry or the field is gone: nothing was written.
    /// </summary>
    internal static async Task<bool> AttachStagedAsync(
        LorEvolveDbContext db,
        TimeProvider clock,
        Guid universeId,
        EntityFieldAudio stored,
        StorageHold? hold,
        CancellationToken cancellationToken)
    {
        await using var transaction = await JoinedTransaction.BeginAsync(db, cancellationToken);

        if (await FindOwnerAsync(db, universeId, stored.EntityId, stored.FieldDefinitionId, cancellationToken) is null)
        {
            return false;
        }

        await AccountStorage.ConsumeAsync(db, clock, hold, cancellationToken);
        var current = await db.EntityFieldAudios
            .FirstOrDefaultAsync(audio => audio.EntityId == stored.EntityId && audio.FieldDefinitionId == stored.FieldDefinitionId, cancellationToken);
        if (current is not null)
        {
            db.DroppedFieldImageKeys.Add(current.ObjectKey);
            db.EntityFieldAudios.Remove(current);
            await db.SaveChangesAsync(cancellationToken);
        }

        db.EntityFieldAudios.Add(stored);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>The owner of a live entry of this universe that has an unarchived Audio field applying to its type, or null.</summary>
    private static async Task<string?> FindOwnerAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid entityId,
        Guid fieldId,
        CancellationToken cancellationToken)
    {
        var entry = await db.Entities.AsNoTracking().IgnoreQueryFilters()
            .Where(candidate => candidate.Id == entityId
                && candidate.UniverseId == universeId
                && candidate.DeletedAt == null)
            .Select(candidate => new { candidate.EntityTypeId, candidate.ProjectId, candidate.Universe!.OwnerId })
            .FirstOrDefaultAsync(cancellationToken);

        if (entry is null)
        {
            return null;
        }

        var lineage = await EntityEndpoints.FieldLineageAsync(db, universeId, entry.EntityTypeId, cancellationToken, entry.ProjectId);

        var exists = await db.EntityFieldDefinitions.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(candidate => candidate.Id == fieldId
                && lineage.Contains(candidate.EntityTypeId)
                && candidate.EntityType!.UniverseId == universeId
                && candidate.EntityType.ProjectId == entry.ProjectId
                && candidate.Kind == EntityFieldKind.Audio
                && candidate.ArchivedAt == null,
                cancellationToken);

        return exists ? entry.OwnerId : null;
    }

    private static async Task<IResult> UploadAsync(
        Guid universeId,
        Guid entityId,
        Guid fieldId,
        IFormFile? file,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        IMediaObjectStore store,
        TimeProvider clock,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (await UniverseAccess.DenyAsync(db, universeId, principal, UniverseCapability.EditContent, cancellationToken) is { } denied)
        {
            return denied;
        }

        if (await FindOwnerAsync(db, universeId, entityId, fieldId, cancellationToken) is not { } ownerId)
        {
            return Results.NotFound();
        }

        if (file is null || file.Length == 0)
        {
            return Problems.Field(ImagePreparation.FileField, "Choose an MP3 to upload.");
        }

        if (file.Length > MaxUploadBytes)
        {
            return Problems.Field(ImagePreparation.FileField, $"Audio must be {MaxUploadBytes / (1024 * 1024)} MB or smaller.");
        }

        await using var upload = file.OpenReadStream();
        using var bytes = new MemoryStream();
        await upload.CopyToAsync(bytes, cancellationToken);

        if (!LooksLikeMp3(bytes.GetBuffer().AsSpan(0, (int)Math.Min(bytes.Length, 4))))
        {
            return Problems.Field(ImagePreparation.FileField, "That file is not an MP3.");
        }

        var logger = loggerFactory.CreateLogger(LoggerName);

        var existing = await db.EntityFieldAudios
            .FirstOrDefaultAsync(audio => audio.EntityId == entityId && audio.FieldDefinitionId == fieldId, cancellationToken);
        var replacedAssetId = existing?.AssetId;

        // Only growth is held, measured from the bytes received less the track this one replaces (ADR 0042).
        var growth = bytes.Length - (existing?.ByteSize ?? 0);
        StorageHold? hold = null;

        if (growth > 0)
        {
            hold = await AccountStorage.ReserveAsync(db, clock, ownerId, growth, cancellationToken);

            if (hold is null)
            {
                return StorageQuota.Exceeded(isOwner: ownerId == principal.RequireUserId());
            }
        }

        var committed = false;
        try
        {
            var assetId = Guid.NewGuid();
            var key = KeyFor(universeId, entityId, fieldId, assetId);

            try
            {
                bytes.Position = 0;
                await MediaObjectWrites.PutAllAsync(store, cancellationToken, new PendingMediaObject(key, bytes, ContentType));
            }
            catch (MediaStorageUnavailableException exception)
            {
                return MediaProblem.Unavailable(exception);
            }
            catch (MediaStorageFailedException exception)
            {
                LogStorageFailure(logger, "upload", entityId, exception);
                await MediaObjectWrites.SweepAsync(store, logger, key);
                return MediaProblem.Unavailable(exception);
            }
            catch (Exception)
            {
                await MediaObjectWrites.SweepAsync(store, logger, key);
                throw;
            }

            var stored = existing ?? new EntityFieldAudio
            {
                EntityId = entityId,
                FieldDefinitionId = fieldId,
                ObjectKey = key,
                ContentType = ContentType,
            };

            string? superseded = null;
            var entryGone = false;

            try
            {
                await using var transaction = await JoinedTransaction.BeginAsync(db, cancellationToken);

                // Under the writer lock: the entry and the field must still be live, and the field must still hold the track
                // this upload was measured against, or a concurrent write wins and this one keeps nothing.
                var live = await FindOwnerAsync(db, universeId, entityId, fieldId, cancellationToken) is not null;
                var current = live
                    ? await db.EntityFieldAudios.AsNoTracking()
                        .Where(audio => audio.EntityId == entityId && audio.FieldDefinitionId == fieldId)
                        .Select(audio => new { audio.AssetId, audio.ObjectKey })
                        .FirstOrDefaultAsync(cancellationToken)
                    : null;

                entryGone = !live;
                if (live && current?.AssetId == replacedAssetId)
                {
                    superseded = current?.ObjectKey;

                    await AccountStorage.ConsumeAsync(db, clock, hold, cancellationToken);

                    stored.AssetId = assetId;
                    stored.ObjectKey = key;
                    stored.ContentType = ContentType;
                    stored.FileName = ImagePreparation.TrimFileName(file.FileName);
                    stored.ByteSize = bytes.Length;
                    stored.UploadedAt = DateTime.UtcNow;

                    if (existing is null)
                    {
                        db.EntityFieldAudios.Add(stored);
                    }

                    await db.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    committed = true;
                }
            }
            catch (StorageQuotaExceededException)
            {
                await MediaObjectWrites.SweepAsync(store, logger, key);
                return StorageQuota.Exceeded(isOwner: ownerId == principal.RequireUserId());
            }
            catch (Exception)
            {
                await MediaObjectWrites.SweepAsync(store, logger, key);
                throw;
            }

            if (!committed)
            {
                await MediaObjectWrites.SweepAsync(store, logger, key);
                return entryGone ? Results.NotFound() : EntityImageEndpoints.ReplacedMeanwhile();
            }

            await MediaObjectWrites.SweepAsync(store, logger, superseded);

            return Results.Ok(FieldAudioRef.Of(stored));
        }
        finally
        {
            if (!committed)
            {
                await AccountStorage.ReleaseAsync(db, hold, logger);
            }
        }
    }

    /// <summary>Clears the row, then sweeps its object. Nothing to remove answers 204.</summary>
    private static async Task<IResult> RemoveAsync(
        Guid universeId,
        Guid entityId,
        Guid fieldId,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        IMediaObjectStore store,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        if (await UniverseAccess.DenyAsync(db, universeId, principal, UniverseCapability.EditContent, cancellationToken) is { } denied)
        {
            return denied;
        }

        if (await FindOwnerAsync(db, universeId, entityId, fieldId, cancellationToken) is null)
        {
            return Results.NotFound();
        }

        var audio = await db.EntityFieldAudios
            .FirstOrDefaultAsync(candidate => candidate.EntityId == entityId && candidate.FieldDefinitionId == fieldId, cancellationToken);

        if (audio is null)
        {
            return Results.NoContent();
        }

        db.EntityFieldAudios.Remove(audio);
        await db.SaveChangesAsync(cancellationToken);

        await MediaObjectWrites.SweepAsync(store, loggerFactory.CreateLogger(LoggerName), audio.ObjectKey);

        return Results.NoContent();
    }

    /// <summary>
    /// Streams the track, with byte ranges so a player can seek. The asset id is checked against the row, so a URL stops
    /// resolving the moment its track is replaced. Members read; a trashed entry's track stays readable.
    /// </summary>
    private static async Task<IResult> ReadAsync(
        Guid universeId,
        Guid entityId,
        Guid fieldId,
        Guid assetId,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        IMediaObjectStore store,
        ILoggerFactory loggerFactory,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        if (await UniverseAccess.DenyAsync(db, universeId, principal, UniverseCapability.Read, cancellationToken) is { } denied)
        {
            return denied;
        }

        var audio = await db.EntityFieldAudios.AsNoTracking().IgnoreQueryFilters()
            .Where(candidate => candidate.EntityId == entityId
                && candidate.FieldDefinitionId == fieldId
                && candidate.AssetId == assetId
                && candidate.Entity!.UniverseId == universeId)
            .Select(candidate => new { candidate.ObjectKey, candidate.ContentType })
            .FirstOrDefaultAsync(cancellationToken);

        if (audio is null)
        {
            return Results.NotFound();
        }

        StoredMediaObject? stored;
        try
        {
            stored = await store.GetAsync(audio.ObjectKey, cancellationToken);
        }
        catch (MediaStorageException exception)
        {
            if (exception is MediaStorageFailedException)
            {
                LogStorageFailure(loggerFactory.CreateLogger(LoggerName), "read", entityId, exception);
            }

            return MediaProblem.Unavailable(exception);
        }

        if (stored is null)
        {
            return Results.NotFound();
        }

        // Range processing needs a seekable stream; the bucket's is not, and a track is at most MaxUploadBytes.
        Stream content = stored.Content;
        if (!content.CanSeek)
        {
            var buffered = new MemoryStream();
            await using (stored)
            {
                await stored.Content.CopyToAsync(buffered, cancellationToken);
            }

            buffered.Position = 0;
            content = buffered;
        }

        // Content-addressed, so cacheable for long and private (ADR 0017, ADR 0019).
        context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        context.Response.Headers.XContentTypeOptions = "nosniff";

        return Results.Stream(content, audio.ContentType, enableRangeProcessing: true);
    }

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Audio storage failed during {Operation} for a field track of entry {EntityId}. Nothing was changed.")]
    private static partial void LogStorageFailure(ILogger logger, string operation, Guid entityId, Exception exception);
}
