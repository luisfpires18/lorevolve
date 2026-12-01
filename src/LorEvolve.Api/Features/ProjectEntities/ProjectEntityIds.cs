using System.Security.Claims;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Selection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Features.ProjectEntities.ProjectEntityTypeEndpoints;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// Every entry of a project the list matches under the same type, search and field filters, as ids and names with no page:
/// what Select all reads. It asks <see cref="ProjectEntityListQuery"/>, the code the list runs. Gated like Move to Trash:
/// the project's write access, then the universe's Manage Trash.
/// </summary>
internal static class ProjectEntityIds
{
    internal static async Task<IResult> ListAsync(
        Guid projectId,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken,
        [FromQuery] Guid? typeId = null,
        [FromQuery] string? q = null,
        [FromQuery] bool includeDescendants = false,
        [FromQuery(Name = "field")] string[]? field = null,
        [FromQuery] bool exact = false)
    {
        if (await ProjectEntityTrash.TrashDeniedAsync(db, projectId, principal, cancellationToken) is { } denied)
        {
            return denied;
        }

        if (q is { Length: > ProjectEntityEndpoints.MaxSearchLength })
        {
            return Problems.Field("q", $"Search can be at most {ProjectEntityEndpoints.MaxSearchLength} characters.");
        }

        var universeId = await db.CreativeProjects.AsNoTracking()
            .Where(project => project.Id == projectId)
            .Select(project => project.UniverseId)
            .FirstAsync(cancellationToken);

        var (matching, refused) = await ProjectEntityListQuery.MatchingAsync(
            db, universeId, projectId, typeId, includeDescendants, q, exact, field, cancellationToken);

        if (refused is not null)
        {
            return refused;
        }

        var items = await matching
            .OrderBy(entry => entry.Id)
            .Select(entry => new SelectionId(entry.Id, entry.Name))
            .ToListAsync(cancellationToken);

        return Results.Ok(new SelectionIds(items, items.Count));
    }
}
