using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Stories;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;
using static LorEvolve.Api.Tests.ProjectLevelTests;
using static LorEvolve.Api.Tests.StoryStructureTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// A Writing story's own levels (#616): custom levels after Beat, the built-ins kept in order with their flags, the
/// Arc level that may go only while no arc exists, and saves that would strand a node, including one in the Trash.
/// </summary>
public sealed class StoryLevelEndpointTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task A_story_saves_speech_after_beat_and_relabels_a_built_in_keeping_its_derived_id()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stlvsave");
        var story = await CreateStory(client, universe.Id, "Speech Tale");
        var read = await Levels(client, story);

        Assert.True(read.IsEditable);

        var saved = await Saved(await PutLevels(
            client,
            story,
            read.Version,
            [
                .. read.Levels.Select(level => level.Key == "beat" ? Keep(level) with { Label = "Moment" } : Keep(level)),
                new ProjectLevelInput(null, "speech", "Speech", false),
            ]));

        Assert.Equal(["arc", "chapter", "scene", "beat", "speech"], saved.Levels.Select(level => level.Key));
        Assert.Equal("Moment", saved.Levels.Single(level => level.Key == "beat").Label);
        Assert.Equal(ProjectLevels.DefaultId(story, "beat"), saved.Levels.Single(level => level.Key == "beat").Id);
        Assert.False(saved.IsDefault);
        AssertSame(saved, await Levels(client, story));

        // A stale version is refused and nothing changes.
        await Conflict(await PutLevels(client, story, read.Version, [.. saved.Levels.Select(Keep)]), ProjectLevels.LevelsChangedCode);
    }

    [Fact]
    public async Task The_built_ins_stay_in_order_with_their_flags_and_a_custom_level_goes_after_beat()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stlvrules");
        var story = await CreateStory(client, universe.Id, "Rules Tale");
        var read = await Levels(client, story);
        var (arc, chapter, scene, beat) = (Keep(read.Levels[0]), Keep(read.Levels[1]), Keep(read.Levels[2]), Keep(read.Levels[3]));
        var speech = new ProjectLevelInput(null, "speech", "Speech", false);

        await AssertRefused(await PutLevels(client, story, read.Version, arc, chapter, speech, scene, beat), "levels[2].key");
        await AssertRefused(await PutLevels(client, story, read.Version, arc, chapter, beat, scene), "levels[2].key");
        await AssertRefused(await PutLevels(client, story, read.Version, arc, scene, beat), "levels[1].key");
        await AssertRefused(await PutLevels(client, story, read.Version, arc, chapter, scene), "levels");
        await AssertRefused(await PutLevels(client, story, read.Version, arc, chapter with { IsOptional = false }, scene, beat), "levels[1].isOptional");
        await AssertRefused(await PutLevels(client, story, read.Version, arc, chapter, scene, beat with { IsOptional = true }), "levels[3].isOptional");
        await AssertRefused(await PutLevels(client, story, read.Version, arc, chapter, scene, beat, speech with { Label = null }), "levels[4].label");

        AssertSame(read, await Levels(client, story));
    }

    [Fact]
    public async Task Arc_goes_only_while_the_story_has_no_arc_and_then_a_new_arc_is_refused()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stlvarc");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Arc Tale");
        var chapter = await CreateChapter(client, u, story, "One");
        var read = await Levels(client, story);

        var noArc = await Saved(await PutLevels(client, story, read.Version, [.. read.Levels.Skip(1).Select(Keep)]));
        Assert.Equal(["chapter", "scene", "beat"], noArc.Levels.Select(level => level.Key));
        Assert.Contains(chapter, (await ReadStory(client, u, story)).Chapters.Select(each => each.Id));

        await Conflict(await client.PostAsJsonAsync(Arcs(u, story), new PlotArcRequest("Rise", null, null)), ProjectLevels.StructureConflictCode);
        Assert.Empty(await Plot(client, u, story));

        // Arc back, an arc made, then the level cannot go - not even once the arc is in the Trash.
        var withArc = await Saved(await PutLevels(client, story, noArc.Version, [new ProjectLevelInput(null, "arc", null, true), .. noArc.Levels.Select(Keep)]));
        var arc = await CreateArc(client, u, story, "Rise");
        var conflict = await Conflict(await PutLevels(client, story, withArc.Version, [.. withArc.Levels.Skip(1).Select(Keep)]), ProjectLevels.StructureConflictCode);
        Assert.Equal(1, conflict.GetProperty("affectedNodes").GetInt32());
        Assert.Equal("arc", conflict.GetProperty("levels")[0].GetProperty("key").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(Arc(u, story, arc.Id))).StatusCode);
        await Conflict(await PutLevels(client, story, withArc.Version, [.. withArc.Levels.Skip(1).Select(Keep)]), ProjectLevels.StructureConflictCode);
    }

    [Fact]
    public async Task A_level_holding_nodes_cannot_go_even_when_only_a_scene_in_the_trash_holds_them()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stlvstrand");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Strand Tale");
        var levels = await SaveCustom(client, story, "speech");
        var (scene, beats) = await SceneWithBeats(client, u, story, "Hall", "Arrive");
        await Node(client, story, "speech", beats[0], title: "Hello");

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Story(u, story)}/scenes/{scene}")).StatusCode);

        var removed = await Conflict(await PutLevels(client, story, levels.Version, [.. levels.Levels.Take(4).Select(Keep)]), ProjectLevels.StructureConflictCode);
        Assert.Equal("speech", removed.GetProperty("levels")[0].GetProperty("key").GetString());
        await Conflict(await Restore(client, story, levels.Version), ProjectLevels.StructureConflictCode);
        AssertSame(levels, await Levels(client, story));
    }

    [Fact]
    public async Task A_rename_keeps_level_ids_and_the_nodes_at_a_renamed_custom_level()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stlvrename");
        var story = await CreateStory(client, universe.Id, "Rename Tale");
        var levels = await SaveCustom(client, story, "speech");
        var (_, beats) = await SceneWithBeats(client, universe.Id, story, "Hall", "Arrive");
        var node = await Node(client, story, "speech", beats[0], title: "Hello");

        var renamed = await Saved(await PutLevels(client, story, levels.Version,
            [.. levels.Levels.Select(level => level.Key == "speech" ? Keep(level) with { Label = "Line" } : Keep(level))]));

        Assert.Equal(levels.Levels.Select(level => (level.Id, level.Key)), renamed.Levels.Select(level => (level.Id, level.Key)));
        Assert.Equal("Line", renamed.Levels[4].Label);
        var kept = (await Tree(client, story)).Nodes.Single();
        Assert.Equal((node.Id, "speech", (Guid?)beats[0]), (kept.Id, kept.Level, kept.BeatId));
    }

    [Fact]
    public async Task Two_empty_custom_levels_swap_and_node_create_follows_the_new_order()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stlvswap");
        var story = await CreateStory(client, universe.Id, "Swap Tale");
        await SaveCustom(client, story, "speech", "line");
        var (_, beats) = await SceneWithBeats(client, universe.Id, story, "Hall", "Arrive");

        var swapped = await SaveCustom(client, story, "line", "speech");

        Assert.Equal(["arc", "chapter", "scene", "beat", "line", "speech"], swapped.Levels.Select(level => level.Key));
        await AssertRefused(await PostNode(client, story, "speech", beats[0]), "level");
        var line = await Node(client, story, "line", beats[0]);
        await Node(client, story, "speech", parentId: line.Id);
    }

    [Fact]
    public async Task Moving_a_populated_custom_level_is_refused_with_counts_and_a_refused_arc_removal_changes_nothing()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stlvmove");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Move Tale");
        var levels = await SaveCustom(client, story, "speech", "line");
        var (_, beats) = await SceneWithBeats(client, u, story, "Hall", "Arrive");
        await Node(client, story, "speech", beats[0]);
        await Node(client, story, "speech", beats[0]);
        var kept = levels.Levels.Select(Keep).ToArray();

        var moved = await Conflict(
            await PutLevels(client, story, levels.Version, [.. kept[..4], kept[5], kept[4]]), ProjectLevels.StructureConflictCode);
        Assert.Equal(2, moved.GetProperty("affectedNodes").GetInt32());
        Assert.Equal("speech", moved.GetProperty("levels")[0].GetProperty("key").GetString());

        var arc = await CreateArc(client, u, story, "Rise");
        await Conflict(await PutLevels(client, story, levels.Version, [.. kept[1..]]), ProjectLevels.StructureConflictCode);

        AssertSame(levels, await Levels(client, story));
        Assert.Equal(arc.Id, (await Plot(client, u, story)).Single().Id);
        Assert.Equal(2, (await Tree(client, story)).Nodes.Count);
    }

    [Fact]
    public async Task A_custom_level_stays_in_its_story()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stlviso");
        var u = universe.Id;
        var story = await CreateStory(client, u, "First Tale");
        var other = await CreateStory(client, u, "Second Tale");
        var saved = await SaveCustom(client, story, "speech");
        var (_, beats) = await SceneWithBeats(client, u, other, "Hall", "Arrive");

        var theirs = await Levels(client, other);

        Assert.True(theirs.IsDefault);
        await AssertRefused(await PostNode(client, other, "speech", beats[0]), "level");
        await AssertRefused(await PutLevels(client, other, theirs.Version, [.. theirs.Levels.Select(Keep), Keep(saved.Levels[^1])]), "levels[4].id");
        AssertSame(theirs, await Levels(client, other));
    }
}
