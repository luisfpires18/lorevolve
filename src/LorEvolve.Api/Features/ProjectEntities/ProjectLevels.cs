using System.Security.Cryptography;
using System.Text;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.ProjectEntities;

/// <summary>
/// The structure levels a project resolves to (#614, ADR 0074): its saved <see cref="ProjectLevel"/> rows in order, or,
/// with none saved, its format's default list from <see cref="ProjectStructures"/>. A default level's id is derived
/// from the project id and the key, so it is stable from the first read and is kept when the defaults are saved.
/// The rules that say which level may sit where are derived from the resolved list.
/// </summary>
public static class ProjectLevels
{
    /// <summary>The 409 for a kind or format change while the project has saved levels.</summary>
    public const string LevelsConfiguredCode = "project_levels_configured";

    /// <summary>The 409 for a Comic format change that would hide authored nodes (#294).</summary>
    public const string StructureConflictCode = "project_structure_conflict";

    /// <summary>One resolved level: saved, or a default with a derived id.</summary>
    public sealed record ResolvedLevel(Guid Id, string Key, string? Label, bool IsOptional);

    /// <summary>A project's resolved levels and the rules derived from them.</summary>
    public sealed record ResolvedStructure(IReadOnlyList<ResolvedLevel> Levels, ProjectStructures.Rules Rules);

    /// <summary>
    /// A name-based UUID version 5 (RFC 9562): SHA-1 over the owner id as namespace and the key. .NET has no built-in
    /// v5. The same owner and key always give the same id; another owner or key gives another.
    /// </summary>
    public static Guid DefaultId(Guid ownerId, string key)
    {
        var name = Encoding.UTF8.GetBytes(key);
        var input = new byte[16 + name.Length];
        ownerId.TryWriteBytes(input, bigEndian: true, out _);
        name.CopyTo(input, 16);

#pragma warning disable CA5350 // UUID v5 is defined over SHA-1; an id, not a security use.
        var hash = SHA1.HashData(input);
#pragma warning restore CA5350
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }

    /// <summary>A level key: 1 to <see cref="StructureLimits.LevelMaxLength"/> lowercase letters, digits and hyphens.</summary>
    public static bool IsValidKey(string? key) =>
        key is { Length: > 0 and <= StructureLimits.LevelMaxLength }
        && key.All(character => character is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    /// <summary>A format's default levels for one project, with derived ids; empty when the format has no structure.</summary>
    public static IReadOnlyList<ResolvedLevel> Defaults(Guid projectId, string? format) =>
        ProjectStructures.DefaultLevels(format) is { } levels
            ? [.. levels.Select(level => new ResolvedLevel(DefaultId(projectId, level.Key), level.Key, null, level.IsOptional))]
            : [];

    /// <summary>The rules of a project's format when its kind and format allow a node structure, else null. Saved
    /// levels exist only for such a project (#615), so this is also the "has a node structure" check.</summary>
    public static ProjectStructures.Rules? FormatRulesOf(CreativeProject project) =>
        project.Format is { } format && ProjectFormats.Allows(project.Kind, format) ? ProjectStructures.For(format) : null;

    /// <summary>
    /// A project's levels and rules: null when its kind and format have no node structure (whatever rows exist),
    /// otherwise its saved rows in order, else its format's defaults.
    /// </summary>
    public static async Task<ResolvedStructure?> ResolveAsync(
        LorEvolveDbContext db,
        CreativeProject project,
        CancellationToken cancellationToken)
    {
        if (FormatRulesOf(project) is null)
        {
            return null;
        }

        var saved = await db.Set<ProjectLevel>().AsNoTracking()
            .Where(level => level.ProjectId == project.Id)
            .OrderBy(level => level.SortOrder)
            .Select(level => new ResolvedLevel(level.Id, level.Key, level.Label, level.IsOptional))
            .ToListAsync(cancellationToken);

        IReadOnlyList<ResolvedLevel> levels = saved.Count > 0 ? saved : Defaults(project.Id, project.Format);
        return new ResolvedStructure(levels, RulesOf(levels));
    }

    /// <summary>The rules an ordered level list gives (<see cref="ProjectStructures.Derive"/>).</summary>
    public static ProjectStructures.Rules RulesOf(IReadOnlyList<ResolvedLevel> levels) =>
        ProjectStructures.Derive([.. levels.Select(level => new ProjectStructures.Level(level.Key, level.IsOptional))]);

    /// <summary>The levels as the tree read returns them, top first.</summary>
    public static IReadOnlyList<ProjectLevelSummary> Summaries(IReadOnlyList<ResolvedLevel> levels) =>
        [.. levels.Select((level, order) => new ProjectLevelSummary(level.Id, level.Key, level.Label, level.IsOptional, order))];

    /// <summary>
    /// The check before a project's kind or format changes. Saved levels are the author's configuration and are never
    /// deleted to make a change fit: with any saved, the change is refused. With none, a Comic format change must not
    /// hide authored nodes (#294). Null when the change may go ahead.
    /// </summary>
    public static async Task<IResult?> FormatChangeGuardAsync(
        LorEvolveDbContext db,
        CreativeProject project,
        ProjectKind kind,
        string? format,
        CancellationToken cancellationToken)
    {
        if (project.Kind == kind && project.Format == format)
        {
            return null;
        }

        if (await db.Set<ProjectLevel>().AnyAsync(level => level.ProjectId == project.Id, cancellationToken))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "The project has its own structure levels.",
                detail: "This project has its own structure levels. Restore the default levels before changing its kind or format.",
                extensions: new Dictionary<string, object?> { ["code"] = LevelsConfiguredCode });
        }

        if (project.Kind == ProjectKind.Comic && kind == ProjectKind.Comic
            && !ProjectStructures.Fits(
                ProjectStructures.For(format),
                (await db.ProjectNodes
                    .Where(node => node.ProjectId == project.Id)
                    .Select(node => new { node.Level, ParentLevel = node.Parent == null ? null : node.Parent.Level })
                    .ToListAsync(cancellationToken))
                .Select(node => (node.Level, node.ParentLevel))))
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "The format cannot hold this project.",
                detail: "This project has content that the new format cannot hold. Move or delete it first.",
                extensions: new Dictionary<string, object?> { ["code"] = StructureConflictCode });
        }

        return null;
    }
}
