using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;
using static LorEvolve.Api.Tests.ProjectLevelTests;

namespace LorEvolve.Api.Tests;

/// <summary>
/// What a level save refuses (#615): malformed lists, a change that would strand a node, a level of another project,
/// and a project without a node structure. Every refusal leaves levels, version and nodes as they were.
/// </summary>
public sealed class ProjectLevelGuardTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task Malformed_lists_are_refused_on_the_field_at_fault()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlbad");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var levels = await Levels(client, film.Id);
        var kept = levels.Levels.Select(Keep).ToArray();
        var v = levels.Version;

        await AssertRefused(await PutLevels(client, film.Id, v), "levels");
        await AssertRefused(await PutLevels(client, film.Id, v, [.. Enumerable.Range(0, 13).Select(i => new ProjectLevelInput(null, $"l{i}", "L", false))]), "levels");
        await AssertRefused(await PutLevels(client, film.Id, v, [.. kept, new ProjectLevelInput(null, "act", "Act", false)]), "levels[4].key");
        await AssertRefused(await PutLevels(client, film.Id, v, [.. kept, kept[0]]), "levels[4].id");
        await AssertRefused(await PutLevels(client, film.Id, v, [.. kept, new ProjectLevelInput(null, "Big Act", "Big", false)]), "levels[4].key");
        await AssertRefused(await PutLevels(client, film.Id, v, [kept[0] with { Key = "opening" }, .. kept[1..]]), "levels[0].key");
        await AssertRefused(await PutLevels(client, film.Id, v, [.. kept, new ProjectLevelInput(null, null, "Nameless", false)]), "levels[4].key");
        await AssertRefused(await PutLevels(client, film.Id, v, [.. kept, new ProjectLevelInput(null, "speech", " ", false)]), "levels[4].label");
        await AssertRefused(await PutLevels(client, film.Id, v, [kept[0] with { Label = new string('a', 41) }, .. kept[1..]]), "levels[0].label");

        AssertSame(levels, await Levels(client, film.Id));
    }

    [Fact]
    public async Task Removing_or_moving_a_populated_level_is_refused_with_counts()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlstrand");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var act = await Add(client, film.Id, "act");
        await Add(client, film.Id, "scene", act.Id);
        await Add(client, film.Id, "scene", act.Id);
        var levels = await Levels(client, film.Id);
        var byKey = levels.Levels.ToDictionary(level => level.Key, Keep);

        var removed = await Conflict(
            await PutLevels(client, film.Id, levels.Version, byKey["act"], byKey["sequence"], byKey["beat"]),
            ProjectLevels.StructureConflictCode);
        Assert.Equal(2, removed.GetProperty("affectedNodes").GetInt32());
        var counts = removed.GetProperty("levels").EnumerateArray().Single();
        Assert.Equal(("scene", 2), (counts.GetProperty("key").GetString(), counts.GetProperty("nodes").GetInt32()));

        // Scene above act: both the root act and the scenes under it lose their place.
        var moved = await Conflict(
            await PutLevels(client, film.Id, levels.Version, byKey["scene"], byKey["act"], byKey["sequence"], byKey["beat"]),
            ProjectLevels.StructureConflictCode);
        Assert.Equal(3, moved.GetProperty("affectedNodes").GetInt32());
        Assert.Equal(["act", "scene"], moved.GetProperty("levels").EnumerateArray().Select(level => level.GetProperty("key").GetString()));

        AssertSame(levels, await Levels(client, film.Id));
        Assert.Equal(3, (await Tree(client, film.Id)).Nodes.Count);
    }

    [Fact]
    public async Task Making_a_skipped_level_required_is_refused_and_a_known_key_needs_its_id()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvltight");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var act = await Add(client, film.Id, "act");
        await Add(client, film.Id, "scene", act.Id);
        var levels = await Levels(client, film.Id);
        var kept = levels.Levels.Select(Keep).ToArray();

        var tightened = await Conflict(
            await PutLevels(client, film.Id, levels.Version, kept[0], kept[1] with { IsOptional = false }, kept[2], kept[3]),
            ProjectLevels.StructureConflictCode);
        Assert.Equal(1, tightened.GetProperty("affectedNodes").GetInt32());

        await AssertRefused(
            await PutLevels(client, film.Id, levels.Version, kept[0], kept[1], new ProjectLevelInput(null, "scene", null, false), kept[3]),
            "levels[2].key");

        AssertSame(levels, await Levels(client, film.Id));
        await PlotTestClient.WithDb(_factory, async db =>
            Assert.False(await db.Set<ProjectLevel>().AnyAsync(level => level.ProjectId == film.Id)));
    }

    [Fact]
    public async Task A_level_or_parent_of_another_project_is_refused_and_another_users_project_is_hidden()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvliso");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var other = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film", "Other Film");
        var levels = await Levels(client, film.Id);
        var otherLevels = await Levels(client, other.Id);
        var saved = await Saved(await PutLevels(client, other.Id, otherLevels.Version,
            [.. otherLevels.Levels.Select(Keep), new ProjectLevelInput(null, "speech", "Speech", false)]));

        // Another project's level id, default or custom, is not one of this project's levels.
        await AssertRefused(await PutLevels(client, film.Id, levels.Version, [.. levels.Levels.Select(Keep), Keep(saved.Levels[^1])]), "levels[4].id");
        await AssertRefused(await PutLevels(client, film.Id, levels.Version, [Keep(otherLevels.Levels[0]), .. levels.Levels.Skip(1).Select(Keep)]), "levels[0].id");

        // A node of the other project is no parent here, even for a level both share.
        var otherAct = await Add(client, other.Id, "act");
        var otherScene = await Add(client, other.Id, "scene", otherAct.Id);
        var otherBeat = await Add(client, other.Id, "beat", otherScene.Id);
        await Add(client, other.Id, "speech", otherBeat.Id);
        await AssertRefused(await Post(client, film.Id, new ProjectNodeRequest("beat", otherScene.Id)), "parentId");

        var stranger = await SignedIn(_factory, "user-lvliso-stranger");
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/projects/{film.Id}/levels")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutLevels(stranger, film.Id, levels.Version, [.. levels.Levels.Select(Keep)])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Restore(stranger, film.Id, levels.Version)).StatusCode);

        AssertSame(levels, await Levels(client, film.Id));
        AssertSame(saved, await Levels(client, other.Id));
    }

    [Fact]
    public async Task A_project_without_a_node_structure_has_no_levels()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlgame");
        var game = await NewProject(client, universe.Id, ProjectKind.Game, null);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{game.Id}/levels")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutLevels(client, game.Id, "0000000000000000", new ProjectLevelInput(null, "level", "Level", false))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Restore(client, game.Id, "0000000000000000")).StatusCode);
    }
}
