using System.Security.Claims;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Lore;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// The authored structure of a project whose format has rules (#290): one ordered tree of <see cref="ProjectNode"/>s,
/// shaped by <see cref="ProjectStructures"/>. A later format plugs in by adding its rule entry; nothing here changes.
///
/// <para>A project without a rule-backed format answers 404 on every route, the same "not here" a season route gives a
/// kind without seasons, and keeps its legacy structure in <see cref="SeriesEndpoints"/>. Access is the project's,
/// through <see cref="ProjectAccess"/>.</para>
///
/// <para>A Writing story's id reaches the same routes (#616) through <see cref="StructureOwner"/>: its nodes are its
/// custom levels below Beat, each anchored to a beat. The writes live in StructureEndpoints.Writes.cs.</para>
/// </summary>
public static partial class StructureEndpoints
{
    /// <summary>The 409 for a node save written over a version that is no longer current (ADR 0043).</summary>
    public const string NodeChangedCode = "project_node_changed";

    public static IEndpointRouteBuilder MapStructureEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/projects/{projectId:guid}/structure")
            .WithTags("Project structure")
            .RequireAuthorization();

        group.MapGet("/", TreeAsync).WithName("GetProjectStructure");
        group.MapGet("/{nodeId:guid}", GetNodeAsync).WithName("GetProjectNode");
        group.MapPost("/", CreateNodeAsync).WithName("CreateProjectNode");
        group.MapPut("/{nodeId:guid}", UpdateNodeAsync).WithName("UpdateProjectNode");
        group.MapDelete("/{nodeId:guid}", DeleteNodeAsync).WithName("DeleteProjectNode");
        group.MapPost("/{nodeId:guid}/move", MoveNodeAsync).WithName("MoveProjectNode");

        return endpoints;
    }

    private static async Task<IResult> TreeAsync(
        Guid projectId,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        var (owner, denied) = await StructureOwner.ResolveAsync(db, projectId, principal, write: false, cancellationToken);

        if (denied is not null)
        {
            return denied;
        }

        // Bodies are left out: a film's scripts are a great deal of text, and one node's body has its own route.
        var nodes = await db.ProjectNodes.AsNoTracking()
            .Where(owner!.Nodes)
            .OrderBy(node => node.BeatId)
            .ThenBy(node => node.ParentId)
            .ThenBy(node => node.SortOrder)
            .Select(node => new ProjectNodeSummary(
                node.Id,
                node.ParentId,
                node.Level,
                node.Title,
                node.Summary,
                node.Body != null ? node.Body.Length : 0,
                node.SortOrder,
                node.Version,
                node.CanonStatus,
                null,
                node.BeatId))
            .ToListAsync(cancellationToken);

        // A page's or panel's picture (#295), never its script: the tree stays small.
        var images = await db.ProjectNodeImages.AsNoTracking()
            .Where(image => image.Node!.ProjectId == projectId)
            .ToDictionaryAsync(image => image.NodeId, cancellationToken);

        nodes = [.. nodes.Select(node => images.TryGetValue(node.Id, out var image)
            ? node with { Image = FieldImageRef.Of(image) }
            : node)];

        var (levels, rules) = (ProjectLevels.Summaries(owner.Structure.Levels), owner.Structure.Rules);
        return Results.Ok(new ProjectStructureTree(owner.Format!, rules.Roots, rules.Children, nodes, levels));
    }

    private static async Task<IResult> GetNodeAsync(
        Guid projectId,
        Guid nodeId,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        var (owner, denied) = await StructureOwner.ResolveAsync(db, projectId, principal, write: false, cancellationToken);

        if (denied is not null)
        {
            return denied;
        }

        var node = await db.ProjectNodes.AsNoTracking()
            .Where(owner!.Nodes)
            .FirstOrDefaultAsync(candidate => candidate.Id == nodeId, cancellationToken);

        if (node is null)
        {
            return Results.NotFound();
        }

        var image = await db.ProjectNodeImages.AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.NodeId == nodeId, cancellationToken);

        return Results.Ok(await DescribeAsync(db, owner, node, image, cancellationToken));
    }

    /// <summary>The node with its lore link's name (#665), read by id as the legacy panel's: no foreign key.</summary>
    private static async Task<ProjectNodeDetail> DescribeAsync(
        LorEvolveDbContext db,
        StructureOwner owner,
        ProjectNode node,
        ProjectNodeImage? image,
        CancellationToken cancellationToken) =>
        Describe(node, image) with
        {
            CanonEntityName = owner.Project is { } project
                ? await CanonLink.NameAsync(db, project.UniverseId, node.CanonEntityId, cancellationToken)
                : null,
        };

    private static ProjectNodeDetail Describe(ProjectNode node, ProjectNodeImage? image) => new(
        node.Id,
        node.ParentId,
        node.Level,
        node.Title,
        node.Summary,
        node.Body,
        node.SortOrder,
        node.CreatedAt,
        node.UpdatedAt,
        node.Version,
        node.CanonStatus,
        node.Dialogue,
        node.Caption,
        node.Sfx,
        node.Notes,
        image is null ? null : FieldImageRef.Of(image),
        node.BeatId,
        node.CanonEntityId);

    private static Dictionary<string, string[]>? ValidateText(string? title, string? summary, string? body)
    {
        var errors = new Dictionary<string, string[]>();

        if (title is not null && title.Trim().Length > SeriesLimits.NameMaxLength)
        {
            errors["title"] = ["That title is too long."];
        }

        if (summary is { Length: > SeriesLimits.SummaryMaxLength })
        {
            errors["summary"] = ["That summary is too long."];
        }

        if (body is { Length: > SeriesLimits.ScriptMaxLength })
        {
            errors["body"] = ["That text is too long to save in one piece."];
        }

        return errors.Count == 0 ? null : errors;
    }
}
