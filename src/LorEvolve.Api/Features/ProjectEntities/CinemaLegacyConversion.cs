using LorEvolve.Api.Data;
using LorEvolve.Api.Features.CinemaSagas;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// A Film's or Series' legacy seasons and episodes become nodes with their ids, order and dates, and are removed
/// (#670, ADR 0074 amended). The node cap is not applied: losing rows is worse than passing it.
/// </summary>
public static class CinemaLegacyConversion
{
    /// <summary>Opens no transaction and does not save; the caller owns both. A project with no seasons is left alone.</summary>
    public static async Task ConvertProjectAsync(LorEvolveDbContext db, CreativeProject project, CancellationToken cancellationToken)
    {
        var seasons = await db.ProjectSeasons
            .Include(season => season.Episodes)
            .Where(season => season.ProjectId == project.Id)
            .OrderBy(season => season.SortOrder)
            .ThenBy(season => season.CreatedAt)
            .ToListAsync(cancellationToken);

        if (!CinemaSagaLimits.Holds(project.Kind) || seasons.Count == 0)
        {
            return;
        }

        // Only a Comic has pages. One here would go with its episode, so nothing is deleted.
        if (await db.ProjectPages.AnyAsync(page => page.Episode!.Season!.ProjectId == project.Id, cancellationToken))
        {
            throw new InvalidOperationException("An episode holds comic pages, which the conversion would delete.");
        }

        var resolved = await ProjectLevels.ResolveAsync(db, project, cancellationToken)
            ?? throw new InvalidOperationException("The project's format has no node structure.");
        var (outer, inner) = CinemaLegacyLevels.Keys(project.Kind);
        var fitted = CinemaLegacyLevels.Fit(project.Id, resolved.Levels, outer, inner);

        if (fitted.Changed)
        {
            var rows = db.Set<ProjectLevel>().Where(level => level.ProjectId == project.Id);
            await ProjectLevels.SaveRowsAsync(db, rows, project.Id, null, fitted.Levels, cancellationToken);
        }

        var root = (await db.ProjectNodes
            .Where(node => node.ProjectId == project.Id && node.ParentId == null)
            .MaxAsync(node => (int?)node.SortOrder, cancellationToken) ?? -1) + 1;

        foreach (var season in seasons)
        {
            db.ProjectNodes.Add(new ProjectNode
            {
                Id = season.Id,
                ProjectId = project.Id,
                Level = outer,
                Title = season.Name,
                Summary = season.Summary,
                SortOrder = root++,
                CreatedAt = season.CreatedAt,
                UpdatedAt = season.UpdatedAt,
            });

            db.ProjectNodes.AddRange(season.Episodes.Select(episode => new ProjectNode
            {
                Id = episode.Id,
                ProjectId = project.Id,
                ParentId = season.Id,
                Level = inner,
                Title = episode.Title,
                Summary = episode.Synopsis,
                Body = episode.Script,
                Version = episode.Version,
                SortOrder = episode.SortOrder,
                CreatedAt = episode.CreatedAt,
                UpdatedAt = episode.UpdatedAt,
            }));
        }

        // Episodes go with their seasons.
        db.ProjectSeasons.RemoveRange(seasons);
    }
}
