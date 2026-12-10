using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Lore;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Trash;

/// <summary>
/// The field side of a type recovery (#610): what the trashed entry holds, which types of its scope can take it, and an
/// author's explicit mapping turned into ordinary update inputs. Pairings are suggested the way a project import matches
/// (same kind, same name, options by text), never applied without the author naming every field.
/// </summary>
internal static class TrashTypeMapping
{
    public const string MappingIncompleteCode = "trash_restore_mapping_incomplete";
    public const string FieldIncompatibleCode = "trash_restore_field_incompatible";

    /// <summary>One active field the entry holds a value or a picture in.</summary>
    internal sealed record Source(EntityFieldDefinition Field, List<EntityFieldValue> Values, bool HasPicture);

    /// <summary>The accepted mapping: update inputs, pictures to move or drop, and the names of what is not kept.</summary>
    internal sealed record Plan(
        List<FieldValueInput> Inputs,
        List<(Guid From, Guid To)> Repoint,
        List<Guid> DropPictures,
        List<string> DiscardedValues,
        List<string> DiscardedPictures);

    /// <summary>
    /// The entry's fields to map. A picture in an archived field is one too unless the target's lineage still holds that
    /// field (the type change keeps it there): a parent can archive an inherited field after the tombstone, and the move
    /// would otherwise delete that picture without the author choosing it. <paramref name="lineage"/> null (no target yet)
    /// lists every such picture.
    /// </summary>
    internal static async Task<List<Source>> SourcesAsync(
        LorEvolveDbContext db, Guid entityId, IReadOnlyCollection<Guid>? lineage, CancellationToken cancellationToken)
    {
        var values = await db.EntityFieldValues.AsNoTracking()
            .Include(value => value.FieldDefinition)
            .Include(value => value.Option)
            .Where(value => value.EntityId == entityId && value.FieldDefinition!.ArchivedAt == null)
            .ToListAsync(cancellationToken);
        List<Guid> kept = [.. lineage ?? []];
        var pictured = await db.EntityFieldImages.AsNoTracking()
            .Where(image => image.EntityId == entityId
                && (image.FieldDefinition!.ArchivedAt == null || !kept.Contains(image.FieldDefinition.EntityTypeId)))
            .Select(image => image.FieldDefinition!)
            .ToListAsync(cancellationToken);
        // An audio field's track is mapped or dropped exactly as a picture is.
        pictured.AddRange(await db.EntityFieldAudios.AsNoTracking()
            .Where(audio => audio.EntityId == entityId
                && (audio.FieldDefinition!.ArchivedAt == null || !kept.Contains(audio.FieldDefinition.EntityTypeId)))
            .Select(audio => audio.FieldDefinition!)
            .ToListAsync(cancellationToken));

        return
        [
            .. values.Select(value => value.FieldDefinition!).Concat(pictured)
                .DistinctBy(field => field.Id)
                .OrderBy(field => field.DisplayOrder).ThenBy(field => field.Name, StringComparer.OrdinalIgnoreCase)
                .Select(field => new Source(
                    field,
                    [.. values.Where(value => value.FieldDefinitionId == field.Id)],
                    pictured.Any(picture => picture.Id == field.Id))),
        ];
    }

    /// <summary>The live types of the entry's own scope: the universe's Lore types, or that project's types.</summary>
    internal static IQueryable<EntityType> Eligible(LorEvolveDbContext db, Guid universeId, Guid? projectId) =>
        (projectId is { } project ? EntityTypeTombstones.ProjectTypes(db, project) : db.EntityTypes)
            .Where(type => type.UniverseId == universeId);

