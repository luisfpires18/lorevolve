using System.Security.Claims;
using LorEvolve.Api.Common;
using LorEvolve.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// A project's structure levels (#615, ADR 0074): read, replace the ordered list, restore the defaults. A save never
/// strands a node: a removal, reorder or tightened optional flag that would leave a node where the new rules do not
/// allow it is refused with counts. Every check that reads the database runs inside the write's transaction. A Writing
/// story's id reads and writes the story's own levels (#616) through <see cref="StructureOwner"/>.
/// </summary>
public static class ProjectLevelEndpoints
{
    public static IEndpointRouteBuilder MapProjectLevelEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/projects/{projectId:guid}/levels")
            .WithTags("Project structure")
            .RequireAuthorization();

        group.MapGet("/", GetAsync).WithName("GetProjectLevels");
        group.MapPut("/", SaveAsync).WithName("SaveProjectLevels");
        group.MapDelete("/", RestoreAsync).WithName("RestoreProjectLevels");

        return endpoints;
    }

    private static async Task<IResult> GetAsync(
        Guid projectId,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        var (owner, denied) = await StructureOwner.ResolveAsync(db, projectId, principal, write: false, cancellationToken);

        return denied ?? Results.Ok(Response(owner!.Id, owner.Structure.Levels, owner.Structure.IsDefault));
    }

    private static async Task<IResult> SaveAsync(
        Guid projectId,
        ProjectLevelsRequest request,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        if (ProjectLevelValidation.Shape(request) is { } invalid)
        {
            return invalid;
        }

        // On SQLite this is BEGIN IMMEDIATE: the resolve, version and fit checks and the write see one state.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var (owner, denied) = await StructureOwner.ResolveAsync(db, projectId, principal, write: true, cancellationToken);

        if (denied is not null)
        {
            return denied;
        }

        var current = owner!.Structure.Levels;
        var (next, refused) = ProjectLevelValidation.Against(request.Levels!, current, owner.DefaultKeys);

        if ((refused ?? (owner.IsStory ? ProjectLevelValidation.Writing(next!) : null)) is { } notFitting)
        {
            return notFitting;
        }

        if (Stale(current, request.ExpectedVersion) is { } stale)
        {
            return stale;
        }

        if (owner.IsStory && await ProjectLevels.ArcConflictAsync(db, owner.Id, next!, cancellationToken) is { } arcs)
        {
            return arcs;
        }

        if (await ProjectLevels.StrandedAsync(db, owner.AllNodes, owner.RootParent, ProjectLevels.RulesOf(next!), cancellationToken) is { Count: > 0 } stranded)
        {
            return ProjectLevels.StructureConflict(stranded);
        }

        await ProjectLevels.SaveRowsAsync(
            db, owner.SavedLevels(db), owner.Project?.Id, owner.Story?.Id, next!, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Ok(Response(owner.Id, next!, isDefault: false));
    }

    /// <summary>Restore the defaults: clears the saved rows when every node fits the default list.</summary>
    private static async Task<IResult> RestoreAsync(
        Guid projectId,
        string? expectedVersion,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(expectedVersion))
        {
            return Problems.Field("expectedVersion", "Send the version these levels were read at.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var (owner, denied) = await StructureOwner.ResolveAsync(db, projectId, principal, write: true, cancellationToken);

        if (denied is not null)
        {
            return denied;
        }

        if (Stale(owner!.Structure.Levels, expectedVersion) is { } stale)
        {
            return stale;
        }

        var defaults = owner.Defaults;

        if (await ProjectLevels.StrandedAsync(db, owner.AllNodes, owner.RootParent, ProjectLevels.RulesOf(defaults), cancellationToken) is { Count: > 0 } stranded)
        {
            return ProjectLevels.StructureConflict(stranded);
        }

        await owner.SavedLevels(db).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Ok(Response(owner.Id, defaults, isDefault: true));
    }

    /// <summary>The stale-version 409 in <see cref="EditVersion.Changed"/>'s shape, with a string version.</summary>
    private static IResult? Stale(IReadOnlyList<ProjectLevels.ResolvedLevel> current, string? expectedVersion) =>
        ProjectLevels.VersionOf(current) is var version && version == expectedVersion
            ? null
            : Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Levels changed",
                detail: "These levels were changed after they were opened here. Nothing was overwritten.",
                extensions: new Dictionary<string, object?> { ["code"] = ProjectLevels.LevelsChangedCode, ["currentVersion"] = version });

    private static ProjectLevelsResponse Response(Guid id, IReadOnlyList<ProjectLevels.ResolvedLevel> levels, bool isDefault) =>
        new(id, ProjectLevels.Summaries(levels), ProjectLevels.VersionOf(levels), isDefault, IsEditable: true);
}
