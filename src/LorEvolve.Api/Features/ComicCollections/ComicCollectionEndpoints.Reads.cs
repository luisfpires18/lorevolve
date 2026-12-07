using System.Security.Claims;
using LorEvolve.Api.Data;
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
            .Select(node => new ComicNodeResponse(node.Id, node.ProjectId!.Value, node.Project!.Name, node.Level, node.Title))
            .ToListAsync(cancellationToken);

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
                        entry.Title,
                        entry.ProjectKind == ProjectKind.Comic
                            && entry.ProjectUniverseId == universeId
                            && (collection.ProjectId == null || collection.ProjectId == entry.ProjectId)
                            && ComicCollectionKinds.Allows(collection.Kind, entry.Level)))
                    .ToList()))
            .ToList();

        return Results.Ok(new ComicCollectionsResponse(response, candidates));
    }
}
