using LorEvolve.Api.Features.Lore;

namespace LorEvolve.Api.Features.Trash;

/// <summary>
/// What a trashed entry of a deleted type holds and where it may go (#610): its fields with a value or picture, the live
/// types of its own scope, and, once one is picked, that type's fields with suggested pairings.
/// </summary>
public sealed record TrashTypeRecoveryPreview(
    string OriginalTypeName,
    TrashRecoveryScope Scope,
    IReadOnlyList<TrashRecoverySourceField> SourceFields,
    IReadOnlyList<TrashRecoveryTypeOption> EligibleTypes,
    TrashRecoveryTarget? Target);

/// <summary>The entry's scope: Lore (both null) or one project.</summary>
public sealed record TrashRecoveryScope(Guid? ProjectId, string? ProjectName);

/// <summary>One field of the deleted type the entry holds something in. <c>Value</c> is a short text of a plain value.</summary>
public sealed record TrashRecoverySourceField(
    Guid Id,
    string Name,
    EntityFieldKind Kind,
    string? Value,
    IReadOnlyList<string> OptionTexts,
    Guid? LinkTargetTypeId,
    bool HasPicture);

/// <summary>A live type of the entry's scope it can be restored into.</summary>
public sealed record TrashRecoveryTypeOption(Guid Id, string Name, string? Icon, string? AccentColor);

/// <summary>The picked type's active fields (own and inherited), the suggested pairings, the required fields none fills and the pairs whose link the field's limit refuses.</summary>
public sealed record TrashRecoveryTarget(
    Guid EntityTypeId,
    IReadOnlyList<TrashRecoveryTargetField> Fields,
    IReadOnlyList<TrashRecoveryFieldMapping> Suggested,
    IReadOnlyList<Guid> RequiredUnmapped,
    IReadOnlyList<TrashRecoveryFieldMapping> Refused);

public sealed record TrashRecoveryTargetField(
    Guid Id,
    string Name,
    EntityFieldKind Kind,
    bool IsRequired,
    IReadOnlyList<string> Options,
    Guid? LinkTargetTypeId);

/// <summary>One source field and where its value or picture goes; a null <c>ToFieldId</c> is the author's "do not keep".</summary>
public sealed record TrashRecoveryFieldMapping(Guid FromFieldId, Guid? ToFieldId);

/// <summary>"Create another type": the new type's name, the deleted type's when left out.</summary>
public sealed record TrashRecoveryTypeRequest(string? Name);

public sealed record TrashRecoveryTypeCreated(Guid Id, string Name);

/// <summary>Restore into <c>EntityTypeId</c>, naming every source field once.</summary>
public sealed record TrashRecoveryRestoreRequest(
    Guid EntityTypeId, IReadOnlyList<TrashRecoveryFieldMapping>? Fields, bool KeepPrivate = false);

/// <summary>The restored entry, and what the author chose not to keep: values stay readable in History, pictures are gone.</summary>
public sealed record TrashRecoveryRestored(
    EntityDetail Entry,
    IReadOnlyList<string> DiscardedValues,
    IReadOnlyList<string> DiscardedPictures);
