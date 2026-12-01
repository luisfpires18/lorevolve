using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Trash;

namespace LorEvolve.Api.Features.Selection;

/// <summary>One selectable row: its id and the name a confirmation can show.</summary>
public sealed record SelectionId(Guid Id, string Name);

/// <summary>Every row a grid matches, for Select all: the rows and how many, with no page.</summary>
public sealed record SelectionIds(IReadOnlyList<SelectionId> Items, int TotalCount);

/// <summary>
/// The reads Select all makes: every matching id of a Lore list, a project's entries and the Trash. Each reuses the code its
/// list runs and the capability its bulk action asks, so Select all never names a row the caller could not act on.
/// </summary>
public static class SelectionEndpoints
{
    public static IEndpointRouteBuilder MapSelectionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/universes/{universeId:guid}/entities/ids", EntityIdsEndpoint.ListAsync)
            .WithTags("Selection")
            .WithName("ListEntityIds")
            .RequireAuthorization();
        endpoints.MapGet("/api/projects/{projectId:guid}/entities/ids", ProjectEntityIds.ListAsync)
            .WithTags("Selection")
            .WithName("ListProjectEntityIds")
            .RequireAuthorization();
        endpoints.MapGet("/api/universes/{universeId:guid}/trash/keys", TrashKeys.ListAsync)
            .WithTags("Selection")
            .WithName("ListTrashKeys")
            .RequireAuthorization();

        return endpoints;
    }
}
