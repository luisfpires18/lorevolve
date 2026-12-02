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
public static partial class ProjectLevels
{
    /// <summary>The 409 for a change that would leave authored nodes without a place (#294, #615).</summary>
    public const string StructureConflictCode = "project_structure_conflict";

    /// <summary>The 409 for a level save written over a version that is no longer current (#615).</summary>
    public const string LevelsChangedCode = "project_levels_changed";

    /// <summary>A Writing story's levels (ADR 0070): arcs and chapters are optional, a scene holds beats.</summary>
    private static readonly ProjectStructures.Level[] WritingLevels =
        [new("arc", IsOptional: true), new("chapter", IsOptional: true), new("scene"), new("beat")];

    /// <summary>The Writing built-in level keys (#617): a story node of any other key is a custom level's.</summary>
    public static readonly IReadOnlyCollection<string> WritingKeys = [.. WritingLevels.Select(level => level.Key)];

    /// <summary>One resolved level: saved, or a default with a derived id.</summary>
    public sealed record ResolvedLevel(Guid Id, string Key, string? Label, bool IsOptional);

    /// <summary>A project's resolved levels and the rules derived from them.</summary>
    public sealed record ResolvedStructure(IReadOnlyList<ResolvedLevel> Levels, ProjectStructures.Rules Rules, bool IsDefault);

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

    /// <summary>A project's default levels (its format's, or its kind's with no format) with derived ids; empty when
    /// it has no structure.</summary>
    public static IReadOnlyList<ResolvedLevel> Defaults(Guid projectId, ProjectKind kind, string? format) =>
        ProjectStructures.DefaultLevels(kind, format) is { } levels
            ? [.. levels.Select(level => new ResolvedLevel(DefaultId(projectId, level.Key), level.Key, null, level.IsOptional))]
            : [];

    /// <summary>The default rules of a kind and format (#600): the format's when the kind allows it, the kind's with no
    /// format (a Film or Series), else null.</summary>
    public static ProjectStructures.Rules? RulesFor(ProjectKind kind, string? format) =>
        format is null ? ProjectStructures.ForKind(kind)
        : ProjectFormats.Allows(kind, format) ? ProjectStructures.For(format)
        : null;

    /// <summary>A project's default rules when its kind and format allow a node structure, else null. Saved levels
    /// exist only for such a project (#615), so this is also the "has a node structure" check.</summary>
    public static ProjectStructures.Rules? FormatRulesOf(CreativeProject project) => RulesFor(project.Kind, project.Format);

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

        IReadOnlyList<ResolvedLevel> levels = saved.Count > 0 ? saved : Defaults(project.Id, project.Kind, project.Format);
        return new ResolvedStructure(levels, RulesOf(levels), saved.Count == 0);
    }

    /// <summary>The rules an ordered level list gives (<see cref="ProjectStructures.Derive"/>).</summary>
    public static ProjectStructures.Rules RulesOf(IReadOnlyList<ResolvedLevel> levels) =>
        ProjectStructures.Derive([.. levels.Select(level => new ProjectStructures.Level(level.Key, level.IsOptional))]);

    /// <summary>The levels as the tree read returns them, top first.</summary>
    public static IReadOnlyList<ProjectLevelSummary> Summaries(IReadOnlyList<ResolvedLevel> levels) =>
        [.. levels.Select((level, order) => new ProjectLevelSummary(level.Id, level.Key, level.Label, level.IsOptional, order))];

    /// <summary>A Writing story's default levels with ids derived from the story id; a saved built-in keeps its id.</summary>
    public static IReadOnlyList<ResolvedLevel> WritingDefaults(Guid storyId) =>
        [.. WritingLevels.Select(level => new ResolvedLevel(DefaultId(storyId, level.Key), level.Key, null, level.IsOptional))];

    /// <summary>A level list's version: lowercase hex of the first 8 bytes of SHA-256 over <c>id|key|label|optional</c> lines.</summary>
    public static string VersionOf(IReadOnlyList<ResolvedLevel> levels) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(
            '\n', levels.Select(level => $"{level.Id}|{level.Key}|{level.Label}|{level.IsOptional}"))))[..8]);

    /// <summary>
    /// Per level key, how many of the project's nodes the rules would not allow where they sit (null rules: every node).
    /// Nodes have no Trash marker, so every row counts. Empty when everything fits.
    /// </summary>
    public static Task<IReadOnlyDictionary<string, int>> StrandedAsync(
        LorEvolveDbContext db,
        Guid projectId,
        ProjectStructures.Rules? rules,
        CancellationToken cancellationToken) =>
        StrandedAsync(db, node => node.ProjectId == projectId, null, rules, cancellationToken);

    /// <summary>The 409 for a change that would strand nodes, with the counts per level key.</summary>
    public static IResult StructureConflict(IReadOnlyDictionary<string, int> stranded) =>
        Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: "The structure cannot hold this project.",
            detail: "This change would leave content without a place. Move or delete it first.",
            extensions: new Dictionary<string, object?>
            {
                ["code"] = StructureConflictCode,
                ["affectedNodes"] = stranded.Values.Sum(),
                ["levels"] = stranded.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => new { key = pair.Key, nodes = pair.Value }).ToList(),
            });

    /// <summary>
    /// The check before a project's kind or format changes. With no saved levels, a Comic format change must not hide
    /// authored nodes (#294), and neither may a change between Film and Series kinds or formats (#600). With saved
    /// levels (#615), every node must fit the new kind and format's defaults; then the saved rows are marked removed,
    /// and the caller's save commits the change and the reset together. Null when the change may go ahead.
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

        var saved = await db.Set<ProjectLevel>().Where(level => level.ProjectId == project.Id).ToListAsync(cancellationToken);

        if (saved.Count > 0)
        {
            if (await StrandedAsync(db, project.Id, RulesFor(kind, format), cancellationToken) is { Count: > 0 } stranded)
            {
                return StructureConflict(stranded);
            }

            db.RemoveRange(saved);
            return null;
        }

        // A Film or Series on default levels (#600): a change between them must not strand nodes either.
        if (IsCinema(project.Kind) && IsCinema(kind)
            && await StrandedAsync(db, project.Id, RulesFor(kind, format), cancellationToken) is { Count: > 0 } cinemaStranded)
        {
            return StructureConflict(cinemaStranded);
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

    private static bool IsCinema(ProjectKind kind) => kind is ProjectKind.Film or ProjectKind.Series;
}
