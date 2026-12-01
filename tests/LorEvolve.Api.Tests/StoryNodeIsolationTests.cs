using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using LorEvolve.Api.Features.Universes;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelTests;
using static LorEvolve.Api.Tests.StoryStructureTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// A story's custom nodes never cross an owner (#616): another story's or a project's beat or node is no parent, a
/// node id answers only on its own owner's routes, a viewer reads and cannot write, and the Trash hides them.
/// </summary>
public sealed class StoryNodeIsolationTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task Another_owners_beat_or_node_is_never_a_place_and_a_node_answers_only_on_its_own_route()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stisoowner");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Mine");
        var other = await CreateStory(client, u, "Theirs");
        await SaveCustom(client, story, "speech", "line");
        await SaveCustom(client, other, "speech", "line");
        var (_, beats) = await SceneWithBeats(client, u, story, "Hall", "Arrive");
        var (_, otherBeats) = await SceneWithBeats(client, u, other, "Road", "Ride");
        var film = await NewProject(client, u, ProjectKind.Film, "feature-film");
        var act = await Add(client, film.Id, "act");

        var mine = await Node(client, story, "speech", beats[0]);
        var theirs = await Node(client, other, "speech", otherBeats[0]);

        // On create.
        await AssertRefused(await PostNode(client, story, "speech", otherBeats[0]), "beatId");
        await AssertRefused(await PostNode(client, story, "line", parentId: theirs.Id), "parentId");
        await AssertRefused(await PostNode(client, story, "line", parentId: act.Id), "parentId");
        await AssertRefused(await PostNode(client, film.Id, "sequence", parentId: mine.Id), "parentId");

        // On move.
        await AssertRefused(await Move(client, story, mine.Id, 0, beatId: otherBeats[0]), "beatId");
        await AssertRefused(await Move(client, story, mine.Id, 0, parentId: theirs.Id), "parentId");
        await AssertRefused(await Move(client, story, mine.Id, 0, parentId: act.Id), "parentId");

        // A node answers on its own owner's routes only.
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{film.Id}/structure/{mine.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{story}/structure/{act.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{other}/structure/{mine.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/projects/{other}/structure/{mine.Id}")).StatusCode);
    }

    [Fact]
    public async Task A_viewer_reads_and_cannot_write_and_a_stranger_finds_nothing()
    {
        var (owner, universe) = await SignedInWithUniverse(_factory, "stisorole");
        var u = universe.Id;
        var story = await CreateStory(owner, u, "Shared");
        await SaveCustom(owner, story, "speech");
        var (_, beats) = await SceneWithBeats(owner, u, story, "Hall", "Arrive");
        var node = await Node(owner, story, "speech", beats[0]);

        var (viewer, viewerId) = await PublishingTestClient.Account(_factory, "stisorole-viewer");
        await CollaborationTestClient.Join(_factory, u, viewerId, UniverseRole.Viewer);
        var stranger = (await PublishingTestClient.Account(_factory, "stisorole-stranger")).Client;

        Assert.Single((await Tree(viewer, story)).Nodes);
        await CollaborationTestClient.AssertDenied(await PostNode(viewer, story, "speech", beats[0]), "viewer create");
        await CollaborationTestClient.AssertDenied(await Move(viewer, story, node.Id, 0), "viewer move");
        await CollaborationTestClient.AssertDenied(await viewer.DeleteAsync($"/api/projects/{story}/structure/{node.Id}"), "viewer delete");

        await CollaborationTestClient.AssertHidden(await stranger.GetAsync($"/api/projects/{story}/structure"), "stranger tree");
        await CollaborationTestClient.AssertHidden(await PostNode(stranger, story, "speech", beats[0]), "stranger create");
    }

    [Fact]
    public async Task A_scene_in_the_trash_hides_its_nodes_and_a_story_in_the_trash_is_not_found()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stisotrash");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Binned");
        await SaveCustom(client, story, "speech", "line");
        var (scene, beats) = await SceneWithBeats(client, u, story, "Hall", "Arrive");
        var node = await Node(client, story, "speech", beats[0]);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Story(u, story)}/scenes/{scene}")).StatusCode);

        Assert.Empty((await Tree(client, story)).Nodes);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{story}/structure/{node.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/api/projects/{story}/structure/{node.Id}", new ProjectNodeUpdate("x", null, null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Move(client, story, node.Id, 0)).StatusCode);
        await AssertRefused(await PostNode(client, story, "speech", beats[0]), "beatId");
        await AssertRefused(await PostNode(client, story, "line", parentId: node.Id), "parentId");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(Story(u, story))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{story}/structure")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{story}/levels")).StatusCode);
    }
}