    /// <summary>The active fields a type has, its own and every ancestor's, with their options.</summary>
    internal static async Task<List<EntityFieldDefinition>> TargetFieldsAsync(
        LorEvolveDbContext db, List<Guid> lineage, CancellationToken cancellationToken)
    {
        return await db.EntityFieldDefinitions.AsNoTracking()
            .Include(field => field.Options)
            .Where(field => lineage.Contains(field.EntityTypeId) && field.ArchivedAt == null)
            .OrderBy(field => field.DisplayOrder).ThenBy(field => field.Name)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// The pairings offered before the author decides: a field the target also has (an inherited one) maps to itself,
    /// otherwise the first unused target field of the same kind and name whose options cover every chosen text.
    /// </summary>
    internal static List<TrashRecoveryFieldMapping> Suggest(
        List<Source> sources, List<EntityFieldDefinition> targets, IReadOnlyCollection<(Guid From, Guid To)> refused)
    {
        var taken = new HashSet<Guid>();
        var suggested = new List<TrashRecoveryFieldMapping>();

        foreach (var source in sources)
        {
            var match = targets.FirstOrDefault(target => target.Id == source.Field.Id && !refused.Contains((source.Field.Id, target.Id)))
                ?? targets.FirstOrDefault(target => !taken.Contains(target.Id)
                    && !refused.Contains((source.Field.Id, target.Id))
                    && target.Kind == source.Field.Kind
                    && string.Equals(target.Name, source.Field.Name, StringComparison.OrdinalIgnoreCase)
                    && OptionIds(source, target) is not null);

            if (match is not null && taken.Add(match.Id))
            {
                suggested.Add(new TrashRecoveryFieldMapping(source.Field.Id, match.Id));
            }
        }

        return suggested;
    }

    /// <summary>
    /// The author's mapping checked and turned into a <see cref="Plan"/>, or the refusal: 409 when a source field is not
    /// named, 400 keyed by the source field when it is named twice, unknown, or cannot go where it is sent.
    /// </summary>
    internal static (Plan? Plan, IResult? Refused) Check(
        List<Source> sources, List<EntityFieldDefinition> targets, IReadOnlyList<TrashRecoveryFieldMapping> mapping)
    {
        var errors = new Dictionary<string, string[]>();
        var bySource = new Dictionary<Guid, Guid?>();

        foreach (var pair in mapping)
        {
            if (!bySource.TryAdd(pair.FromFieldId, pair.ToFieldId) || sources.All(source => source.Field.Id != pair.FromFieldId))
            {
                errors[pair.FromFieldId.ToString()] = ["Name each field of the entry once."];
            }
        }

        var missing = sources.Where(source => !bySource.ContainsKey(source.Field.Id)).Select(source => source.Field.Name).ToList();
        if (errors.Count == 0 && missing.Count > 0)
        {
            return (null, Results.Problem(
                title: "Every field needs a choice",
                detail: "Choose where each field of the entry goes, or that it is not kept.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: new Dictionary<string, object?> { ["code"] = MappingIncompleteCode, ["fields"] = missing }));
        }

        var plan = new Plan([], [], [], [], []);
        var used = new HashSet<Guid>();

        foreach (var source in sources.Where(source => bySource.ContainsKey(source.Field.Id)))
        {
            var key = source.Field.Id.ToString();

            if (bySource[source.Field.Id] is not { } toId)
            {
                if (source.HasPicture)
                {
                    plan.DropPictures.Add(source.Field.Id);
                    plan.DiscardedPictures.Add(source.Field.Name);
                }
                else
                {
                    plan.DiscardedValues.Add(source.Field.Name);
                }

                continue;
            }

            var target = targets.FirstOrDefault(field => field.Id == toId);
            if (target is null || target.Kind != source.Field.Kind || !used.Add(toId))
            {
                errors[key] = ["This field cannot go there: pick a field of the same kind that no other field uses."];
                continue;
            }

            if (OptionIds(source, target) is not { } optionIds)
            {
                errors[key] = ["The type you picked has no choice of the same text for this value."];
                continue;
            }

            if (source.HasPicture)
            {
                if (toId != source.Field.Id)
                {
                    plan.Repoint.Add((source.Field.Id, toId));
                }

                continue;
            }

            var first = source.Values[0];
            plan.Inputs.Add(new FieldValueInput(
                toId,
                first.TextValue,
                first.NumberValue,
                first.BooleanValue,
                first.DateValue,
                source.Field.Kind is EntityFieldKind.Select or EntityFieldKind.MultiSelect ? optionIds : null,
                first.ReferencedEntityId,
                first.EraId));
        }

        return errors.Count > 0
            ? (null, Results.ValidationProblem(errors, extensions: new Dictionary<string, object?> { ["code"] = FieldIncompatibleCode }))
            : (plan, null);
    }

    /// <summary>The target's options matching every chosen text (case-insensitive), or null when one has no match.</summary>
    private static List<Guid>? OptionIds(Source source, EntityFieldDefinition target)
    {
        var ids = new List<Guid>();

        foreach (var text in source.Values.Select(value => value.Option?.Value).OfType<string>())
        {
            if (target.Options.FirstOrDefault(option => string.Equals(option.Value, text, StringComparison.OrdinalIgnoreCase)) is not { } match)
            {
                return null;
            }

            ids.Add(match.Id);
        }

        return ids;
    }

    /// <summary>The preview's short text of a plain value: at most 80 characters.</summary>
    internal static string? ShortValue(Source source)
    {
        var first = source.Values.FirstOrDefault();
        var text = first?.TextValue
            ?? first?.NumberValue?.ToString(System.Globalization.CultureInfo.InvariantCulture)
            ?? first?.BooleanValue?.ToString()
            ?? first?.DateValue?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        return text is { Length: > 80 } ? text[..79] + "…" : text;
    }
}
