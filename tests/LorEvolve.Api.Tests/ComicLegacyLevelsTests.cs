using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using static LorEvolve.Api.Features.ProjectEntities.ProjectLevels;

namespace LorEvolve.Api.Tests;

/// <summary><see cref="ComicLegacyLevels.Fit"/> (#666): every Comic format, no format and custom lists.</summary>
public sealed class ComicLegacyLevelsTests
{
    private static readonly Guid Project = Guid.NewGuid();

    [Theory]
    [InlineData(null, "chapter", false)]
    [InlineData("western-comic", "issue", false)]
    [InlineData("manga", "chapter", false)]
    [InlineData("graphic-novel", "chapter", false)]
    [InlineData("webcomic", "episode", false)]
    [InlineData("one-shot", "chapter", true)]
    public void Every_format_holds_the_legacy_rows(string? format, string unit, bool changed)
    {
        var before = Defaults(Project, ProjectKind.Comic, format);

        var fitted = ComicLegacyLevels.Fit(Project, before);

        Assert.Equal(unit, fitted.UnitKey);
        Assert.Equal(changed, fitted.Changed);
        AssertHoldsAndWidens(before, fitted);
    }

    [Theory]
    [InlineData("issue!,arc!,page!,panel!", "chapter")]
    [InlineData("book!,chapter!,page!,beat!,panel!", "chapter")]
    [InlineData("chapter!,act!,page!,panel!", "issue")]
    [InlineData("chapter!,panel!", "chapter")]
    [InlineData("issue!,page!,balloon!", "issue")]
    [InlineData("chapter!,balloon!", "issue")]
    [InlineData("panel!", "chapter")]
    [InlineData("balloon!", "chapter")]
    public void A_custom_list_keeps_its_rows_and_loses_no_placement(string list, string unit)
    {
        List<ResolvedLevel> before = [.. list.Split(',').Select(item =>
            new ResolvedLevel(Guid.NewGuid(), item.TrimEnd('!'), "Mine " + item.TrimEnd('!'), !item.EndsWith('!')))];

        var fitted = ComicLegacyLevels.Fit(Project, before);

        Assert.Equal(unit, fitted.UnitKey);
        AssertHoldsAndWidens(before, fitted);
        Assert.All(
            fitted.Levels.Where(level => before.All(old => old.Key != level.Key)),
            level => Assert.Equal(DefaultId(Project, level.Key), level.Id));
    }

    [Theory]
    [InlineData("panel,page")]
    [InlineData("chapter,issue,episode,act,page,panel")]
    public void A_list_that_cannot_be_widened_is_refused(string list)
    {
        List<ResolvedLevel> levels = [.. list.Split(',').Select(key => new ResolvedLevel(Guid.NewGuid(), key, null, false))];

        Assert.Throws<InvalidOperationException>(() => ComicLegacyLevels.Fit(Project, levels));
    }

    private static void AssertHoldsAndWidens(IReadOnlyList<ResolvedLevel> before, ComicLegacyLevels.Fitted fitted)
    {
        var rules = RulesOf(fitted.Levels);
        Assert.True(ProjectStructures.AllowsRoot(rules, fitted.UnitKey));
        Assert.True(ProjectStructures.AllowsChild(rules, fitted.UnitKey, "page"));
        Assert.True(ProjectStructures.AllowsChild(rules, "page", "panel"));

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
