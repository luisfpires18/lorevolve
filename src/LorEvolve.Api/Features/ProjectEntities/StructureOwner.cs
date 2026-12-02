using System.Linq.Expressions;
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
/// Who owns a structure behind <c>/api/projects/{id}/structure</c> and <c>/levels</c> (#616): a project with a node
/// structure, or a live Writing story whose id is not a project's. A story's nodes sit below its beats; a story is read
/// with <see cref="StoryProjects.Readable"/> and written with that plus the universe's EditContent.
/// </summary>
public sealed record StructureOwner(Guid Id, CreativeProject? Project, Story? Story, ProjectLevels.ResolvedStructure Structure)
{
    /// <summary>The level a story root sits under: its beat.</summary>
    public const string StoryRootParent = "beat";

    /// <summary>What the tree read names as the format of a Writing story.</summary>
    public const string WritingFormat = "writing";

    public bool IsStory => Story is not null;

    /// <summary>The format the tree read names: a project's own, null for a Film or Series without one (#600), or Writing's.</summary>
    public string? Format => IsStory ? WritingFormat : Project!.Format;

    /// <summary>The level a root node's rules are read under: none for a project, the beat for a story.</summary>
    public string? RootParent => IsStory ? StoryRootParent : null;

    /// <summary>Every node this owner holds, a story's nodes under a scene in the Trash included.</summary>
    public Expression<Func<ProjectNode, bool>> AllNodes
    {
        get
        {
            var id = Id;
            return IsStory ? node => node.StoryId == id : node => node.ProjectId == id;
        }
    }

    /// <summary>The nodes the routes see: a story node under a beat of a scene in the Trash is hidden (and 404s).</summary>
    public Expression<Func<ProjectNode, bool>> Nodes
    {
        get
        {
            var id = Id;
            return IsStory
                ? node => node.StoryId == id && node.Beat!.Scene!.DeletedAt == null
                : node => node.ProjectId == id;
        }
    }

    /// <summary>The owner's saved level rows.</summary>
    public IQueryable<ProjectLevel> SavedLevels(LorEvolveDbContext db)
    {
        var id = Id;
        return IsStory
            ? db.Set<ProjectLevel>().Where(level => level.StoryId == id)
            : db.Set<ProjectLevel>().Where(level => level.ProjectId == id);
    }

    /// <summary>The owner's default levels: its format's, or the Writing built-ins.</summary>
    public IReadOnlyList<ProjectLevels.ResolvedLevel> Defaults =>
        IsStory ? ProjectLevels.WritingDefaults(Id) : ProjectLevels.Defaults(Id, Project!.Kind, Project.Format);

    /// <summary>The level keys that need no label.</summary>
    public IReadOnlySet<string> DefaultKeys =>
        Defaults.Select(level => level.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The project, or else the live Writing story, behind a route id, with read or write access, and its resolved
    /// levels. A project without a node structure is 404, as before; a story id the caller cannot read answers what the
    /// project lookup answered, so a story is never told apart from nothing.
    /// </summary>
    public static async Task<(StructureOwner? Owner, IResult? Denied)> ResolveAsync(
        LorEvolveDbContext db,
        Guid id,
        ClaimsPrincipal principal,
        bool write,
        CancellationToken cancellationToken)
    {
        var (project, denied) = write
            ? await WritableAsync(db, id, principal, cancellationToken)
            : await ReadableAsync(db, id, principal, cancellationToken);

        if (denied is null)
        {
            return await ProjectLevels.ResolveAsync(db, project!, cancellationToken) is { } structure
                ? (new StructureOwner(project!.Id, project, null, structure), null)
                : (null, Results.NotFound());
        }

        var story = await StoryProjects.Readable(db, principal.RequireUserId())
            .FirstOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        if (story is null)
        {
            return (null, denied);
        }

        if (write && await UniverseAccess.DenyAsync(db, story.UniverseId, principal, UniverseCapability.EditContent, cancellationToken) is { } refused)
        {
            return (null, refused);
        }

        return (new StructureOwner(story.Id, null, story, await ProjectLevels.ResolveStoryAsync(db, story.Id, cancellationToken)), null);
    }

    /// <summary>True when the beat is in a live scene of this story: where a story root may sit.</summary>
    public Task<bool> HoldsBeatAsync(LorEvolveDbContext db, Guid beatId, CancellationToken cancellationToken)
    {
        var id = Id;
        return db.SceneBeats.AnyAsync(
            beat => beat.Id == beatId && beat.Scene!.StoryId == id && beat.Scene.DeletedAt == null,
            cancellationToken);
    }
}
