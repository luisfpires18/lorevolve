using System.Security.Claims;
using LorEvolve.Api.Common;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.CanonIntegrity;
using LorEvolve.Api.Features.Projects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// The node move (#290) and the sibling and subtree reads every write uses. A Writing story's node (#616) moved to
/// another beat takes its subtree with it.
/// </summary>
public static partial class StructureEndpoints
{
    /// <summary>
    /// Reorders a node among its siblings, or moves it under another parent when the rules allow its level there. A
    /// node never moves into its own subtree. Both sibling lists are renumbered. A story node moved to another beat
    /// takes its whole subtree with it (#616); a story root move without a beat stays on its beat.
    /// </summary>
    private static async Task<IResult> MoveNodeAsync(
        Guid projectId,
        Guid nodeId,
        [FromBody] ProjectNodeMove request,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        var (owner, denied) = await StructureOwner.ResolveAsync(db, projectId, principal, write: true, cancellationToken);

        if (denied is not null)
        {
            return denied;
        }

        if (!owner!.IsStory && request.BeatId is not null)
        {
            return NotABeat();
        }

        await using var transaction = await JoinedTransaction.BeginAsync(db, cancellationToken);

        var node = await db.ProjectNodes
            .Where(owner.Nodes)
            .FirstOrDefaultAsync(candidate => candidate.Id == nodeId, cancellationToken);

        if (node is null)
        {
            return Results.NotFound();
        }

        var (oldParentId, oldBeatId) = (node.ParentId, node.BeatId);
        var parentLevel = owner.RootParent;
        var beatId = oldBeatId;

        if (request.ParentId is { } parentId)
        {
            // The owner's tree without bodies, to walk up from the new parent and look for the moving node.
            var tree = await db.ProjectNodes.AsNoTracking()
                .Where(owner.Nodes)
                .Select(candidate => new { candidate.Id, candidate.ParentId, candidate.Level, candidate.BeatId })
                .ToDictionaryAsync(candidate => candidate.Id, cancellationToken);

            if (!tree.TryGetValue(parentId, out var parent))
            {
                return Problems.Field("parentId", "That parent is not part of this project.");
            }

            if (request.BeatId is { } given && given != parent.BeatId)
            {
                return Problems.Field("beatId", "An item sits on its parent's beat.");
            }

            for (Guid? at = parentId; at is { } current; at = tree[current].ParentId)
            {
                if (current == nodeId)
                {
                    return Problems.Field("parentId", "An item can't move inside itself.");
                }
            }

            (parentLevel, beatId) = (parent.Level, parent.BeatId);
        }
        else if (request.BeatId is { } given && given != oldBeatId)
        {
            if (!await owner.HoldsBeatAsync(db, given, cancellationToken))
            {
                return Problems.Field("beatId", "That beat is not part of this story.");
            }

            beatId = given;
        }

        if ((request.ParentId != oldParentId || beatId != oldBeatId)
            && !ProjectStructures.Allows(owner.Structure.Rules, parentLevel, node.Level))
        {
            return Problems.Field("parentId", "This item can't sit there.");
        }

        if (beatId != oldBeatId)
        {
            var subtree = await SubtreeAsync(db, owner, nodeId, cancellationToken);
            await db.ProjectNodes
                .Where(candidate => subtree.Contains(candidate.Id) && candidate.Id != nodeId)
                .ExecuteUpdateAsync(setters => setters.SetProperty(candidate => candidate.BeatId, beatId), cancellationToken);
            node.BeatId = beatId;
        }

        node.ParentId = request.ParentId;

        var siblings = await Siblings(db, owner, beatId, request.ParentId)
            .Where(candidate => candidate.Id != nodeId)
            .ToListAsync(cancellationToken);

        siblings.Insert(Math.Clamp(request.Place, 0, siblings.Count), node);
        node.UpdatedAt = DateTime.UtcNow;

        await db.SaveChangesAsync(cancellationToken);
        await SeriesEndpoints.PlaceAsync(db, siblings, item => item.SortOrder, (item, order) => item.SortOrder = order, cancellationToken);

        if (oldParentId != request.ParentId || oldBeatId != beatId)
        {
            var left = await Siblings(db, owner, oldBeatId, oldParentId).ToListAsync(cancellationToken);
            await SeriesEndpoints.PlaceAsync(db, left, item => item.SortOrder, (item, order) => item.SortOrder = order, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return Results.NoContent();
    }

    private static IResult NotABeat() => Problems.Field("beatId", "Only a story's item sits under a beat.");

    private static IQueryable<ProjectNode> Siblings(LorEvolveDbContext db, StructureOwner owner, Guid? beatId, Guid? parentId) =>
        db.ProjectNodes
            .Where(owner.Nodes)
            .Where(node => node.BeatId == beatId && node.ParentId == parentId)
            .OrderBy(node => node.SortOrder);

    /// <summary>The node and every node under it, by walking the owner's parent links.</summary>
    private static async Task<HashSet<Guid>> SubtreeAsync(
        LorEvolveDbContext db,
        StructureOwner owner,
        Guid nodeId,
        CancellationToken cancellationToken)
    {
        var links = await db.ProjectNodes.AsNoTracking()
            .Where(owner.AllNodes)
            .Where(node => node.ParentId != null)
            .Select(node => new { node.Id, Parent = node.ParentId!.Value })
            .ToListAsync(cancellationToken);
        var children = links.ToLookup(link => link.Parent, link => link.Id);

        var subtree = new HashSet<Guid> { nodeId };
        var pending = new Stack<Guid>([nodeId]);
        while (pending.TryPop(out var current))
        {
            foreach (var child in children[current].Where(subtree.Add))
            {
                pending.Push(child);
            }
        }

        return subtree;
    }
}
