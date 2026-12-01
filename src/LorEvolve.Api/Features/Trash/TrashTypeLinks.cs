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
        var links = sources
            .Where(source => source.Field.Kind == EntityFieldKind.EntityReference && source.Values.FirstOrDefault()?.ReferencedEntityId is not null)
            .Select(source => (Source: source, Target: targets.FirstOrDefault(target => target.Id == mapping.First(pair => pair.FromFieldId == source.Field.Id).ToFieldId)))
            .Where(link => link.Target is { } target && (target.TargetEntityTypeId is not null || target.TargetGroupId is not null))
            .Select(link => (link.Source, Target: link.Target!))
            .ToList();
        if (links.Count == 0)
        {
            return null;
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

        var errors = links
            .Where(link => !typeOf.TryGetValue(link.Source.Values[0].ReferencedEntityId!.Value, out var type)
                || !EntityEndpoints.LinkAllows(link.Target.TargetEntityTypeId, link.Target.TargetGroupId, type, parentOf, members))
            .ToDictionary(
                link => link.Source.Field.Id.ToString(),
                _ => new[] { "The field you picked cannot link to the entry this value names." });

        return errors.Count == 0
            ? null
            : Results.ValidationProblem(errors, extensions: new Dictionary<string, object?> { ["code"] = TrashTypeMapping.FieldIncompatibleCode });
    }
}
