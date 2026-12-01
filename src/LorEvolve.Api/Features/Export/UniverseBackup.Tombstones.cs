using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Restore;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Export;

/// <summary>
/// <paramref name="FamilyTreeEligible"/> was added in version 18, <paramref name="ParentId"/> in version 19 (see
/// <see cref="UniverseBackup.CurrentVersion"/>): the type of this file it sits beneath, or null for a root.
/// <paramref name="FieldSections"/> (version 31) are its fields' sections in order; empty or absent means none.
/// </summary>
public sealed record BackupEntityType(
    Guid Id,
    string Name,
    string? Description,
    string? Icon,
    string? AccentColor,
    bool FamilyTreeEligible,
    int DisplayOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<BackupFieldDefinition> Fields,
    Guid? ParentId = null,
    IReadOnlyList<BackupFieldSection>? FieldSections = null,
    Guid? ProjectId = null);

/// <summary>
/// A deleted type that trashed entries still use (version 62, #610). <paramref name="EntityTypeId"/> names a type of this
/// file, which travels whole under its hidden name; <paramref name="OriginalName"/> is the name the author gave it.
/// </summary>
public sealed record BackupEntityTypeTombstone(Guid EntityTypeId, string OriginalName, DateTime DeletedAt);

/// <summary>Type tombstones in a backup: written by the builder, put back by the restore (version 62, #610).</summary>
internal static class BackupTypeTombstones
{
    /// <summary>The universe's tombstones, both scopes; their types are already exported unfiltered with the rest.</summary>
    internal static async Task<IReadOnlyList<BackupEntityTypeTombstone>> ExportAsync(
        LorEvolveDbContext db, Guid universeId, CancellationToken cancellationToken) =>
        await db.EntityTypeTombstones.AsNoTracking()
            .Where(tombstone => db.EntityTypes.IgnoreQueryFilters()
                .Any(type => type.Id == tombstone.EntityTypeId && type.UniverseId == universeId))
            .OrderBy(tombstone => tombstone.EntityTypeId)
            .Select(tombstone => new BackupEntityTypeTombstone(tombstone.EntityTypeId, tombstone.OriginalName, tombstone.DeletedAt))
            .ToListAsync(cancellationToken);

    /// <summary>Each tombstone under its type's restored id; saved with the types in the restore's one save.</summary>
    internal static void Restore(LorEvolveDbContext db, IReadOnlyList<BackupEntityTypeTombstone>? tombstones, RestoreIdentity ids)
    {
        foreach (var tombstone in tombstones ?? [])
        {
            db.EntityTypeTombstones.Add(new EntityTypeTombstone
            {
                EntityTypeId = ids.Map(tombstone.EntityTypeId),
                OriginalName = tombstone.OriginalName.Trim(),
                DeletedAt = tombstone.DeletedAt,
            });
        }
    }
}
