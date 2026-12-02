using System.Security.Claims;
using LorEvolve.Api.Common;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.CanonIntegrity;
using LorEvolve.Api.Features.Lore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>A node save (#295, #598, #665): text, a panel's script, its status and its lore link, over its version.</summary>
public static partial class StructureEndpoints
{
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
}
