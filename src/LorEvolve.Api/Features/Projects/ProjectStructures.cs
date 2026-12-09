namespace LorEvolve.Api.Features.Projects;

/// <summary>
/// Which structure levels a format holds and where (#290). The only thing a later format issue edits: #291 adds
/// tv-show and limited-series, #292 trailer, #294 the comic formats. Since #614 each format is an ordered default
/// level list and its rules are derived from it; a project may save its own list (<c>ProjectLevels</c>). The engine
/// (<see cref="ProjectEntities.StructureEndpoints"/>), the backup validation and the outline UI all read this map, and
/// the UI receives it with the tree, so it holds no copy.
///
/// <para>An optional level is optional because its parent lists both it and the level below it (an act holds
/// sequences or scenes). Nothing is ever created for the author; an empty structure is valid.</para>
/// </summary>
public static class ProjectStructures
{
    /// <summary>Roots: the levels allowed with no parent. Children: level to the levels it may hold.</summary>
    public sealed record Rules(string[] Roots, IReadOnlyDictionary<string, string[]> Children);

    /// <summary>One level of an ordered list: its key and whether a parent may skip it (#614).</summary>
    public sealed record Level(string Key, bool IsOptional = false);

    private static Level L(string key) => new(key);

    private static Level Optional(string key) => new(key, IsOptional: true);

    private static readonly Level[] SceneBeat = [L("scene"), L("beat")];

    /// <summary>Each format's default levels, top first (#614). Each list reproduces the map it replaced.</summary>
    private static readonly Dictionary<string, Level[]> DefaultsByFormat = new(StringComparer.Ordinal)
    {
        ["western-comic"] = [L("issue"), L("page"), L("panel")],
        ["manga"] = [L("chapter"), L("page"), L("panel")],
        ["graphic-novel"] = [Optional("chapter"), L("page"), L("panel")],
        ["one-shot"] = [L("page"), L("panel")],
        ["webcomic"] = [L("episode"), L("page"), L("panel")],
        ["feature-film"] = [L("act"), Optional("sequence"), L("scene"), L("beat")],
        ["short-film"] = SceneBeat,
        ["special"] = SceneBeat,
        // Trailer and Teaser share one format (#292): segments of shots.
        ["trailer"] = [L("segment"), L("shot")],
        ["tv-show"] = [L("season"), L("episode"), Optional("act"), L("scene"), L("beat")],
        ["limited-series"] = [L("episode"), Optional("act"), L("scene"), L("beat")],
    };

    /// <summary>
    /// A kind's default levels when the project has no format (#600, #666, ADR 0074): a Film's sequences, a Series' the
    /// tv-show list, a Comic's chapters. All start with the legacy shape. The project keeps its null format.
    /// </summary>
    private static readonly Dictionary<ProjectKind, Level[]> DefaultsByKind = new()
    {
        [ProjectKind.Film] = [L("sequence"), L("scene"), L("beat")],
        [ProjectKind.Series] = DefaultsByFormat["tv-show"],
        [ProjectKind.Comic] = [L("chapter"), L("page"), L("panel")],
    };

    private static readonly Dictionary<string, Rules> ByFormat = DefaultsByFormat.ToDictionary(
        pair => pair.Key, pair => Derive(pair.Value), StringComparer.Ordinal);

    private static readonly Dictionary<ProjectKind, Rules> ByKind = DefaultsByKind.ToDictionary(
        pair => pair.Key, pair => Derive(pair.Value));

    /// <summary>A format's default levels, top first, or null when it has no node structure.</summary>
    public static IReadOnlyList<Level>? DefaultLevels(string? format) =>
        format is not null && DefaultsByFormat.TryGetValue(format, out var levels) ? levels : null;

    /// <summary>A project's default levels: its format's, or with no format its kind's; null when it has no node structure.</summary>
    public static IReadOnlyList<Level>? DefaultLevels(ProjectKind kind, string? format) =>
        format is null ? DefaultsByKind.GetValueOrDefault(kind) : DefaultLevels(format);

    /// <summary>The rules of a kind with no format, or null when such a project has no node structure.</summary>
    public static Rules? ForKind(ProjectKind kind) => ByKind.GetValueOrDefault(kind);

    /// <summary>
    /// The rules an ordered level list gives (#614): the roots are the first level plus the next while the current one
    /// is optional; level i holds level i+1 plus the next while that one is optional; the last level holds nothing.
    /// </summary>
    public static Rules Derive(IReadOnlyList<Level> levels)
    {
        string[] From(int index)
        {
            var keys = new List<string>();
            for (var i = index; i < levels.Count; i++)
            {
                keys.Add(levels[i].Key);
                if (!levels[i].IsOptional)
                {
                    break;
                }
            }

            return [.. keys];
        }

        var children = new Dictionary<string, string[]>(StringComparer.Ordinal);
        for (var i = 0; i < levels.Count; i++)
        {
            children[levels[i].Key] = From(i + 1);
        }

        return new Rules(From(0), children);
    }

    /// <summary>The rules of a format, or null when it has no node structure (no format, or not supported yet).</summary>
    public static Rules? For(string? format) => format is not null && ByFormat.TryGetValue(format, out var rules) ? rules : null;

    public static bool AllowsRoot(Rules rules, string level) => rules.Roots.Contains(level, StringComparer.Ordinal);

    public static bool AllowsChild(Rules rules, string parentLevel, string level) =>
        rules.Children.TryGetValue(parentLevel, out var children) && children.Contains(level, StringComparer.Ordinal);

    /// <summary>True when <paramref name="level"/> may sit under <paramref name="parentLevel"/>, or at the root when null.</summary>
    public static bool Allows(Rules rules, string? parentLevel, string level) =>
        parentLevel is null ? AllowsRoot(rules, level) : AllowsChild(rules, parentLevel, level);

    /// <summary>True when every node (its level, and its parent's level or null at the root) fits the rules; no rules fits only no nodes.</summary>
    public static bool Fits(Rules? rules, IEnumerable<(string Level, string? ParentLevel)> nodes) =>
        nodes.All(node => rules is not null && Allows(rules, node.ParentLevel, node.Level));
}
