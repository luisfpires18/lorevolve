using LorEvolve.Api.Data;
using LorEvolve.Api.Features.ComicCollections;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// A Comic's legacy rows become nodes and Volumes with their ids, order and dates, and are removed (#666, ADR 0074
/// amended). The save caps are not applied: losing rows is worse than passing one.
/// </summary>
public static class ComicLegacyConversion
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

        if (project.Kind != ProjectKind.Comic || seasons.Count == 0)
        {
            return;
        }

        var pages = (await db.ProjectPages
                .Include(page => page.Panels)
                .Where(page => page.Episode!.Season!.ProjectId == project.Id)
                .ToListAsync(cancellationToken))
            .ToLookup(page => page.EpisodeId);

        // Linked entries that still exist, in the Trash or not: a restore brings the name back. An erased one is dropped.
        var linked = pages.SelectMany(group => group).SelectMany(page => page.Panels)
            .Where(panel => panel.CanonEntityId is not null)
            .Select(panel => panel.CanonEntityId!.Value)
            .Distinct()
            .ToList();
        var existing = (await db.Entities
                .Where(entity => entity.UniverseId == project.UniverseId && linked.Contains(entity.Id))
                .Select(entity => entity.Id)
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var resolved = await ProjectLevels.ResolveAsync(db, project, cancellationToken)
            ?? throw new InvalidOperationException("The project's format has no node structure.");
        var fitted = ComicLegacyLevels.Fit(project.Id, resolved.Levels);

        if (fitted.Changed)
        {
            var rows = db.Set<ProjectLevel>().Where(level => level.ProjectId == project.Id);
            await ProjectLevels.SaveRowsAsync(db, rows, project.Id, null, fitted.Levels, cancellationToken);
        }

        var root = (await db.ProjectNodes
            .Where(node => node.ProjectId == project.Id && node.ParentId == null)
            .MaxAsync(node => (int?)node.SortOrder, cancellationToken) ?? -1) + 1;
        var place = (await db.ComicCollections
            .Where(collection => collection.ProjectId == project.Id)
            .MaxAsync(collection => (int?)collection.SortOrder, cancellationToken) ?? -1) + 1;

        ProjectNode Node(Guid id, Guid? parent, string level, int order, DateTime created, DateTime updated)
        {
            var node = new ProjectNode
            {
                Id = id,
                ProjectId = project.Id,
                ParentId = parent,
                Level = level,
                SortOrder = order,
                CreatedAt = created,
                UpdatedAt = updated,
            };
            db.ProjectNodes.Add(node);
            return node;
        }

        foreach (var season in seasons)
        {
            var volume = new ComicCollection
            {
                Id = season.Id,
                UniverseId = project.UniverseId,
                ProjectId = project.Id,
                Kind = ComicCollectionKinds.Volume,
                Name = season.Name,
                Summary = season.Summary,
                SortOrder = place++,
                CreatedAt = season.CreatedAt,
                UpdatedAt = season.UpdatedAt,
            };
            db.ComicCollections.Add(volume);

            var entry = 0;

            foreach (var episode in season.Episodes.OrderBy(item => item.SortOrder).ThenBy(item => item.CreatedAt))
            {
                var unit = Node(episode.Id, null, fitted.UnitKey, root++, episode.CreatedAt, episode.UpdatedAt);
                (unit.Title, unit.Summary, unit.Body, unit.Version) =
                    (episode.Title, episode.Synopsis, episode.Script, episode.Version);
                db.ComicCollectionEntries.Add(new ComicCollectionEntry
                {
                    Id = Guid.NewGuid(),
                    CollectionId = volume.Id,
                    NodeId = unit.Id,
                    SortOrder = entry++,
                });

                foreach (var page in pages[episode.Id])
                {
                    var sheet = Node(page.Id, unit.Id, "page", page.SortOrder, page.CreatedAt, page.UpdatedAt);
                    // A node's notes are a panel's script field, refused elsewhere; the page editor shows and saves the text.
                    (sheet.Title, sheet.Body) = (page.Name, page.Notes);

                    foreach (var panel in page.Panels)
                    {
                        var frame = Node(panel.Id, sheet.Id, "panel", panel.SortOrder, panel.CreatedAt, panel.UpdatedAt);
                        (frame.Body, frame.Dialogue) = (panel.Description, panel.Dialogue);
                        frame.CanonEntityId = panel.CanonEntityId is { } shown && existing.Contains(shown) ? shown : null;
                    }
                }
            }
        }

        // Episodes, pages and panels go with their seasons.
        db.ProjectSeasons.RemoveRange(seasons);
    }
}
