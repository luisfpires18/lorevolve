using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Publishing;
using LorEvolve.Api.Features.Projects;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Trash;

/// <summary>
/// The writes of a type recovery (#610): "Create another type" copies the deleted type through the Types screen's own
/// helpers, and the restore moves the entry into a live type through the ordinary entry update. Both run inside one
/// transaction the helpers join, so any refusal leaves the Trash exactly as it was.
/// </summary>
internal static class TrashTypeRestore
{
    /// <summary>
    /// A live copy of the deleted type in the entry's scope: its look, its live parent, and its active own fields with
    /// options and image shapes. A self-link targets the copy; a link to another deleted type is not copied.
    /// </summary>
    internal static async Task<IResult> CopyTypeAsync(
        LorEvolveDbContext db,
        Guid universeId,
        EntityType deleted,
        CreativeProject? project,
        string name,
        CancellationToken cancellationToken)
    {
        var fields = await db.EntityFieldDefinitions.AsNoTracking()
            .Include(field => field.Options)
            .Where(field => field.EntityTypeId == deleted.Id && field.ArchivedAt == null)
            .OrderBy(field => field.DisplayOrder)
            .ToListAsync(cancellationToken);
        var scope = TrashTypeMapping.Eligible(db, universeId, project?.Id);
        Guid? parentId = deleted.ParentId is { } parent && await scope.AnyAsync(type => type.Id == parent, cancellationToken)
            ? parent
            : null;

        await using var transaction = await CanonIntegrity.JoinedTransaction.BeginAsync(db, cancellationToken);

        var created = project is null
            ? await EntityTypeEndpoints.CreateCoreAsync(db, universeId, new EntityTypeRequest(
                name, deleted.Description, deleted.Icon, deleted.AccentColor, null, deleted.FamilyTreeEligible,
                new EntityTypeParentChoice(parentId)), cancellationToken)
            : await ProjectEntityTypeEndpoints.CreateTypeCoreAsync(db, project, new ProjectEntityTypeRequest(
                name, deleted.Description, deleted.Icon, deleted.AccentColor, parentId), cancellationToken);

        if (IdOf(created) is not { } newId)
        {
            return created;
        }

        foreach (var field in fields)
        {
            var target = field.TargetEntityTypeId == deleted.Id ? newId : field.TargetEntityTypeId;
            if (target is { } targetId && targetId != newId && !await scope.AnyAsync(type => type.Id == targetId, cancellationToken))
            {
                continue;
            }

            var options = field.Options.OrderBy(option => option.DisplayOrder).Select(option => option.Value).ToList();
            var added = project is null
                ? await EntityTypeEndpoints.AddFieldCoreAsync(db, universeId, newId, new FieldDefinitionRequest(
                    field.Name, field.Kind, field.IsRequired, field.DisplayOrder, field.DefaultValue, options, field.Semantic,
                    target, field.TargetGroupId, null, field.ImageShape), cancellationToken)
                : await ProjectEntityTypeEndpoints.AddFieldCoreAsync(db, project, newId, new ProjectEntityFieldRequest(
                    field.Name, field.Kind, field.IsRequired, options, field.ImageShape), cancellationToken);

            if (!Succeeded(added))
            {
                return added;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        var createdName = await db.EntityTypes.IgnoreQueryFilters()
            .Where(type => type.Id == newId).Select(type => type.Name).SingleAsync(cancellationToken);

        return Results.Ok(new TrashRecoveryTypeCreated(newId, createdName));
    }

    /// <summary>
    /// Restores the trashed entry into <paramref name="typeId"/> by the checked <paramref name="plan"/>, under the caller's
    /// Canon gate: history first (under the deleted type's own name), then the entry out of the Trash, its pictures moved
    /// or dropped as mapped, the ordinary update into the new type, and the tombstone purged once nothing needs it.
    /// </summary>
    internal static async Task<IResult> RestoreCoreAsync(
        LorEvolveDbContext db,
        Guid universeId,
        LoreEntity entity,
        Guid typeId,
        TrashTypeMapping.Plan plan,
        bool keepPublication,
        string actorUserId,
        CancellationToken cancellationToken)
    {
        var oldTypeId = entity.EntityTypeId;
        await EntityRevisions.CaptureAsync(db, entity.Id, EntityRevisionKind.Edited, null, actorUserId, cancellationToken);

        entity.DeletedAt = null;
        if (!keepPublication)
        {
            entity.Visibility = ContentVisibility.Private;
        }

        await db.SaveChangesAsync(cancellationToken);
        await MovePicturesAsync(db, entity.Id, plan, cancellationToken);

        var aliases = await db.EntityAliases.Where(alias => alias.EntityId == entity.Id).Select(alias => alias.Value).ToListAsync(cancellationToken);
        var tags = await db.EntityTags.Where(link => link.EntityId == entity.Id).Select(link => link.Tag!.Name).ToListAsync(cancellationToken);

        var updated = entity.ProjectId is { } projectId
            ? await ProjectEntityEndpoints.UpdateCoreAsync(
                db, universeId, projectId, entity.Id, typeId, entity.Name, entity.Summary, entity.CanonEntityId, plan.Inputs, actorUserId, cancellationToken)
            : await EntityEndpoints.UpdateCoreAsync(
                universeId,
                entity.Id,
                new EntityRequest(typeId, entity.Name, entity.Summary, entity.CanonStatus, aliases, tags, plan.Inputs, entity.Version),
                actorUserId,
                db,
                cancellationToken);

        if (!Succeeded(updated))
        {
            return updated;
        }

        await EntityTypeTombstones.PurgeUnusedAsync(db, [oldTypeId], cancellationToken);

        var detail = await EntityEndpoints.LoadDetailAsync(db, universeId, entity.Id, cancellationToken, projectId: entity.ProjectId);
        return detail is null
            ? Results.NotFound()
            : Results.Ok(new TrashRecoveryRestored(detail, plan.DiscardedValues, plan.DiscardedPictures));
    }

    /// <summary>
    /// Pictures the author dropped are deleted (their objects swept after the commit); mapped ones move to their new field.
    /// A move is a delete and an insert of the same row, every delete first, so two moves never meet on one key.
    /// </summary>
    private static async Task MovePicturesAsync(
        LorEvolveDbContext db, Guid entityId, TrashTypeMapping.Plan plan, CancellationToken cancellationToken)
    {
        var dropped = db.EntityFieldImages.Where(image => image.EntityId == entityId && plan.DropPictures.Contains(image.FieldDefinitionId));
        db.DroppedFieldImageKeys.AddRange((await dropped.Select(image => new[] { image.OriginalKey, image.CropKey }).ToListAsync(cancellationToken)).SelectMany(keys => keys));
        await dropped.ExecuteDeleteAsync(cancellationToken);
        var droppedTracks = db.EntityFieldAudios.Where(audio => audio.EntityId == entityId && plan.DropPictures.Contains(audio.FieldDefinitionId));
        db.DroppedFieldImageKeys.AddRange(await droppedTracks.Select(audio => audio.ObjectKey).ToListAsync(cancellationToken));
        await droppedTracks.ExecuteDeleteAsync(cancellationToken);

        if (plan.Repoint.Count == 0)
        {
            return;
        }

        var from = plan.Repoint.Select(pair => pair.From).ToList();
        var moving = await db.EntityFieldImages.Where(image => image.EntityId == entityId && from.Contains(image.FieldDefinitionId)).ToListAsync(cancellationToken);
        var copies = moving.Select(image =>
        {
            var copy = (EntityFieldImage)db.Entry(image).CurrentValues.ToObject();
            copy.FieldDefinitionId = plan.Repoint.Single(pair => pair.From == image.FieldDefinitionId).To;
            return copy;
        }).ToList();

        var movingTracks = await db.EntityFieldAudios.Where(audio => audio.EntityId == entityId && from.Contains(audio.FieldDefinitionId)).ToListAsync(cancellationToken);
        var trackCopies = movingTracks.Select(audio =>
        {
            var copy = (EntityFieldAudio)db.Entry(audio).CurrentValues.ToObject();
            copy.FieldDefinitionId = plan.Repoint.Single(pair => pair.From == audio.FieldDefinitionId).To;
            return copy;
        }).ToList();

        db.EntityFieldImages.RemoveRange(moving);
        db.EntityFieldAudios.RemoveRange(movingTracks);
        await db.SaveChangesAsync(cancellationToken);
        db.EntityFieldImages.AddRange(copies);
        db.EntityFieldAudios.AddRange(trackCopies);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static Guid? IdOf(IResult result) => !Succeeded(result) ? null : result switch
    {
        IValueHttpResult { Value: EntityTypeResponse lore } => lore.Id,
        IValueHttpResult { Value: ProjectEntityTypeResponse project } => project.Id,
        _ => null,
    };

    internal static bool Succeeded(IResult result) =>
        result is not IStatusCodeHttpResult { StatusCode: { } status } || status is >= 200 and < 300;
}
