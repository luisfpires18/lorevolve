using System.Net.Http.Json;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;
using static LorEvolve.Api.Tests.ProjectLevelTests;
using static LorEvolve.Api.Tests.StoryStructureTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// A structure node's own Idea / Draft / Canon status (#598): Draft when created, set on one node only, kept by a save
/// that does not name it, refused when undefined, and the same on a custom project level and a Writing story's node.
/// </summary>
public sealed class ProjectNodeStatusTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task A_new_node_is_draft_and_a_status_change_touches_that_node_only()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "nodestatus");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var act = await Add(client, film.Id, "act");
        var scene = await Add(client, film.Id, "scene", act.Id);

        Assert.Equal(CanonStatus.Draft, act.CanonStatus);
        Assert.All((await Tree(client, film.Id)).Nodes, node => Assert.Equal(CanonStatus.Draft, node.CanonStatus));

        var canon = await Put(client, film.Id, act.Id, new ProjectNodeUpdate("Act One", null, null, act.Version, CanonStatus: CanonStatus.Canon));
        Assert.Equal((CanonStatus.Canon, act.Version + 1), (canon.CanonStatus, canon.Version));

        // No propagation: the child keeps its own status.
        var tree = await Tree(client, film.Id);
        Assert.Equal(CanonStatus.Canon, tree.Nodes.Single(node => node.Id == act.Id).CanonStatus);
        Assert.Equal(CanonStatus.Draft, tree.Nodes.Single(node => node.Id == scene.Id).CanonStatus);
        Assert.Equal(CanonStatus.Draft, (await Get(client, film.Id, scene.Id)).CanonStatus);

        // A save that does not name a status keeps it.
        var renamed = await Put(client, film.Id, act.Id, new ProjectNodeUpdate("Act I", null, null, canon.Version));
        Assert.Equal(CanonStatus.Canon, renamed.CanonStatus);

        // Idea (0) is stored as Idea, not read as "unset".
        var idea = await Put(client, film.Id, act.Id, new ProjectNodeUpdate("Act I", null, null, renamed.Version, CanonStatus: CanonStatus.Idea));
        Assert.Equal(CanonStatus.Idea, (await Get(client, film.Id, act.Id)).CanonStatus);

        var refused = await client.PutAsJsonAsync(
            $"/api/projects/{film.Id}/structure/{act.Id}",
            new { title = "Act I", expectedVersion = idea.Version, canonStatus = 7 });
        await AssertRefused(refused, "canonStatus");
        Assert.Contains("That is not a canon status LorEvolve knows.", await refused.Content.ReadAsStringAsync());
        var kept = await Get(client, film.Id, act.Id);
        Assert.Equal((CanonStatus.Idea, idea.Version), (kept.CanonStatus, kept.Version));
    }

    [Fact]
    public async Task A_custom_project_level_node_and_a_story_node_hold_their_own_status()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "nodestatuscustom");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var defaults = await Levels(client, film.Id);
        await Saved(await PutLevels(client, film.Id, defaults.Version,
            [.. defaults.Levels.Select(Keep), new ProjectLevelInput(null, "speech", "Speech", false)]));
        var act = await Add(client, film.Id, "act");
        var scene = await Add(client, film.Id, "scene", act.Id);
        var beat = await Add(client, film.Id, "beat", scene.Id);
        var speech = await Add(client, film.Id, "speech", beat.Id);

        var put = await Put(client, film.Id, speech.Id, new ProjectNodeUpdate(null, null, null, speech.Version, CanonStatus: CanonStatus.Idea));
        Assert.Equal(CanonStatus.Idea, put.CanonStatus);
        Assert.Equal(CanonStatus.Draft, (await Get(client, film.Id, beat.Id)).CanonStatus);

        var story = await CreateStory(client, universe.Id, "Status Tale");
        await SaveCustom(client, story, "speech", "line");
        var (_, beats) = await SceneWithBeats(client, universe.Id, story, "Hall", "Arrive");
        var said = await Node(client, story, "speech", beats[0], title: "Hello");
        var line = await Node(client, story, "line", parentId: said.Id, title: "First");

        await Put(client, story, said.Id, new ProjectNodeUpdate("Hello", null, null, said.Version, CanonStatus: CanonStatus.Idea));
        var storyTree = await Tree(client, story);
        Assert.Equal(CanonStatus.Idea, storyTree.Nodes.Single(node => node.Id == said.Id).CanonStatus);
        Assert.Equal(CanonStatus.Draft, storyTree.Nodes.Single(node => node.Id == line.Id).CanonStatus);
    }

    private static async Task<ProjectNodeDetail> Get(HttpClient client, Guid owner, Guid node) =>
        (await client.GetFromJsonAsync<ProjectNodeDetail>($"/api/projects/{owner}/structure/{node}"))!;

    private static async Task<ProjectNodeDetail> Put(HttpClient client, Guid owner, Guid node, ProjectNodeUpdate update)
    {
        var response = await client.PutAsJsonAsync($"/api/projects/{owner}/structure/{node}", update);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProjectNodeDetail>())!;
    }
}
