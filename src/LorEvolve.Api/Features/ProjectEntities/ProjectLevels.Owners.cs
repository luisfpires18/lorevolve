using System.Linq.Expressions;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>Any owner's levels (#616): a Writing story's resolve, the stranded count over any owner's nodes, the shared upsert and the Arc rules.</summary>
public static partial class ProjectLevels
{
    /// <summary>
    /// A Writing story's levels (#616): its saved rows in order, else the Writing defaults. Always a structure: every
    /// story has the built-in levels.
    /// </summary>
    public static async Task<ResolvedStructure> ResolveStoryAsync(LorEvolveDbContext db, Guid storyId, CancellationToken cancellationToken)
    {
        var saved = await db.Set<ProjectLevel>().AsNoTracking()
            .Where(level => level.StoryId == storyId)
            .OrderBy(level => level.SortOrder)
            .Select(level => new ResolvedLevel(level.Id, level.Key, level.Label, level.IsOptional))
            .ToListAsync(cancellationToken);

        IReadOnlyList<ResolvedLevel> levels = saved.Count > 0 ? saved : WritingDefaults(storyId);
        return new ResolvedStructure(levels, RulesOf(levels), saved.Count == 0);
    }

    /// <summary>
    /// The same count over any owner's nodes; a root is read under <paramref name="rootParent"/> (a story's beat).
    /// A story counts its nodes under a scene in the Trash too, so a Trash restore never brings back a node whose level
    /// is gone (#616).
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, int>> StrandedAsync(
        LorEvolveDbContext db,
        Expression<Func<ProjectNode, bool>> owner,
        string? rootParent,
        ProjectStructures.Rules? rules,
        CancellationToken cancellationToken) =>
        (await db.ProjectNodes
            .Where(owner)
            .Select(node => new { node.Level, ParentLevel = node.Parent == null ? rootParent : node.Parent.Level })
            .ToListAsync(cancellationToken))
        .Where(node => rules is null || !ProjectStructures.Allows(rules, node.ParentLevel, node.Level))
        .GroupBy(node => node.Level, StringComparer.Ordinal)
        .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

    /// <summary>
    /// Makes an owner's saved rows exactly <paramref name="next"/>, in order. Upsert by id, never delete and reinsert: an
    /// id never changes and the unique (owner, Key) index cannot collide. The caller saves.
    /// </summary>
    public static async Task SaveRowsAsync(
        LorEvolveDbContext db,
        IQueryable<ProjectLevel> current,
        Guid? projectId,
        Guid? storyId,
        IReadOnlyList<ResolvedLevel> next,
        CancellationToken cancellationToken)
    {
        var saved = await current.ToDictionaryAsync(level => level.Id, cancellationToken);
        var now = DateTime.UtcNow;

        for (var order = 0; order < next.Count; order++)
        {
            var level = next[order];

            if (!saved.Remove(level.Id, out var row))
            {
                db.Set<ProjectLevel>().Add(new ProjectLevel
                {
                    Id = level.Id,
                    ProjectId = projectId,
                    StoryId = storyId,
                    Key = level.Key,
                    Label = level.Label,
                    SortOrder = order,
                    IsOptional = level.IsOptional,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
            }
            else if (row.Label != level.Label || row.SortOrder != order || row.IsOptional != level.IsOptional)
            {
                (row.Label, row.SortOrder, row.IsOptional, row.UpdatedAt) = (level.Label, order, level.IsOptional, now);
            }
        }

        db.RemoveRange(saved.Values);
    }

    /// <summary>
    /// The 409 while a story without an Arc level would hold arcs (#616): a level save without <c>arc</c>, or a new
    /// arc while the level is gone. Arcs in the Trash count, so a restore never brings one back into a story with no
    /// Arc level. Null when it may go ahead.
    /// </summary>
    public static async Task<IResult?> ArcConflictAsync(
        LorEvolveDbContext db,
        Guid storyId,
        IReadOnlyList<ResolvedLevel> levels,
        CancellationToken cancellationToken)
    {
        if (levels.Any(level => level.Key == "arc"))
        {
            return null;
        }

        var arcs = await db.PlotArcs.CountAsync(arc => arc.StoryId == storyId, cancellationToken);
        return arcs > 0 ? StructureConflict(new Dictionary<string, int> { ["arc"] = arcs }) : null;
    }

    /// <summary>The 409 for a new arc in a story whose saved levels leave Arc out (#616); null when it has the level.</summary>
    public static async Task<IResult?> NoArcLevelAsync(LorEvolveDbContext db, Guid storyId, CancellationToken cancellationToken) =>
        await db.Set<ProjectLevel>().AnyAsync(level => level.StoryId == storyId, cancellationToken)
        && !await db.Set<ProjectLevel>().AnyAsync(level => level.StoryId == storyId && level.Key == "arc", cancellationToken)
            ? Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "This story has no Arc level.",
                detail: "Add the Arc level back to this story's levels first.",
                extensions: new Dictionary<string, object?> { ["code"] = StructureConflictCode })
            : null;
}
