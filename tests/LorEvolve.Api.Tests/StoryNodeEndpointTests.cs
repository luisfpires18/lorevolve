using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelTests;
using static LorEvolve.Api.Tests.StoryStructureTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// A Writing story's custom nodes through the shared node routes (#616): placed under a beat, ordered per beat, moved
/// within and across beats with their subtree, and refused anywhere the story's levels do not allow.
/// </summary>
public sealed class StoryNodeEndpointTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task Speech_sits_under_a_beat_and_is_refused_anywhere_else()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stndplace");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Place Tale");
        await SaveCustom(client, story, "speech", "line");
        var (_, beats) = await SceneWithBeats(client, u, story, "Hall", "Arrive", "Leave");

        var speech = await Node(client, story, "speech", beats[0], title: "Hello");
        Assert.Equal((beats[0], (Guid?)null, "speech"), (speech.BeatId, speech.ParentId, speech.Level));
        var line = await Node(client, story, "line", parentId: speech.Id, title: "First");
        Assert.Equal(beats[0], line.BeatId);

        await AssertRefused(await PostNode(client, story, "speech"), "beatId");
        await AssertRefused(await PostNode(client, story, "line", beats[0]), "level");
        await AssertRefused(await PostNode(client, story, "beat", beats[0]), "level");
        await AssertRefused(await PostNode(client, story, "scene", beats[0]), "level");
        await AssertRefused(await PostNode(client, story, "speech", parentId: speech.Id), "level");
        await AssertRefused(await PostNode(client, story, "line", beats[1], speech.Id), "beatId");

        var tree = await Tree(client, story);
        Assert.Equal("writing", tree.Format);
        Assert.Equal(["arc", "chapter", "scene", "beat", "speech", "line"], tree.Levels.Select(level => level.Key));
        Assert.Equal(2, tree.Nodes.Count);
    }

    [Fact]
    public async Task Roots_are_ordered_per_beat_and_one_beat_never_reorders_another()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stndorder");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Order Tale");
        await SaveCustom(client, story, "speech");
        var (_, beats) = await SceneWithBeats(client, u, story, "Hall", "Arrive", "Leave");

        var a = await Node(client, story, "speech", beats[0], title: "A");
        var x = await Node(client, story, "speech", beats[1], title: "X");
        var b = await Node(client, story, "speech", beats[0], place: 0, title: "B");

        Assert.Equal((1, 0, 0), ((await Get(client, story, a.Id)).SortOrder, (await Get(client, story, x.Id)).SortOrder, (await Get(client, story, b.Id)).SortOrder));

        // A reorder among the first beat's roots, with no beat given, stays on that beat.
        Assert.Equal(HttpStatusCode.NoContent, (await Move(client, story, a.Id, 0)).StatusCode);
        Assert.Equal((beats[0], 0), ((await Get(client, story, a.Id)).BeatId, (await Get(client, story, a.Id)).SortOrder));
        Assert.Equal(0, (await Get(client, story, x.Id)).SortOrder);
    }

    [Fact]
    public async Task A_move_to_another_beat_takes_the_whole_subtree_by_beat_or_by_parent()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stndmove");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Move Tale");
        await SaveCustom(client, story, "speech", "line");
        var (_, first) = await SceneWithBeats(client, u, story, "Hall", "Arrive", "Leave");
        var (_, second) = await SceneWithBeats(client, u, story, "Road", "Ride");

        var speech = await Node(client, story, "speech", first[0], title: "Hello");
        var line = await Node(client, story, "line", parentId: speech.Id, title: "First");
        var other = await Node(client, story, "speech", first[1], title: "Bye");

        // By beat, within one scene.
        Assert.Equal(HttpStatusCode.NoContent, (await Move(client, story, speech.Id, 0, beatId: first[1])).StatusCode);
        Assert.Equal((first[1], first[1]), ((await Get(client, story, speech.Id)).BeatId, (await Get(client, story, line.Id)).BeatId));
        Assert.Equal(1, (await Get(client, story, other.Id)).SortOrder);

        // By beat, to another scene of the story.
        Assert.Equal(HttpStatusCode.NoContent, (await Move(client, story, speech.Id, 0, beatId: second[0])).StatusCode);
        Assert.Equal((second[0], second[0]), ((await Get(client, story, speech.Id)).BeatId, (await Get(client, story, line.Id)).BeatId));
        Assert.Equal(0, (await Get(client, story, other.Id)).SortOrder);

        // By parent: the line moves under the speech on the first scene's beat.
        Assert.Equal(HttpStatusCode.NoContent, (await Move(client, story, line.Id, 0, parentId: other.Id)).StatusCode);
        Assert.Equal((first[1], (Guid?)other.Id), ((await Get(client, story, line.Id)).BeatId, (await Get(client, story, line.Id)).ParentId));

        // A beat that disagrees with the parent's, a level the parent cannot hold, and a beat of no live scene.
        await AssertRefused(await Move(client, story, line.Id, 0, parentId: other.Id, beatId: second[0]), "beatId");
        await AssertRefused(await Move(client, story, speech.Id, 0, parentId: other.Id), "parentId");
        await AssertRefused(await Move(client, story, speech.Id, 0, beatId: Guid.NewGuid()), "beatId");
    }

    [Fact]
    public async Task A_project_node_never_takes_a_beat()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stndproject");
        var story = await CreateStory(client, universe.Id, "Beat Tale");
        var (_, beats) = await SceneWithBeats(client, universe.Id, story, "Hall", "Arrive");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var act = await Add(client, film.Id, "act");

        await AssertRefused(await PostNode(client, film.Id, "act", beats[0]), "beatId");
        await AssertRefused(await Move(client, film.Id, act.Id, 0, beatId: beats[0]), "beatId");
    }

    [Fact]
    public async Task A_story_holds_no_more_nodes_than_the_limit()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stndlimit");
        var story = await CreateStory(client, universe.Id, "Limit Tale");
        await SaveCustom(client, story, "speech");
        var (_, beats) = await SceneWithBeats(client, universe.Id, story, "Hall", "Arrive");

        await WithDb(_factory, async db =>
        {
            var now = DateTime.UtcNow;
            db.ProjectNodes.AddRange(Enumerable.Range(0, StructureLimits.MaxNodesPerProject).Select(index => new ProjectNode
            {
                Id = Guid.NewGuid(),
                StoryId = story,
                BeatId = beats[0],
                Level = "speech",
                SortOrder = index,
                CreatedAt = now,
                UpdatedAt = now,
            }));
            await db.SaveChangesAsync();
        });

        await AssertRefused(await PostNode(client, story, "speech", beats[0]), "level");
    }

    private static async Task<ProjectNodeDetail> Get(HttpClient client, Guid owner, Guid node) =>
        (await client.GetFromJsonAsync<ProjectNodeDetail>($"/api/projects/{owner}/structure/{node}"))!;
}
