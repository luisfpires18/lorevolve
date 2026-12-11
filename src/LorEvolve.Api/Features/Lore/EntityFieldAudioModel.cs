namespace LorEvolve.Api.Features.Lore;

/// <summary>
/// The MP3 one entry holds in one <see cref="EntityFieldKind.Audio"/> field. The row is the field's value, as
/// <see cref="EntityFieldImage"/> is for an image field: an audio field never carries an <see cref="EntityFieldValue"/>.
/// Keyed by (entry, field). Cascades with the entry and with the field; the field and type delete routes refuse while a row
/// exists, so a cascade never runs with the object still in the bucket.
/// </summary>
public sealed class EntityFieldAudio
{
    public Guid EntityId { get; set; }

    public LoreEntity? Entity { get; set; }

    public Guid FieldDefinitionId { get; set; }

    public EntityFieldDefinition? FieldDefinition { get; set; }

    /// <summary>New for every upload, so the key of a track being replaced is never written over while it is live.</summary>
    public Guid AssetId { get; set; }

    public required string ObjectKey { get; set; }

    public required string ContentType { get; set; }

    public string? FileName { get; set; }

    public long ByteSize { get; set; }

    public DateTime UploadedAt { get; set; }
}
