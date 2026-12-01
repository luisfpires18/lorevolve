using System.Security.Claims;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Universes;

namespace LorEvolve.Api.Features.Trash;

/// <summary>One Trash row's identity: its kind and its id. Two kinds can share an id, so they are two rows.</summary>
public sealed record TrashKey(TrashItemKind Kind, Guid Id, string Name);

public sealed record TrashKeysResponse(IReadOnlyList<TrashKey> Items, int TotalCount);

/// <summary>
/// Every row of the universe's Trash as kind, id and name, with no page: what Select all reads. It reads the rows the list
/// reads (<see cref="TrashEndpoints.LoadRowsAsync"/>) and gates like it, by Manage Trash.
/// </summary>
internal static class TrashKeys
{
    internal static async Task<IResult> ListAsync(
        Guid universeId,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        if (await UniverseAccess.DenyAsync(db, universeId, principal, UniverseCapability.ManageTrash, cancellationToken) is { } denied)
        {
            return denied;
        }

        var rows = await TrashEndpoints.LoadRowsAsync(db, universeId, cancellationToken);

        var items = rows
            .OrderByDescending(row => row.TrashedAt.Ticks)
            .ThenBy(row => row.Kind)
            .ThenBy(row => row.Id.ToString(), StringComparer.Ordinal)
            .Select(row => new TrashKey(row.Kind, row.Id, row.Name))
            .ToList();

        return Results.Ok(new TrashKeysResponse(items, items.Count));
    }
}
