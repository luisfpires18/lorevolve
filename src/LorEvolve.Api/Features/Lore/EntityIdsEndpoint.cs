using System.Security.Claims;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Selection;
using LorEvolve.Api.Features.Universes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Lore;

/// <summary>
/// Every entry the Lore list matches under the same filters, as ids and names with no page: what Select all reads. It asks
/// <see cref="EntityListFilter"/>, the code the list itself runs, so the two cannot disagree. Gated by Manage Trash, the
/// capability Move to Trash asks, so Select all only names entries the caller may act on.
/// </summary>
internal static class EntityIdsEndpoint
{
    internal static async Task<IResult> ListAsync(
        Guid universeId,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken,
        [FromQuery] string? search = null,
        [FromQuery] Guid? entityTypeId = null,
        [FromQuery] Guid? entityTypeGroupId = null,
        [FromQuery] CanonStatus? canonStatus = null,
        [FromQuery] string? tag = null,
        [FromQuery] bool includeArchived = false,
        [FromQuery] bool familyTreeEligible = false,
        [FromQuery] bool includeDescendants = false,
        [FromQuery(Name = "field")] string[]? field = null,
        [FromQuery] bool exact = false,
        [FromQuery] bool namesOnly = false)
    {
        if (await UniverseAccess.DenyAsync(db, universeId, principal, UniverseCapability.ManageTrash, cancellationToken) is { } denied)
        {
            return denied;
        }

        var filter = await EntityListFilter.ApplyAsync(
            db,
            universeId,
            new EntityListCriteria(search, entityTypeId, entityTypeGroupId, canonStatus, tag, includeArchived, familyTreeEligible, includeDescendants, field, exact, namesOnly),
            cancellationToken);

        if (filter.Refused is not null)
        {
            return filter.Refused;
        }

        if (filter.NoMatch)
        {
            return Results.Ok(new SelectionIds([], 0));
        }

        var matching = filter.Matches is null
            ? filter.Query
            : filter.Query.Join(filter.Matches, entity => entity.Id, match => match.EntityId, (entity, _) => entity);

        // Every row, no page: ids and names are small, and the order is only there to make the answer stable.
        var items = await matching
            .OrderBy(entity => entity.Id)
            .Select(entity => new SelectionId(entity.Id, entity.Name))
            .ToListAsync(cancellationToken);

        return Results.Ok(new SelectionIds(items, items.Count));
    }
}
