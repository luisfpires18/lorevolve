using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using static LorEvolve.Api.Features.ProjectEntities.ProjectLevels;

namespace LorEvolve.Api.Tests;

/// <summary><see cref="CinemaLegacyLevels.Fit"/> (#670): every Cinema format, no format and custom lists.</summary>
public sealed class CinemaLegacyLevelsTests
{
    private static readonly Guid Project = Guid.NewGuid();

    [Theory]
    [InlineData(ProjectKind.Film, "feature-film", "act?,sequence?,scene,beat", true)]
    [InlineData(ProjectKind.Film, "short-film", "sequence?,scene,beat", true)]
    [InlineData(ProjectKind.Film, "special", "sequence?,scene,beat", true)]
    [InlineData(ProjectKind.Film, "trailer", "sequence?,scene?,segment,shot", true)]
    [InlineData(ProjectKind.Film, null, null, false)]
    [InlineData(ProjectKind.Series, "tv-show", "season,episode,act?,scene,beat", false)]
    [InlineData(ProjectKind.Series, "limited-series", "season?,episode,act?,scene,beat", true)]
    [InlineData(ProjectKind.Series, null, "season,episode,act?,scene,beat", false)]
    public void Every_format_holds_the_legacy_rows(ProjectKind kind, string? format, string? after, bool changed)
    {
        var before = Defaults(Project, kind, format);
        var (outer, inner) = CinemaLegacyLevels.Keys(kind);

        var fitted = CinemaLegacyLevels.Fit(Project, before, outer, inner);

        Assert.Equal(changed, fitted.Changed);
        if (after is not null)
        {
            Assert.Equal(after, Text(fitted.Levels));
        }

        AssertHoldsAndWidens(before, fitted, outer, inner);
    }

    [Theory]
    [InlineData("book,sequence,act,scene,beat", "book?,sequence,act?,scene,beat")]
    [InlineData("act,scene", "act?,sequence?,scene")] // missing outer: directly above inner
    [InlineData("sequence,beat", "sequence,scene?,beat")] // missing inner: directly below outer
    [InlineData("reel,take", "sequence?,scene?,reel,take")] // both missing: at the top
    [InlineData("a,b,c,d,e,f,g,h,i,j,sequence,scene", "a?,b?,c?,d?,e?,f?,g?,h?,i?,j?,sequence,scene")] // 12 levels
    public void A_custom_list_keeps_its_rows_and_loses_no_placement(string list, string after)
    {
        var before = Levels(list);

        var fitted = CinemaLegacyLevels.Fit(Project, before, "sequence", "scene");

        Assert.Equal(after, Text(fitted.Levels));
        AssertHoldsAndWidens(before, fitted, "sequence", "scene");
        Assert.All(
            fitted.Levels.Where(level => before.All(old => old.Key != level.Key)),
            level => Assert.Equal(DefaultId(Project, level.Key), level.Id));
    }

    [Theory]
    [InlineData("scene,sequence")]
    [InlineData("a,b,c,d,e,f,g,h,i,j,k,scene")]
    public void A_list_that_cannot_be_widened_is_refused(string list) =>
        Assert.Throws<InvalidOperationException>(() => CinemaLegacyLevels.Fit(Project, Levels(list), "sequence", "scene"));

    private static List<ResolvedLevel> Levels(string list) =>
        [.. list.Split(',').Select(key => new ResolvedLevel(Guid.NewGuid(), key, "Mine " + key, false))];

    private static string Text(IReadOnlyList<ResolvedLevel> levels) =>
        string.Join(',', levels.Select(level => level.IsOptional ? level.Key + "?" : level.Key));

    private static void AssertHoldsAndWidens(
        IReadOnlyList<ResolvedLevel> before, CinemaLegacyLevels.Fitted fitted, string outer, string inner)
    {
        var rules = RulesOf(fitted.Levels);
        Assert.True(ProjectStructures.AllowsRoot(rules, outer));
        Assert.True(ProjectStructures.AllowsChild(rules, outer, inner));

        var old = RulesOf(before);
        Assert.All(old.Roots, key => Assert.True(ProjectStructures.AllowsRoot(rules, key), key));
        Assert.All(old.Children, pair => Assert.All(
            pair.Value, key => Assert.True(ProjectStructures.AllowsChild(rules, pair.Key, key), $"{pair.Key} > {key}")));

        // Saved rows keep id, key, label and order.
        Assert.Equal(
            before.Select(level => (level.Id, level.Key, level.Label)),
            fitted.Levels.Where(level => before.Any(item => item.Key == level.Key)).Select(level => (level.Id, level.Key, level.Label)));
    }
}
