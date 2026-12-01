using System.Security.Claims;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.CanonIntegrity;
using LorEvolve.Api.Features.Universes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Stories;

/// <summary>The arc reorder (ADR 0070): one story's live arcs in a new order.</summary>
public static partial class PlotArcEndpoints
{
    /// <summary>
    /// Replaces the story's whole arc order in one transaction. The request must name every arc in this story
    /// exactly once; a partial list, a repeated id or an id from anywhere else is refused, and the refusal says the
    /// same thing for a foreign id as for a missing one. Chapters stay in their arcs, in their order.
    /// </summary>
    private static async Task<IResult> ReorderAsync(
        Guid universeId,
        Guid storyId,
        [FromBody] PlotArcOrderRequest request,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        if (await UniverseAccess.DenyAsync(db, universeId, principal, UniverseCapability.EditContent, cancellationToken) is { } denied)
        {
            return denied;
        }

        return await ReorderCoreAsync(db, universeId, storyId, request, cancellationToken);
    }

    /// <summary>
    /// The reorder itself, shared with an approved AI change (ADR 0048). In the caller's transaction when it has one, else
    /// its own. Access is the caller's.
    /// </summary>
    internal static async Task<IResult> ReorderCoreAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Guid storyId,
        PlotArcOrderRequest request,
        CancellationToken cancellationToken)
    {
        await using var transaction = await JoinedTransaction.BeginAsync(db, cancellationToken);

        var story = await StoryEndpoints.FindAsync(db, universeId, storyId, cancellationToken);
        if (story is null)
        {
            return Results.NotFound();
        }

        if (request.PlotArcIds is not { } ids)
        {
            return Refused("List the story's arcs in order.");
        }

        if (ids.Distinct().Count() != ids.Count)
        {
            return Refused("List each arc once.");
        }

        var arcs = await db.PlotArcs
            .Where(arc => arc.StoryId == storyId && arc.DeletedAt == null)
            .ToListAsync(cancellationToken);

        var byId = arcs.ToDictionary(arc => arc.Id);

        if (ids.Count != arcs.Count || ids.Any(id => !byId.ContainsKey(id)))
        {
            return Refused("List every arc in this story exactly once.");
        }

        try
        {
            await PlotOrder.PlaceArcsAsync(db, [.. ids.Select(id => byId[id])], cancellationToken);

            story.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException failure) when (DatabaseFailures.IsConstraintViolation(failure))
        {
            return OrderChanged();
        }

        await transaction.CommitAsync(cancellationToken);

        return Results.Ok(await LoadArcsAsync(db, storyId, null, cancellationToken));

        static IResult Refused(string message) =>
            Problems.Field("plotArcIds", message);
    }

    // ---------- Shared ----------
}
