namespace LorEvolve.Api.Features.Lore;

/// <summary>
/// A deleted type that entries in the Trash still use (#610). The type row is kept whole (fields, options, sections,
/// values, pictures) and hidden from every read: the lore query filter excludes it and project reads go through
/// <see cref="EntityTypeTombstones.ProjectTypes"/>. Its row is renamed <c>deleted-{id:N}</c> so the author's name is
/// free again; <see cref="OriginalName"/> keeps that name for the Trash and History. A side table rather than a column
/// on <see cref="EntityType"/>: a new column rebuilds EntityTypes on rollback, which breaks its triggers.
/// </summary>
public sealed class EntityTypeTombstone
{
    public Guid EntityTypeId { get; set; }

    public string OriginalName { get; set; } = string.Empty;

    public DateTime DeletedAt { get; set; }
}

public sealed partial class EntityType
{
    /// <summary>Set when the type is deleted but trashed entries still use it. Null for every live type.</summary>
    public EntityTypeTombstone? Tombstone { get; set; }
}
