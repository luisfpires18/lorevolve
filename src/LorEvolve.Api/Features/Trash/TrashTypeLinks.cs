using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Lore;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Trash;

/// <summary>The link side of a type recovery's mapping (#610): a recovered link must fit its new field's limit.</summary>
internal static class TrashTypeLinks
{
    /// <summary>
    /// A link value whose entry the target field's type or group limit refuses, by the same rule an entry save uses
    /// (<see cref="EntityEndpoints.LinkAllows"/>): 400 keyed by the source field, or null when every mapped link fits.
    /// </summary>
    internal static async Task<IResult?> LinkRefusalAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid? projectId,
        List<TrashTypeMapping.Source> sources,
        List<EntityFieldDefinition> targets,
        IReadOnlyList<TrashRecoveryFieldMapping> mapping,
        CancellationToken cancellationToken)
    {
        var pairs = mapping.Where(pair => pair.ToFieldId is not null).Select(pair => (pair.FromFieldId, pair.ToFieldId!.Value)).ToList();
        var refused = await RefusedAsync(db, universeId, projectId, sources, targets, pairs, cancellationToken);
        var errors = refused.ToDictionary(
            pair => pair.From.ToString(),
            _ => new[] { "The field you picked cannot link to the entry this value names." });

        return errors.Count == 0
            ? null
            : Results.ValidationProblem(errors, extensions: new Dictionary<string, object?> { ["code"] = TrashTypeMapping.FieldIncompatibleCode });
    }

    /// <summary>
    /// The (source, target) pairs among <paramref name="pairs"/> whose link the target's limit refuses. The one rule behind
    /// the restore check, the preview's refused list and the suggestions.
    /// </summary>
    internal static async Task<List<(Guid From, Guid To)>> RefusedAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid? projectId,
        List<TrashTypeMapping.Source> sources,
        List<EntityFieldDefinition> targets,
        IEnumerable<(Guid From, Guid To)> pairs,
        CancellationToken cancellationToken)
    {
        var links = pairs
            .Select(pair => (pair.From, Source: sources.FirstOrDefault(source => source.Field.Id == pair.From), Target: targets.FirstOrDefault(target => target.Id == pair.To)))
            .Where(link => link.Source is { } source && source.Field.Kind == EntityFieldKind.EntityReference
                && source.Values.FirstOrDefault()?.ReferencedEntityId is not null
                && link.Target is { } target && (target.TargetEntityTypeId is not null || target.TargetGroupId is not null))
            .Select(link => (link.From, Source: link.Source!, Target: link.Target!))
            .ToList();
        if (links.Count == 0)
        {
            return [];
        }

        var wanted = links.Select(link => link.Source.Values[0].ReferencedEntityId!.Value).ToList();
        var typeOf = await db.Entities.AsNoTracking().IgnoreQueryFilters()
            .Where(entity => wanted.Contains(entity.Id))
            .ToDictionaryAsync(entity => entity.Id, entity => entity.EntityTypeId, cancellationToken);
        var parentOf = await EntityTypeEndpoints.ParentsAsync(db, universeId, cancellationToken, projectId);
        var groups = links.Select(link => link.Target.TargetGroupId).OfType<Guid>().ToList();
        var members = (await db.EntityTypeGroupMembers.AsNoTracking()
                .Where(member => groups.Contains(member.EntityTypeGroupId))
                .Select(member => new { member.EntityTypeGroupId, member.EntityTypeId })
                .ToListAsync(cancellationToken))
            .Select(member => (member.EntityTypeGroupId, member.EntityTypeId))
            .ToHashSet();

        return links
            .Where(link => !typeOf.TryGetValue(link.Source.Values[0].ReferencedEntityId!.Value, out var type)
                || !EntityEndpoints.LinkAllows(link.Target.TargetEntityTypeId, link.Target.TargetGroupId, type, parentOf, members))
            .Select(link => (link.From, link.Target.Id))
            .ToList();
    }
}
