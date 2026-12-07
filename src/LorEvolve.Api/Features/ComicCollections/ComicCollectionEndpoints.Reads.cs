using System.Security.Claims;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using LorEvolve.Api.Features.Universes;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.ComicCollections;

public static partial class ComicCollectionEndpoints
{
    /// <summary>Every collection in order with its entries, plus every node of the universe's Comic projects one can hold.</summary>
    private static async Task<IResult> ListAsync(
        Guid universeId,
        Guid? projectId,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        if (await UniverseAccess.DenyAsync(db, universeId, principal, UniverseCapability.Read, cancellationToken) is { } denied)
        {
            return denied;
        }

        var collections = await db.ComicCollections.AsNoTracking()
            .Where(collection => collection.UniverseId == universeId && collection.ProjectId == projectId)
            .OrderBy(collection => collection.Kind)
            .ThenBy(collection => collection.SortOrder)
            .Select(collection => new
            {
                collection.Id,
                collection.Kind,
                collection.ProjectId,
                collection.Name,
                collection.Summary,
                collection.SortOrder,
                collection.Version,
                Entries = collection.Entries
                    .OrderBy(entry => entry.SortOrder)
                    .Select(entry => new
                    {
                        entry.NodeId,
                        ProjectId = entry.Node!.ProjectId!.Value,
                        ProjectName = entry.Node.Project!.Name,
                        ProjectKind = entry.Node.Project.Kind,
                        ProjectUniverseId = entry.Node.Project.UniverseId,
                        entry.Node.Level,
                        entry.Node.Title,
                    })
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        var levels = ComicCollectionKinds.Levels[projectId is null ? ComicCollectionKinds.StoryArc : ComicCollectionKinds.Volume];
        var candidates = await db.ProjectNodes.AsNoTracking()
            .Where(node => node.Project!.UniverseId == universeId
                && node.Project.Kind == ProjectKind.Comic
                && levels.Contains(node.Level)
                && (projectId == null || node.ProjectId == projectId))
            .OrderBy(node => node.Project!.Name)
            .ThenBy(node => node.ProjectId)
            .ThenBy(node => node.SortOrder)
            .ThenBy(node => node.CreatedAt)
            .Select(node => new ComicNodeResponse(node.Id, node.ProjectId!.Value, node.Project!.Name, node.Level, null, node.Title))
            .ToListAsync(cancellationToken);

        var labels = await LevelLabelsAsync(
            db,
            [.. candidates.Select(node => node.ProjectId).Union(collections.SelectMany(c => c.Entries).Select(e => e.ProjectId))],
            cancellationToken);

        // Guard on read: an entry whose node no longer fits (project kind, level or universe changed) is flagged, not deleted.
        var response = collections.Select(collection => new ComicCollectionResponse(
                collection.Id,
                collection.Kind,
                collection.ProjectId,
                collection.Name,
                collection.Summary,
                collection.SortOrder,
                collection.Version,
                collection.Entries.Select(entry => new ComicEntryResponse(
                        entry.NodeId,
                        entry.ProjectId,
                        entry.ProjectName,
                        entry.Level,
                        labels.GetValueOrDefault((entry.ProjectId, entry.Level)),
                        entry.Title,
                        entry.ProjectKind == ProjectKind.Comic
                            && entry.ProjectUniverseId == universeId
                            && (collection.ProjectId == null || collection.ProjectId == entry.ProjectId)
                            && ComicCollectionKinds.Allows(collection.Kind, entry.Level)))
                    .ToList()))
            .ToList();

        return Results.Ok(new ComicCollectionsResponse(
            response,
            [.. candidates.Select(node => node with { LevelLabel = labels.GetValueOrDefault((node.ProjectId, node.Level)) })]));
    }

    /// <summary>The saved level names of these projects. A project on its defaults has no rows, so no labels.</summary>
    private static async Task<Dictionary<(Guid, string), string?>> LevelLabelsAsync(
        LorEvolveDbContext db,
        List<Guid> projectIds,
        CancellationToken cancellationToken)
    {
        var labels = new Dictionary<(Guid, string), string?>();
        if (projectIds.Count == 0)
        {
            return labels;
        }

        var rows = await db.Set<ProjectLevel>().AsNoTracking()
            .Where(level => level.ProjectId != null && projectIds.Contains(level.ProjectId.Value))
            .Select(level => new { ProjectId = level.ProjectId!.Value, level.Key, level.Label })
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            labels[(row.ProjectId, row.Key)] = row.Label;
        }

        return labels;
    }
}
