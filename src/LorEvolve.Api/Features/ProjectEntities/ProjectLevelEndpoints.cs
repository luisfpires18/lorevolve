using System.Security.Claims;
using LorEvolve.Api.Common;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Projects;
using LorEvolve.Api.Features.Stories;
using LorEvolve.Api.Features.Universes;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Features.ProjectEntities.ProjectEntityTypeEndpoints;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// A project's structure levels (#615, ADR 0074): read, replace the ordered list, restore the defaults. A save never
/// strands a node: a removal, reorder or tightened optional flag that would leave a node where the new rules do not
/// allow it is refused with counts. Every check that reads the database runs inside the write's transaction. A Writing
/// story's id reads its default levels; writing them waits for #616.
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
        var (project, structure, denied) = await HolderAsync(db, projectId, principal, write: false, cancellationToken);

        if (denied is null)
        {
            return Results.Ok(Response(project!.Id, structure!.Levels, structure.IsDefault, isEditable: true));
        }

        return await StoryAsync(db, projectId, principal, cancellationToken) is { } story
            ? Results.Ok(Response(story.Id, ProjectLevels.WritingDefaults(story.Id), isDefault: true, isEditable: false))
            : denied;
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

        var (project, structure, denied) = await HolderAsync(db, projectId, principal, write: true, cancellationToken);

        if (denied is not null)
        {
            return await StoryWriteAsync(db, projectId, principal, denied, cancellationToken);
        }

        var (next, refused) = ProjectLevelValidation.Against(request.Levels!, structure!.Levels, project!.Format);

        if (refused is not null)
        {
            return refused;
        }

        if (Stale(structure.Levels, request.ExpectedVersion) is { } stale)
        {
            return stale;
        }

        if (await ProjectLevels.StrandedAsync(db, project.Id, ProjectLevels.RulesOf(next!), cancellationToken) is { Count: > 0 } stranded)
        {
            return ProjectLevels.StructureConflict(stranded);
        }

        // Upsert by id, never delete and reinsert: an id never changes and the unique (ProjectId, Key) index cannot collide.
        var saved = await db.Set<ProjectLevel>().Where(level => level.ProjectId == project.Id).ToDictionaryAsync(level => level.Id, cancellationToken);
        var now = DateTime.UtcNow;

        for (var order = 0; order < next!.Count; order++)
        {
            var level = next[order];

            if (!saved.Remove(level.Id, out var row))
            {
                db.Set<ProjectLevel>().Add(new ProjectLevel
                {
                    Id = level.Id,
                    ProjectId = project.Id,
                    Key = level.Key,
                    Label = level.Label,
                    SortOrder = order,
                    IsOptional = level.IsOptional,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
            }
            else if (row.Label != level.Label || row.SortOrder != order || row.IsOptional != level.IsOptional)
            {
                (row.Label, row.SortOrder, row.IsOptional, row.UpdatedAt) = (level.Label, order, level.IsOptional, now);
            }
        }

        db.RemoveRange(saved.Values);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Ok(Response(project.Id, next, isDefault: false, isEditable: true));
    }

    /// <summary>Restore the defaults: clears the saved rows when every node fits the format's default list.</summary>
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

        var (project, structure, denied) = await HolderAsync(db, projectId, principal, write: true, cancellationToken);

        if (denied is not null)
        {
            return await StoryWriteAsync(db, projectId, principal, denied, cancellationToken);
        }

        if (Stale(structure!.Levels, expectedVersion) is { } stale)
        {
            return stale;
        }

        var defaults = ProjectLevels.Defaults(project!.Id, project.Format);

        if (await ProjectLevels.StrandedAsync(db, project.Id, ProjectLevels.RulesOf(defaults), cancellationToken) is { Count: > 0 } stranded)
        {
            return ProjectLevels.StructureConflict(stranded);
        }

        await db.Set<ProjectLevel>().Where(level => level.ProjectId == project.Id).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Ok(Response(project.Id, defaults, isDefault: true, isEditable: true));
    }

    /// <summary>The project and its resolved levels; 404 when it has no node structure, as the structure routes answer.</summary>
    private static async Task<(CreativeProject? Project, ProjectLevels.ResolvedStructure? Structure, IResult? Denied)> HolderAsync(
        LorEvolveDbContext db,
        Guid projectId,
        ClaimsPrincipal principal,
        bool write,
        CancellationToken cancellationToken)
    {
        var (project, denied) = write
            ? await WritableAsync(db, projectId, principal, cancellationToken)
            : await ReadableAsync(db, projectId, principal, cancellationToken);

        if (denied is not null)
        {
            return (null, null, denied);
        }

        return await ProjectLevels.ResolveAsync(db, project!, cancellationToken) is { } structure
            ? (project, structure, null)
            : (null, null, Results.NotFound());
    }

    /// <summary>A live Writing story the caller can read, when the id is not a project's.</summary>
    private static Task<Story?> StoryAsync(LorEvolveDbContext db, Guid id, ClaimsPrincipal principal, CancellationToken cancellationToken) =>
        StoryProjects.Readable(db, principal.RequireUserId()).FirstOrDefaultAsync(story => story.Id == id, cancellationToken);

    /// <summary>A write on a story id: the story write's access, then 409 until #616 stores Writing levels.</summary>
    private static async Task<IResult> StoryWriteAsync(
        LorEvolveDbContext db,
        Guid id,
        ClaimsPrincipal principal,
        IResult projectDenied,
        CancellationToken cancellationToken)
    {
        if (await StoryAsync(db, id, principal, cancellationToken) is not { } story)
        {
            return projectDenied;
        }

        return await UniverseAccess.DenyAsync(db, story.UniverseId, principal, UniverseCapability.EditContent, cancellationToken)
            ?? Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Writing levels cannot be changed yet.",
                detail: "Writing levels cannot be changed yet.",
                extensions: new Dictionary<string, object?> { ["code"] = ProjectLevels.LevelsNotEditableCode });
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

    private static ProjectLevelsResponse Response(Guid id, IReadOnlyList<ProjectLevels.ResolvedLevel> levels, bool isDefault, bool isEditable) =>
        new(id, ProjectLevels.Summaries(levels), ProjectLevels.VersionOf(levels), isDefault, isEditable);
}
