using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Stories;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;
using static LorEvolve.Api.Tests.ProjectLevelTests;
using static LorEvolve.Api.Tests.StoryStructureTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Custom nodes follow their beat (#616): a scene save with beat ids reorders beats and keeps each node on its own, a
/// save that would remove a beat holding nodes is refused whole, and the Trash and its permanent delete carry the nodes
/// with the scene or the story.
/// </summary>
public sealed class StoryNodeBeatTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task A_save_with_beat_ids_reorders_beats_and_each_node_stays_on_its_beat()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stbtorder");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Order");
        await SaveCustom(client, story, "speech");
        var (scene, beats) = await SceneWithBeats(client, u, story, "Hall", "One", "Two", "Three");
        var onOne = await Node(client, story, "speech", beats[0]);
        var onThree = await Node(client, story, "speech", beats[2]);

        // Three first, One last, Two out (it holds nothing), and a new beat added.
        var saved = await SaveBeats(client, u, story, scene, (beats[2], "Three"), (null, "Four"), (beats[0], "One again"));
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
        var after = (await saved.Content.ReadFromJsonAsync<SceneResponse>())!.Beats!.OrderBy(beat => beat.SortOrder).ToList();

        Assert.Equal(["Three", "Four", "One again"], after.Select(beat => beat.Title));
        Assert.Equal((beats[2], beats[0]), (after[0].Id, after[2].Id));
        var tree = await Tree(client, story);
        Assert.Equal(beats[0], tree.Nodes.Single(node => node.Id == onOne.Id).BeatId);
        Assert.Equal(beats[2], tree.Nodes.Single(node => node.Id == onThree.Id).BeatId);

        // An id the scene does not hold, or one listed twice, is refused.
        await AssertRefused(await SaveBeats(client, u, story, scene, (Guid.NewGuid(), "Lost")), "beats[0].id");
        await AssertRefused(await SaveBeats(client, u, story, scene, (beats[0], "A"), (beats[0], "B")), "beats[1].id");
    }

    [Fact]
    public async Task Removing_a_beat_that_holds_nodes_is_refused_and_nothing_changes()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stbtguard");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Guard");
        await SaveCustom(client, story, "speech", "line");
        var (scene, beats) = await SceneWithBeats(client, u, story, "Hall", "One", "Two");
        var speech = await Node(client, story, "speech", beats[1]);
        await Node(client, story, "line", parentId: speech.Id);
        var before = await client.GetStringAsync($"{Story(u, story)}/scenes/{scene}");

        // By id, and by place (a shorter list drops the last beat).
        var byId = await Conflict(await SaveBeats(client, u, story, scene, (beats[0], "One")), ProjectLevels.StructureConflictCode);
        Assert.Equal(2, byId.GetProperty("affectedNodes").GetInt32());
        await Conflict(await SaveBeats(client, u, story, scene, (null, "One")), ProjectLevels.StructureConflictCode);
        Assert.Equal(before, await client.GetStringAsync($"{Story(u, story)}/scenes/{scene}"));

        // A positional save that keeps every beat renames them in place, as before.
        await SetBeats(client, u, story, scene, "Uno", "Dos");
        Assert.Equal(beats[1], (await Tree(client, story)).Nodes.Single(node => node.Id == speech.Id).BeatId);
    }

    [Fact]
    public async Task Trash_restore_brings_back_the_nodes_of_a_scene_and_of_a_story_with_the_levels()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stbtrestore");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Back");
        var levels = await SaveCustom(client, story, "speech", "line");
        var (scene, beats) = await SceneWithBeats(client, u, story, "Hall", "One");
        var speech = await Node(client, story, "speech", beats[0]);
        await Node(client, story, "line", parentId: speech.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Story(u, story)}/scenes/{scene}")).StatusCode);
        Assert.Empty((await Tree(client, story)).Nodes);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/universes/{u}/trash/scenes/{scene}/restore", null)).StatusCode);
        Assert.Equal(2, (await Tree(client, story)).Nodes.Count);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(Story(u, story))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/universes/{u}/trash/stories/{story}/restore", null)).StatusCode);
        Assert.Equal(2, (await Tree(client, story)).Nodes.Count);
        AssertSame(levels, await Levels(client, story));
    }

    [Fact]
    public async Task Permanent_delete_of_a_scene_or_a_story_erases_its_nested_nodes()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stbterase");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Erase");
        await SaveCustom(client, story, "speech", "line");
        var (scene, beats) = await SceneWithBeats(client, u, story, "Hall", "One");
        var (_, kept) = await SceneWithBeats(client, u, story, "Road", "Two");
        var speech = await Node(client, story, "speech", beats[0]);
        await Node(client, story, "line", parentId: speech.Id);
        var other = await Node(client, story, "speech", kept[0]);
        await Node(client, story, "line", parentId: other.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Story(u, story)}/scenes/{scene}")).StatusCode);
        Assert.True((await client.DeleteAsync($"/api/universes/{u}/trash/scenes/{scene}")).IsSuccessStatusCode);
        await WithDb(_factory, async db => Assert.Equal(2, await db.ProjectNodes.CountAsync(node => node.StoryId == story)));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(Story(u, story))).StatusCode);
        Assert.True((await client.DeleteAsync($"/api/universes/{u}/trash/stories/{story}")).IsSuccessStatusCode);
        await WithDb(_factory, async db =>
        {
            Assert.False(await db.ProjectNodes.AnyAsync(node => node.StoryId == story));
            Assert.False(await db.Set<ProjectLevel>().AnyAsync(level => level.StoryId == story));
        });
    }
}
