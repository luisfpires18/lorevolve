using LorEvolve.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Lore;

/// <summary>
/// The rules for deleted types that trashed entries still use (#610, ADR 0015 amendment). A tombstoned type keeps every
/// row it owns so a Trash recovery can move its entries into another type; nothing reads it except the Trash, backup and
/// the purge here. Kept true by the API: a tombstoned type has no live entry and no child type.
/// </summary>
public static class EntityTypeTombstones
{
    /// <summary>
    /// A project's live types. Project reads ignore the lore query filter, so they must leave tombstones out themselves;
    /// every project type read goes through this rather than its own <c>ProjectId</c> condition.
    /// </summary>
    public static IQueryable<EntityType> ProjectTypes(LorEvolveDbContext db, Guid projectId) =>
        db.EntityTypes.IgnoreQueryFilters().Where(type => type.ProjectId == projectId && type.Tombstone == null);

    /// <summary>The name a tombstoned type's row carries, so the author's own name is free again under both unique indexes.</summary>
    public static string HiddenName(Guid typeId) => $"deleted-{typeId:N}";

    /// <summary>
    /// Tombstones a tracked type: renames it, records its name and drops its group memberships (what the hard delete's
    /// cascade did). Fields, sections, options, values and pictures stay for recovery. The caller saves and owns the rules
    /// that decide a tombstone is right (only trashed entries, no child).
    /// </summary>
    public static async Task TombstoneAsync(
        LorEvolveDbContext db, EntityType type, DateTime now, CancellationToken cancellationToken)
    {
        db.EntityTypeTombstones.Add(new EntityTypeTombstone
        {
            EntityTypeId = type.Id,
            OriginalName = type.Name,
            DeletedAt = now,
        });
        type.Name = HiddenName(type.Id);

        await db.EntityTypeGroupMembers
            .Where(member => member.EntityTypeId == type.Id)
            .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>The marker on the 409 for deleting a type that something only the Trash holds still needs (#610).</summary>
    public const string TrashBlockedCode = "entity_type_trash_blocked";

    /// <summary>
    /// The delete both type routes share (Lore and project, #610), called inside the route's transaction once it has refused
    /// live entries and live nested types. A live type's link field limited to this one refuses as it always did. Then what
    /// only the Trash holds: a deleted nested type or a deleted type's link field (a hard delete would orphan the one and
    /// break the other's key), or a trashed entry whose archived-field values or era values no move could keep. Otherwise
    /// the type goes: removed when nothing uses it, tombstoned when trashed entries do, so they stay recoverable.
    /// </summary>
    public static async Task<IResult> DeleteAsync(LorEvolveDbContext db, EntityType type, CancellationToken cancellationToken)
    {
        var typeId = type.Id;

        // Unfiltered, so a deleted type's link field is seen too. A field of this type linking to its own kind goes with it.
        // An archived field counts and says so (Issue #39): its limit and links are kept.
        var targeting = await db.EntityFieldDefinitions.AsNoTracking()
            .Where(field => field.TargetEntityTypeId == typeId && field.EntityTypeId != typeId)
            .Join(
                db.EntityTypes.IgnoreQueryFilters(),
                field => field.EntityTypeId,
                owner => owner.Id,
                (field, owner) => new { field.Name, Owner = owner.Name, Archived = field.ArchivedAt != null, Deleted = owner.Tombstone != null })
            .ToListAsync(cancellationToken);
        var live = targeting.Where(field => !field.Deleted)
            .OrderBy(field => field.Owner, StringComparer.Ordinal)
            .ThenBy(field => field.Name, StringComparer.Ordinal)
            .ToList();

        if (live.Count > 0)
        {
            var first = live[0];
            var others = live.Count - 1;
            return Results.Problem(
                title: "Type is in use",
                detail: $"{type.Name} can't be deleted because the field \"{first.Name}\"{EntityTypeEndpoints.ArchivedMark(first.Archived)} on {first.Owner}"
                    + (others == 0 ? string.Empty : others == 1 ? " and 1 other field" : $" and {others} other fields")
                    + " can only link to it. Change those fields to allow another type first.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = EntityTypeEndpoints.TypeTargetedCode,
                    ["fieldCount"] = live.Count,
                });
        }

        // The routes refused live nested types, so any child left is a deleted one.
        if (targeting.Count > 0
            || await db.EntityTypes.IgnoreQueryFilters().AnyAsync(child => child.ParentId == typeId, cancellationToken))
        {
            return TrashBlocked(
                $"{type.Name} can't be deleted because entries in the Trash still depend on it: a deleted type that holds them "
                    + "is nested in it or links to it. Delete those entries from the Trash, or restore them into another type, first.",
                null);
        }

        // The retype a recovery runs refuses these (entity_type_change_archived, entity_type_change_progression), so a
        // tombstone would hold an entry no restore could bring back.
        var held = await db.Entities.IgnoreQueryFilters()
            .CountAsync(
                entity => entity.EntityTypeId == typeId
                    && (db.EntityFieldValues.Any(value => value.EntityId == entity.Id && value.FieldDefinition!.ArchivedAt != null)
                        || db.EntityFieldImages.Any(image => image.EntityId == entity.Id
                            && db.EntityFieldDefinitions.Any(field => field.Id == image.FieldDefinitionId && field.ArchivedAt != null))
                        || db.EntityFieldAudios.Any(audio => audio.EntityId == entity.Id
                            && db.EntityFieldDefinitions.Any(field => field.Id == audio.FieldDefinitionId && field.ArchivedAt != null))
                        || db.EntityEraFieldValues.Any(value => value.EntityEra!.EntityId == entity.Id)),
                cancellationToken);

        if (held > 0)
        {
            return TrashBlocked(
                held == 1
                    ? $"{type.Name} can't be deleted because 1 entry in the Trash holds values only this type can show: an archived field's value or picture, or an era's own value. Restore it and clear those values, or delete it from the Trash, first."
                    : $"{type.Name} can't be deleted because {held} entries in the Trash hold values only this type can show: an archived field's value or picture, or an era's own value. Restore them and clear those values, or delete them from the Trash, first.",
                held);
        }

        if (await db.Entities.IgnoreQueryFilters().AnyAsync(entity => entity.EntityTypeId == typeId, cancellationToken))
        {
            await TombstoneAsync(db, type, DateTime.UtcNow, cancellationToken);
        }
        else
        {
            db.EntityTypes.Remove(type);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static IResult TrashBlocked(string detail, int? entryCount) =>
        Results.Problem(
            title: "Type is in use",
            detail: detail,
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = TrashBlockedCode, ["entryCount"] = entryCount });

    /// <summary>Every tombstone of the universe through <see cref="PurgeUnusedAsync(LorEvolveDbContext, IReadOnlyCollection{Guid}, CancellationToken)"/>: after an erase.</summary>
    public static async Task PurgeUnusedAsync(LorEvolveDbContext db, Guid universeId, CancellationToken cancellationToken) =>
        await PurgeUnusedAsync(
            db,
            await db.EntityTypeTombstones
                .Where(tombstone => db.EntityTypes.IgnoreQueryFilters().Any(type => type.Id == tombstone.EntityTypeId && type.UniverseId == universeId))
                .Select(tombstone => tombstone.EntityTypeId)
                .ToListAsync(cancellationToken),
            cancellationToken);

    /// <summary>
    /// Hard-deletes each of these types that is tombstoned and no longer needed: no entry in any state uses it, no value,
    /// era override or picture names one of its fields, and no type (any state) names it as a parent or link target. Any
    /// such reference keeps it hidden instead. Run after a recovery restore and after an erase, inside their transaction.
    /// </summary>
    public static async Task PurgeUnusedAsync(
        LorEvolveDbContext db, IReadOnlyCollection<Guid> typeIds, CancellationToken cancellationToken)
    {
        if (typeIds.Count == 0)
        {
            return;
        }

        var unused = await db.EntityTypeTombstones
            .Where(tombstone => typeIds.Contains(tombstone.EntityTypeId))
            .Select(tombstone => tombstone.EntityTypeId)
            .Where(id => !db.Entities.IgnoreQueryFilters().Any(entity => entity.EntityTypeId == id))
            .Where(id => !db.EntityTypes.IgnoreQueryFilters()
                .Any(type => type.ParentId == id
                    || type.Fields.Any(field => field.TargetEntityTypeId == id && field.EntityTypeId != id)))
            .Where(id => !db.EntityFieldValues.Any(value => value.FieldDefinition!.EntityTypeId == id))
            .Where(id => !db.EntityEraFieldValues.Any(value => value.FieldDefinition!.EntityTypeId == id))
            .Where(id => !db.EntityFieldImages.Any(image => image.FieldDefinition!.EntityTypeId == id))
            .Where(id => !db.EntityFieldAudios.Any(audio => audio.FieldDefinition!.EntityTypeId == id))
            .ToListAsync(cancellationToken);

        if (unused.Count == 0)
        {
            return;
        }

        // Fields, sections, options and the tombstone row go with the type through their cascades.
        await db.EntityTypes.IgnoreQueryFilters()
            .Where(type => unused.Contains(type.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }
}
