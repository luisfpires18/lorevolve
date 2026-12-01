using System.Security.Claims;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.CanonIntegrity;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Media;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using LorEvolve.Api.Features.Universes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Trash;

/// <summary>
/// The Trash routes for an entry whose type was deleted while it sat there (#610, ADR 0015 amendment). The plain restore
/// refuses such an entry; these let the author see what it holds, make a new type for it, and restore it into a live type
/// of its own scope with every field explicitly kept or not. All answer 404 for another universe's entry or one not in the
/// Trash; the two writes also 404 for an entry whose type is live. Listing needs <see cref="UniverseCapability.ManageTrash"/>;
/// the writes also need <see cref="UniverseCapability.EditContent"/>, what creating a type or editing an entry needs.
/// </summary>
public static class TrashTypeRecovery
{
    public const string TypeDeletedCode = "trash_entry_type_deleted";

    /// <summary>The plain restore's refusal for an entry whose type is tombstoned, or null when its type is live.</summary>
    internal static async Task<IResult?> TypeDeletedAsync(LorEvolveDbContext db, Guid typeId, CancellationToken cancellationToken) =>
        await db.EntityTypeTombstones.AsNoTracking().FirstOrDefaultAsync(tombstone => tombstone.EntityTypeId == typeId, cancellationToken)
            is { } tombstone
            ? Results.Problem(
                title: "The entry's type was deleted",
                detail: "Its type was deleted. Restore it into another type from the Trash.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["code"] = TypeDeletedCode, ["originalTypeName"] = tombstone.OriginalName })
            : null;

    internal static async Task<IResult> PreviewAsync(
        Guid universeId,
        Guid entityId,
        [FromQuery] Guid? entityTypeId,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        var (denied, _) = await UniverseAccess.AuthorizeAsync(db, universeId, principal, UniverseCapability.ManageTrash, cancellationToken);
        if (denied is not null)
        {
            return denied;
        }

        if (await TrashedAsync(db, universeId, entityId, cancellationToken) is not { } found)
        {
            return Results.NotFound();
        }

        var (entity, type) = found;
        var lineage = entityTypeId is { } chosen
            ? await EntityEndpoints.FieldLineageAsync(db, universeId, chosen, cancellationToken, entity.ProjectId)
            : null;
        var sources = await TrashTypeMapping.SourcesAsync(db, entityId, lineage, cancellationToken);
        var eligible = await TrashTypeMapping.Eligible(db, universeId, entity.ProjectId)
            .OrderBy(candidate => candidate.DisplayOrder).ThenBy(candidate => candidate.Name)
            .Select(candidate => new TrashRecoveryTypeOption(candidate.Id, candidate.Name, candidate.Icon, candidate.AccentColor))
            .ToListAsync(cancellationToken);

        TrashRecoveryTarget? target = null;
        if (entityTypeId is { } picked)
        {
            if (eligible.All(option => option.Id != picked))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["entityTypeId"] = ["Pick a type of the entry's own Lore or project."],
                });
            }

