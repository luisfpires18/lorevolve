using System.Security.Claims;
using LorEvolve.Api.Common;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.CanonIntegrity;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Media;
using LorEvolve.Api.Features.Projects;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// The node writes (#290): create, save, delete; the move is in StructureEndpoints.Moves.cs. Siblings are the nodes
/// of one owner under one parent and, for a Writing story (#616), on one beat: a story's roots are ordered per beat,
/// never story-wide, and every node of a subtree carries its root's beat.
/// </summary>
public static partial class StructureEndpoints
{
    private static async Task<IResult> CreateNodeAsync(
        Guid projectId,
        [FromBody] ProjectNodeRequest request,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        var (owner, denied) = await StructureOwner.ResolveAsync(db, projectId, principal, write: true, cancellationToken);

        if (denied is not null)
        {
            return denied;
        }

        if (ValidateText(request.Title, request.Summary, request.Body) is { } errors)
        {
            return Results.ValidationProblem(errors);
        }

        if (!owner!.IsStory && request.BeatId is not null)
        {
            return NotABeat();
        }

        await using var transaction = await JoinedTransaction.BeginAsync(db, cancellationToken);

        var level = request.Level?.Trim() ?? "";
        string? parentLevel = owner.RootParent;
        Guid? beatId = null;

        if (owner.IsStory && owner.Defaults.Any(builtIn => builtIn.Key == level))
        {
            return Problems.Field("level", "A story's own levels below Beat are the ones added here.");
        }

        if (request.ParentId is { } parentId)
        {
            var parent = await db.ProjectNodes
                .Where(owner.Nodes)
                .Where(node => node.Id == parentId)
                .Select(node => new { node.Level, node.BeatId })
                .FirstOrDefaultAsync(cancellationToken);

            if (parent is null)
            {
                return Problems.Field("parentId", "That parent is not part of this project.");
            }

            if (request.BeatId is { } given && given != parent.BeatId)
            {
                return Problems.Field("beatId", "An item sits on its parent's beat.");
            }

            (parentLevel, beatId) = (parent.Level, parent.BeatId);
        }
        else if (owner.IsStory)
        {
            if (request.BeatId is not { } given)
            {
                return Problems.Field("beatId", "Choose the beat it sits under.");
            }

            if (!await owner.HoldsBeatAsync(db, given, cancellationToken))
            {
                return Problems.Field("beatId", "That beat is not part of this story.");
            }

            beatId = given;
        }

        if (!ProjectStructures.Allows(owner.Structure.Rules, parentLevel, level))
        {
            return Problems.Field("level", parentLevel is null
                ? "That level can't sit at the top of this project's structure."
                : "That level can't sit inside this one.");
        }

        if (await db.ProjectNodes.CountAsync(owner.AllNodes, cancellationToken) >= StructureLimits.MaxNodesPerProject)
        {
            return Problems.Field("level", "This project holds as many items as it can.");
        }

        var siblings = await Siblings(db, owner, beatId, request.ParentId).ToListAsync(cancellationToken);
        var now = DateTime.UtcNow;
        var node = new ProjectNode
        {
            Id = Guid.NewGuid(),
            ProjectId = owner.Project?.Id,
            StoryId = owner.Story?.Id,
            BeatId = beatId,
            ParentId = request.ParentId,
            Level = level,
            Title = LoreValidation.Normalize(request.Title),
            Summary = LoreValidation.Normalize(request.Summary),
            Body = LoreValidation.Normalize(request.Body),
            SortOrder = siblings.Count,
            CreatedAt = now,
            UpdatedAt = now,
        };

        db.ProjectNodes.Add(node);
        await db.SaveChangesAsync(cancellationToken);

        if (request.Place is { } place && place < siblings.Count)
        {
            siblings.Insert(Math.Max(place, 0), node);
            await SeriesEndpoints.PlaceAsync(db, siblings, item => item.SortOrder, (item, order) => item.SortOrder = order, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return Results.Created($"/api/projects/{projectId}/structure/{node.Id}", Describe(node, null));
    }

    private static async Task<IResult> UpdateNodeAsync(
        Guid projectId,
        Guid nodeId,
        [FromBody] ProjectNodeUpdate request,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        var (owner, denied) = await StructureOwner.ResolveAsync(db, projectId, principal, write: true, cancellationToken);

        if (denied is not null)
        {
            return denied;
        }

        if (ValidateText(request.Title, request.Summary, request.Body) is { } errors)
        {
            return Results.ValidationProblem(errors);
        }

        (string Field, string? Value)[] script =
        [
            ("dialogue", request.Dialogue),
            ("caption", request.Caption),
            ("sfx", request.Sfx),
            ("notes", request.Notes),
        ];

        if (script.FirstOrDefault(part => part.Value is { Length: > StructureLimits.ScriptFieldMaxLength }) is { Field: { } tooLong })
        {
            return Problems.Field(tooLong, "That text is too long.");
        }

        if (request.CanonStatus is { } status && !Enum.IsDefined(status))
        {
            return Problems.Field("canonStatus", "That is not a canon status LorEvolve knows.");
        }

        // A story node's backup carries no lore link, so only a project's node takes one (#665).
        if (owner!.Project is null && request.CanonEntityId is not null)
        {
            return Problems.Field("canonEntityId", "Only a project's item holds a lore link.");
        }

        await using var transaction = await JoinedTransaction.BeginAsync(db, cancellationToken);

        var node = await db.ProjectNodes
            .Where(owner.Nodes)
            .FirstOrDefaultAsync(candidate => candidate.Id == nodeId, cancellationToken);

        if (node is null)
        {
            return Results.NotFound();
        }

        if (!EditVersion.Matches(node.Version, request.ExpectedVersion))
        {
            return EditVersion.Changed(
                NodeChangedCode,
                "Item changed",
                "This item was changed after it was opened here. Nothing was overwritten.",
                node.Version);
        }

        if (node.Level != "panel"
            && script.FirstOrDefault(part => LoreValidation.Normalize(part.Value) is not null) is { Field: { } misplaced })
        {
            return Problems.Field(misplaced, "Only a panel holds script text.");
        }

        // A link kept as it was is not checked again, so a node whose entry went to the Trash still saves (#665).
        if (owner.Project is { } project
            && request.CanonEntityId != node.CanonEntityId
            && await CanonLink.CheckAsync(db, project.UniverseId, request.CanonEntityId, cancellationToken) is { } refused)
        {
            return refused;
        }

        node.Dialogue = LoreValidation.Normalize(request.Dialogue);
        node.Caption = LoreValidation.Normalize(request.Caption);
        node.Sfx = LoreValidation.Normalize(request.Sfx);
        node.Notes = LoreValidation.Normalize(request.Notes);
        node.Title = LoreValidation.Normalize(request.Title);
        node.Summary = LoreValidation.Normalize(request.Summary);
        node.Body = LoreValidation.Normalize(request.Body);
        node.CanonStatus = request.CanonStatus ?? node.CanonStatus;
        node.CanonEntityId = request.CanonEntityId;
        node.UpdatedAt = DateTime.UtcNow;
        node.Version++;

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var image = await db.ProjectNodeImages.AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.NodeId == nodeId, cancellationToken);

        return Results.Ok(await DescribeAsync(db, owner, node, image, cancellationToken));
    }

    /// <summary>Deletes the node and its whole subtree (the database cascade), then closes up its siblings.</summary>
    private static async Task<IResult> DeleteNodeAsync(
        Guid projectId,
        Guid nodeId,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        IMediaObjectStore store,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var (owner, denied) = await StructureOwner.ResolveAsync(db, projectId, principal, write: true, cancellationToken);

        if (denied is not null)
        {
            return denied;
        }

        await using var transaction = await JoinedTransaction.BeginAsync(db, cancellationToken);

        var node = await db.ProjectNodes
            .Where(owner!.Nodes)
            .FirstOrDefaultAsync(candidate => candidate.Id == nodeId, cancellationToken);

        if (node is null)
        {
            return Results.NotFound();
        }

        // The subtree's pictures (#295), read while their rows exist and swept once the cascade has committed.
        var subtree = await SubtreeAsync(db, owner, nodeId, cancellationToken);
        var pictureKeys = (await db.ProjectNodeImages
                .Where(image => subtree.Contains(image.NodeId))
                .Select(image => new { image.OriginalKey, image.CropKey })
                .ToListAsync(cancellationToken))
            .SelectMany(image => new[] { image.OriginalKey, image.CropKey })
            .ToArray();

        db.ProjectNodes.Remove(node);
        await db.SaveChangesAsync(cancellationToken);

        var siblings = await Siblings(db, owner, node.BeatId, node.ParentId).ToListAsync(cancellationToken);
        await SeriesEndpoints.PlaceAsync(db, siblings, item => item.SortOrder, (item, order) => item.SortOrder = order, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        await MediaObjectWrites.SweepAsync(store, loggerFactory.CreateLogger(NodeImageEndpoints.LoggerName), pictureKeys);

        return Results.NoContent();
    }
}
