using LorEvolve.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Lore;

/// <summary>
/// The refusals for moving an entry to another entity type: the rules an update checks before it changes the type.
/// Each rule returns the refusal result itself (a problem response), or null when the move is allowed.
/// </summary>
public static class EntityTypeChangeRules
{
    /// <summary>
    /// The refusal for moving <paramref name="entity"/> to <paramref name="newTypeId"/> while other entries link to it through
    /// fields limited to a type or a group that the new type does not satisfy (<see cref="EntityEndpoints.LinkAllows"/>) - or null. Links from entries in the Trash
    /// count, since their values come back with them. Read inside the write's own transaction (the promotion gate's, which
    /// Microsoft.Data.Sqlite begins IMMEDIATE), so a membership change or a field's new target cannot slip between this check
    /// and the save. Bounded by the reference index: only values pointing at this one entry are read.
    /// </summary>
    internal static async Task<IResult?> IncomingLinksRefusalAsync(
        LorEvolveDbContext db,
        LoreEntity entity,
        Guid newTypeId,
        CancellationToken cancellationToken)
    {
        var entityId = entity.Id;

        // A link an era's override holds relies on the field's limit as much as an entry's own value does (Issue #41). Both
        // read through the reference index; only the fields they come through are then read, and only the limited ones kept.
        var linkCounts = (await db.EntityFieldValues.AsNoTracking()
                .Where(value => value.ReferencedEntityId == entityId)
                .Select(value => value.FieldDefinitionId)
                .Concat(db.EntityEraFieldValues.AsNoTracking()
                    .Where(value => value.ReferencedEntityId == entityId)
                    .Select(value => value.FieldDefinitionId))
                .ToListAsync(cancellationToken))
            .CountBy(fieldId => fieldId)
            .ToDictionary();
        var fieldIds = linkCounts.Keys.ToList();

        // A field limited to a type still holds the link when the new type is that type or nested beneath it (Issue #61).
        var lineage = EntityTypeHierarchy.Lineage(await EntityTypeEndpoints.ParentsAsync(db, entity.UniverseId, cancellationToken), newTypeId).ToList();

        var blocking = (await db.EntityFieldDefinitions.AsNoTracking()
                .Where(field => fieldIds.Contains(field.Id)
                    && ((field.TargetEntityTypeId != null && !lineage.Contains(field.TargetEntityTypeId.Value))
                        || (field.TargetGroupId != null
                            && !db.EntityTypeGroupMembers.Any(member =>
                                member.EntityTypeGroupId == field.TargetGroupId && member.EntityTypeId == newTypeId))))
                .Select(field => new
                {
                    FieldDefinitionId = field.Id,
                    FieldName = field.Name,
                    TypeId = field.EntityTypeId,
                    TypeName = field.EntityType!.Name,
                    Archived = field.ArchivedAt != null,
                })
                .ToListAsync(cancellationToken))
            .Select(field => new { field.FieldDefinitionId, field.FieldName, field.TypeId, field.TypeName, field.Archived, Links = linkCounts[field.FieldDefinitionId] })
            .ToList();

        if (blocking.Count == 0)
        {
            return null;
        }

        var ordered = blocking.OrderBy(field => field.TypeName, StringComparer.Ordinal).ThenBy(field => field.FieldName, StringComparer.Ordinal).ToList();
        var first = ordered[0];
        var others = ordered.Count - 1;
        var links = first.Links == 1 ? "1 entry links" : $"{first.Links} entries link";

        return Results.Problem(
            title: "Entry is linked",
            detail: $"{entity.Name} can't change type because {links} to it through the field \"{first.FieldName}\"{EntityTypeEndpoints.ArchivedMark(first.Archived)} on {first.TypeName}"
                + (others == 0 ? string.Empty : others == 1 ? ", and 1 other field does too" : $", and {others} other fields do too")
                + ", which would not allow the new type. Change those links or the field first, then try again.",
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = EntityEndpoints.TypeChangeLinkedCode,
                ["fields"] = ordered
                    .Select(field => new { FieldId = field.FieldDefinitionId, field.FieldName, field.TypeId, field.TypeName, field.Links })
                    .ToList(),
            });
    }

    /// <summary>
    /// The refusal for moving <paramref name="entity"/> to another type while it holds values in archived fields its current
    /// type has - its own or inherited - and <paramref name="newTypeId"/> would not, or null (Issue #39). A move keeps only
    /// the new type's fields, and an archived field's values are in no form, so the author could not see what the move would
    /// discard. Restoring the field shows them; the move is then the ordinary, visible one. Only this one entry's values are
    /// read.
    /// </summary>
    internal static async Task<IResult?> ArchivedValuesRefusalAsync(
        LorEvolveDbContext db,
        LoreEntity entity,
        Guid newTypeId,
        CancellationToken cancellationToken)
    {
        var entityId = entity.Id;
        var parents = await EntityTypeEndpoints.ParentsAsync(db, entity.UniverseId, cancellationToken);
        var had = EntityTypeHierarchy.Lineage(parents, entity.EntityTypeId).ToList();
        var keeps = EntityTypeHierarchy.Lineage(parents, newTypeId).ToList();
        var fields = await db.EntityFieldValues.AsNoTracking()
            .Where(value => value.EntityId == entityId
                && had.Contains(value.FieldDefinition!.EntityTypeId)
                && !keeps.Contains(value.FieldDefinition.EntityTypeId)
                && value.FieldDefinition.ArchivedAt != null)
            .Select(value => value.FieldDefinition!.Name)
            .Distinct()
            .ToListAsync(cancellationToken);

        if (fields.Count == 0)
        {
            return null;
        }

        fields.Sort(StringComparer.Ordinal);
        var named = fields.Count == 1
            ? $"the archived field \"{fields[0]}\""
            : $"{fields.Count} archived fields, \"{fields[0]}\" among them";

        return Results.Problem(
            title: "Entry holds archived values",
            detail: $"{entity.Name} can't change type because it still holds a value in {named}. Changing its type would "
                + "discard it. Restore the field on its type to see the value, then try again.",
            statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = EntityEndpoints.TypeChangeArchivedCode, ["fields"] = fields });
    }

    /// <summary>
    /// The refusal for moving <paramref name="entity"/> to another type while any of its eras overrides one of its type's fields,
    /// or null (Issue #41). An override belongs to a field of this type, and the new type has none of them: the move would
    /// discard what the eras say. The author clears those overrides first, and the move is then the ordinary one.
    /// </summary>
    internal static async Task<IResult?> EraOverridesRefusalAsync(
        LorEvolveDbContext db,
        LoreEntity entity,
        CancellationToken cancellationToken)
    {
        var entityId = entity.Id;
        var overridden = await db.EntityEraFieldValues.AsNoTracking()
            .Where(value => value.EntityEra!.EntityId == entityId)
            .Select(value => new { Era = value.EntityEra!.Name, Field = value.FieldDefinition!.Name })
            .FirstOrDefaultAsync(cancellationToken);

        return overridden is null
            ? null
            : Results.Problem(
                title: "Entry's eras set its fields",
                detail: $"{entity.Name} can't change type because its era \"{overridden.Era}\" sets \"{overridden.Field}\", a field of its "
                    + "current type. Let its eras inherit their fields first, then try again.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["code"] = EntityEndpoints.TypeChangeProgressionCode });
    }
}