            var fields = await TrashTypeMapping.TargetFieldsAsync(db, lineage!, cancellationToken);
            var refused = await TrashTypeLinks.RefusedAsync(
                db, universeId, entity.ProjectId, sources, fields,
                sources.SelectMany(source => fields.Select(field => (source.Field.Id, field.Id))), cancellationToken);
            var suggested = TrashTypeMapping.Suggest(sources, fields, refused);
            target = new TrashRecoveryTarget(
                picked,
                [.. fields.Select(field => new TrashRecoveryTargetField(
                    field.Id, field.Name, field.Kind, field.IsRequired,
                    [.. field.Options.OrderBy(option => option.DisplayOrder).Select(option => option.Value)], field.TargetEntityTypeId))],
                suggested,
                [.. fields.Where(field => field.IsRequired && suggested.All(pair => pair.ToFieldId != field.Id)).Select(field => field.Id)],
                [.. refused.Select(pair => new TrashRecoveryFieldMapping(pair.From, pair.To))]);
        }

        var projectName = entity.ProjectId is { } projectId
            ? await db.CreativeProjects.Where(project => project.Id == projectId).Select(project => project.Name).FirstOrDefaultAsync(cancellationToken)
            : null;

        return Results.Ok(new TrashTypeRecoveryPreview(
            type.Tombstone?.OriginalName ?? type.Name,
            new TrashRecoveryScope(entity.ProjectId, projectName),
            [.. sources.Select(source => new TrashRecoverySourceField(
                source.Field.Id,
                source.Field.Name,
                source.Field.Kind,
                TrashTypeMapping.ShortValue(source),
                [.. source.Values.Select(value => value.Option?.Value).OfType<string>()],
                source.Field.TargetEntityTypeId,
                source.HasPicture))],
            eligible,
            target));
    }

    internal static async Task<IResult> CreateTypeAsync(
        Guid universeId,
        Guid entityId,
        [FromBody] TrashRecoveryTypeRequest request,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        var (denied, _, project, entity, type) = await WritableAsync(db, universeId, entityId, principal, cancellationToken);
        if (denied is not null)
        {
            return denied;
        }

        return await TrashTypeRestore.CopyTypeAsync(
            db, universeId, type!, project, request.Name ?? type!.Tombstone!.OriginalName, cancellationToken);
    }

    internal static async Task<IResult> RestoreAsync(
        Guid universeId,
        Guid entityId,
        [FromBody] TrashRecoveryRestoreRequest request,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CanonPromotionGate gate,
        IMediaObjectStore store,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var (denied, role, _, _, _) = await WritableAsync(db, universeId, entityId, principal, cancellationToken);
        if (denied is not null)
        {
            return denied;
        }

        // Whoever may restore but not publish gets the entry back private, as the plain restore does (ADR 0041 amendment).
        // The author's "restore private" answer rides in the request, so the restore and the private choice commit together.
        var keepPublication = UniverseAccess.Allows(role, UniverseCapability.Publish) && !request.KeepPrivate;
        var actor = principal.RequireUserId();

        var result = await gate.RunAsync(
            universeId,
            async token =>
            {
                // Read again inside the gate's transaction: the entry, its type and the target may have moved since the preview.
                if (await TrashedAsync(db, universeId, entityId, token) is not ({ } entity, { Tombstone: not null }))
                {
                    return Results.NotFound();
                }

                if (!await TrashTypeMapping.Eligible(db, universeId, entity.ProjectId).AnyAsync(type => type.Id == request.EntityTypeId, token))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]>
                    {
                        ["entityTypeId"] = ["Pick a type of the entry's own Lore or project."],
                    });
                }

                // Sources are read here too: a picture field archived since the preview must be mapped or knowingly dropped.
                var lineage = await EntityEndpoints.FieldLineageAsync(db, universeId, request.EntityTypeId, token, entity.ProjectId);
                var sources = await TrashTypeMapping.SourcesAsync(db, entityId, lineage, token);
                var targets = await TrashTypeMapping.TargetFieldsAsync(db, lineage, token);
                var (plan, refused) = TrashTypeMapping.Check(sources, targets, request.Fields ?? []);
                refused ??= await TrashTypeLinks.LinkRefusalAsync(db, universeId, entity.ProjectId, sources, targets, request.Fields ?? [], token);

                return refused ?? await TrashTypeRestore.RestoreCoreAsync(
                    db, universeId, entity, request.EntityTypeId, plan!, keepPublication, actor, token);
            },
            cancellationToken);

        // Pictures the author chose not to keep, and any the move into a type without their field dropped, go once committed.
        await EntityFieldImageEndpoints.SweepDroppedAsync(db, store, loggerFactory, cancellationToken);

        return result;
    }

    /// <summary>The trashed entry of this universe with its type (tombstone included), or null.</summary>
    private static async Task<(LoreEntity Entity, EntityType Type)?> TrashedAsync(
        LorEvolveDbContext db, Guid universeId, Guid entityId, CancellationToken cancellationToken)
    {
        var entity = await db.Entities.IgnoreQueryFilters().FirstOrDefaultAsync(
            candidate => candidate.Id == entityId && candidate.UniverseId == universeId && candidate.DeletedAt != null,
            cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var type = await db.EntityTypes.IgnoreQueryFilters().Include(candidate => candidate.Tombstone)
            .SingleAsync(candidate => candidate.Id == entity.EntityTypeId, cancellationToken);
        return (entity, type);
    }

    /// <summary>
    /// The writes' access: <see cref="UniverseCapability.ManageTrash"/> and <see cref="UniverseCapability.EditContent"/> in
    /// the universe, a project entry's project writable as its own routes require, and an entry whose type is tombstoned.
    /// </summary>
    private static async Task<(IResult? Denied, UniverseRole Role, CreativeProject? Project, LoreEntity? Entity, EntityType? Type)> WritableAsync(
        LorEvolveDbContext db, Guid universeId, Guid entityId, ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        var (denied, role) = await UniverseAccess.AuthorizeAsync(db, universeId, principal, UniverseCapability.ManageTrash, cancellationToken);
        denied ??= await UniverseAccess.DenyAsync(db, universeId, principal, UniverseCapability.EditContent, cancellationToken);
        if (denied is not null)
        {
            return (denied, role, null, null, null);
        }

        if (await TrashedAsync(db, universeId, entityId, cancellationToken) is not ({ } entity, { Tombstone: not null } type))
        {
            return (Results.NotFound(), role, null, null, null);
        }

        CreativeProject? project = null;
        if (entity.ProjectId is { } projectId)
        {
            (project, denied) = await ProjectEntityTypeEndpoints.WritableAsync(db, projectId, principal, cancellationToken);
        }

        return (denied, role, project, entity, type);
    }
}
