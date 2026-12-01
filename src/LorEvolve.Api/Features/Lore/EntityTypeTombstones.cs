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
