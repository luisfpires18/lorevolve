using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;
using static LorEvolve.Api.Tests.ProjectLevelTests;

namespace LorEvolve.Api.Tests;

/// <summary>
/// The level scenarios of #603 that <see cref="ProjectLevelEndpointTests"/> and <see cref="ProjectLevelGuardTests"/>
/// prove on a Film, here on a Series and a Comic (#689). Written against the levels each format reads from the API.
/// The full matrix is docs/testing/configurable-structure-matrix.md.
/// </summary>
public sealed class ProjectLevelKindMatrixTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Theory]
    [InlineData(ProjectKind.Series, "tv-show")]
    [InlineData(ProjectKind.Comic, "manga")]
    public async Task A_rename_keeps_ids_and_nodes(ProjectKind kind, string format)
    {
        var (client, project) = await Arrange("mxrename", kind, format);
        var levels = await Levels(client, project.Id);
        var top = await Add(client, project.Id, levels.Levels[0].Key);

        var renamed = await Saved(await PutLevels(client, project.Id, levels.Version,
            [.. levels.Levels.Select((level, at) => at == 0 ? Keep(level) with { Label = "Part" } : Keep(level))]));

        Assert.Equal(levels.Levels.Select(level => (level.Id, level.Key)), renamed.Levels.Select(level => (level.Id, level.Key)));
        Assert.Equal("Part", renamed.Levels[0].Label);
        var tree = await Tree(client, project.Id);
        Assert.Equal("Part", tree.Levels[0].Label);
        Assert.Equal((top.Id, levels.Levels[0].Key), (tree.Nodes.Single().Id, tree.Nodes.Single().Level));
        AssertSame(renamed, await Levels(client, project.Id));
    }

    [Theory]
    [InlineData(ProjectKind.Series, "tv-show")]
    [InlineData(ProjectKind.Comic, "manga")]
    [InlineData(ProjectKind.Film, null)]
    public async Task Removing_an_empty_top_level_makes_the_next_level_the_root(ProjectKind kind, string? format)
    {
        var (client, project) = await Arrange("mxremove", kind, format);
        var levels = await Levels(client, project.Id);

        var saved = await Saved(await PutLevels(client, project.Id, levels.Version, [.. levels.Levels.Skip(1).Select(Keep)]));

        Assert.Equal(levels.Levels.Skip(1).Select(level => level.Key), saved.Levels.Select(level => level.Key));
        Assert.Equal([levels.Levels[1].Key], (await Tree(client, project.Id)).Roots);
        await Add(client, project.Id, levels.Levels[1].Key);
        await AssertRefused(await Post(client, project.Id, new ProjectNodeRequest(levels.Levels[0].Key)), "level");
    }

    [Theory]
    [InlineData(ProjectKind.Series, "tv-show")]
    [InlineData(ProjectKind.Comic, "manga")]
    public async Task Reordering_empty_levels_moves_the_root(ProjectKind kind, string format)
    {
        var (client, project) = await Arrange("mxorder", kind, format);
        var levels = await Levels(client, project.Id);
        var (first, second) = (levels.Levels[0], levels.Levels[1]);

        var saved = await Saved(await PutLevels(client, project.Id, levels.Version,
            [Keep(second), Keep(first), .. levels.Levels.Skip(2).Select(Keep)]));

        Assert.Equal([second.Key, first.Key], saved.Levels.Take(2).Select(level => level.Key));
        Assert.Equal([second.Key], (await Tree(client, project.Id)).Roots);
        await AssertRefused(await Post(client, project.Id, new ProjectNodeRequest(first.Key)), "level");
        var root = await Add(client, project.Id, second.Key);
        await Add(client, project.Id, first.Key, root.Id);
    }

    [Theory]
    [InlineData(ProjectKind.Series, "tv-show")]
    [InlineData(ProjectKind.Comic, "manga")]
    [InlineData(ProjectKind.Film, "feature-film")]
    public async Task A_populated_level_cannot_be_removed_or_moved_and_the_answer_carries_counts(ProjectKind kind, string format)
    {
        var (client, project) = await Arrange("mxstrand", kind, format);
        var levels = await Levels(client, project.Id);
        // The two top required levels: a Film's optional Sequence between them would let an Act stay a root after a swap.
        var required = levels.Levels.Where(level => !level.IsOptional).ToList();
        var (first, second) = (required[0], required[1]);
        ProjectLevelInput[] Without(ProjectLevelSummary gone) => [.. levels.Levels.Where(level => level.Id != gone.Id).Select(Keep)];
        ProjectLevelInput[] swapped = [.. levels.Levels.Select(level => Keep(level.Id == first.Id ? second : level.Id == second.Id ? first : level))];
        var top = await Add(client, project.Id, first.Key);
        await Add(client, project.Id, second.Key, top.Id);
        await Add(client, project.Id, second.Key, top.Id);
        async Task<(Guid, string, Guid?, int, int)[]> Nodes() =>
            [.. (await Tree(client, project.Id)).Nodes.Select(node => (node.Id, node.Level, node.ParentId, node.SortOrder, node.Version))];
        var before = await Nodes();

        async Task Refused(int affected, string[] keys, params ProjectLevelInput[] input)
        {
            var conflict = await Conflict(await PutLevels(client, project.Id, levels.Version, input), ProjectLevels.StructureConflictCode);
            Assert.Equal(affected, conflict.GetProperty("affectedNodes").GetInt32());
            Assert.Equal(keys.Order(), conflict.GetProperty("levels").EnumerateArray().Select(level => level.GetProperty("key").GetString()!));
        }

        // Without the top level its node and the two below it lose their place; without the second, only those two.
        await Refused(3, [first.Key, second.Key], Without(first));
        await Refused(2, [second.Key], Without(second));
        await Refused(3, [first.Key, second.Key], swapped);

        AssertSame(levels, await Levels(client, project.Id));
        Assert.Equal(3, before.Length);
        Assert.Equal(before, await Nodes());
    }

    [Theory]
    [InlineData(ProjectKind.Series, "tv-show")]
    [InlineData(ProjectKind.Comic, "manga")]
    public async Task A_level_or_parent_of_another_project_is_refused(ProjectKind kind, string format)
    {
        var (client, project) = await Arrange("mxiso", kind, format);
        var other = await NewProject(client, project.Universe!.Id, kind, format, "Other Project");
        var levels = await Levels(client, project.Id);
        var otherLevels = await Levels(client, other.Id);
        var saved = await Saved(await PutLevels(client, other.Id, otherLevels.Version,
            [.. otherLevels.Levels.Select(Keep), new ProjectLevelInput(null, "moment", "Moment", false)]));

        await AssertRefused(
            await PutLevels(client, project.Id, levels.Version, [.. levels.Levels.Select(Keep), Keep(saved.Levels[^1])]),
            $"levels[{levels.Levels.Count}].id");
        await AssertRefused(
            await PutLevels(client, project.Id, levels.Version, [Keep(otherLevels.Levels[0]), .. levels.Levels.Skip(1).Select(Keep)]),
            "levels[0].id");

        var otherTop = await Add(client, other.Id, levels.Levels[0].Key);
        await AssertRefused(await Post(client, project.Id, new ProjectNodeRequest(levels.Levels[1].Key, otherTop.Id)), "parentId");

        AssertSame(levels, await Levels(client, project.Id));
        Assert.Empty((await Tree(client, project.Id)).Nodes);
    }

    [Theory]
    [InlineData(ProjectKind.Series, "tv-show")]
    [InlineData(ProjectKind.Comic, "manga")]
    public async Task A_stale_version_is_refused_with_the_current_one(ProjectKind kind, string format)
    {
        var (client, project) = await Arrange("mxversion", kind, format);
        var levels = await Levels(client, project.Id);
        var renamed = await Saved(await PutLevels(client, project.Id, levels.Version,
            [.. levels.Levels.Select(level => Keep(level) with { Label = $"{level.Key} label" })]));

        var stale = await PutLevels(client, project.Id, levels.Version, [.. levels.Levels.Select(Keep)]);

        var problem = await Conflict(stale, ProjectLevels.LevelsChangedCode);
        Assert.Equal(renamed.Version, problem.GetProperty("currentVersion").GetString());
        AssertSame(renamed, await Levels(client, project.Id));
    }

    private async Task<(HttpClient Client, ProjectDetail Project)> Arrange(string name, ProjectKind kind, string? format)
    {
        var (client, universe) = await SignedInWithUniverse(_factory, $"{name}{kind}".ToLowerInvariant());
        return (client, await NewProject(client, universe.Id, kind, format));
    }
}
