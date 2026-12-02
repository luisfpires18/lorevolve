using System.Text.Json.Nodes;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Restore;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.RestoreTestClient;
using static LorEvolve.Api.Tests.StoryStructureTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// A Writing story's levels and custom nodes in a universe backup (#616, format 61): they round trip with every id
/// remapped, an older file restores with none, and a node out of its story, beat or levels is refused.
/// </summary>
public sealed class StoryStructureBackupTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task Story_levels_and_nodes_round_trip_with_new_ids_and_an_older_file_restores_without_them()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stbkround");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Round");
        await SaveCustom(client, story, "speech", "line");
        var (_, beats) = await SceneWithBeats(client, u, story, "Hall", "One");
        var speech = await Node(client, story, "speech", beats[0], title: "Hello");
        await Node(client, story, "line", parentId: speech.Id, title: "First");

        var archive = await RawArchive(client, u);
        Assert.Equal(64, BackupOf(archive).FormatVersion);
        var restored = await RestoreArchive(client, archive, "Round restored");

        await WithDb(_factory, async db =>
        {
            var copy = await db.Stories.AsNoTracking().SingleAsync(each => each.UniverseId == restored.Id);
            var copyBeat = await db.SceneBeats.AsNoTracking().SingleAsync(beat => beat.Scene!.StoryId == copy.Id);
            var levels = await db.Set<ProjectLevel>().AsNoTracking()
                .Where(level => level.StoryId == copy.Id).OrderBy(level => level.SortOrder).ToListAsync();
            var nodes = await db.ProjectNodes.AsNoTracking().Where(node => node.StoryId == copy.Id).ToListAsync();

            Assert.Equal(["arc", "chapter", "scene", "beat", "speech", "line"], levels.Select(level => level.Key));
            Assert.Equal(2, nodes.Count);
            Assert.All(nodes, node => Assert.Equal(copyBeat.Id, node.BeatId));
            Assert.Equal("Hello", nodes.Single(node => node.Id == nodes.Single(child => child.Level == "line").ParentId).Title);
            Assert.DoesNotContain(speech.Id, nodes.Select(node => node.Id));
        });

        // Version 60 knew no story structure: it restores with none.
        var older = await RestoreArchive(client, Downgrade(archive, 60), "Round older");
        await WithDb(_factory, async db =>
        {
            var copy = await db.Stories.AsNoTracking().SingleAsync(each => each.UniverseId == older.Id);
            Assert.False(await db.ProjectNodes.AnyAsync(node => node.StoryId == copy.Id));
            Assert.False(await db.Set<ProjectLevel>().AnyAsync(level => level.StoryId == copy.Id));
        });
    }

    [Fact]
    public async Task Story_node_statuses_round_trip_and_an_older_file_restores_them_as_draft()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stbkstatus");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Status");
        await SaveCustom(client, story, "speech", "line");
        var (_, beats) = await SceneWithBeats(client, u, story, "Hall", "One");
        var speech = await Node(client, story, "speech", beats[0], title: "Hello");
        await Node(client, story, "line", parentId: speech.Id, title: "First");
        await Node(client, story, "line", parentId: speech.Id, title: "Second");
        await WithDb(_factory, async db =>
        {
            foreach (var node in await db.ProjectNodes.Where(node => node.StoryId == story).ToListAsync())
            {
                node.CanonStatus = node.Title switch { "Hello" => CanonStatus.Idea, "First" => CanonStatus.Canon, _ => CanonStatus.Draft };
            }

            await db.SaveChangesAsync();
        });

        async Task<List<(string?, CanonStatus)>> StatusesOf(Guid universeId)
        {
            List<(string?, CanonStatus)> statuses = [];
            await WithDb(_factory, async db =>
            {
                var copy = await db.Stories.AsNoTracking().SingleAsync(each => each.UniverseId == universeId);
                statuses = [.. (await db.ProjectNodes.AsNoTracking().Where(node => node.StoryId == copy.Id).ToListAsync())
                    .OrderBy(node => node.Title).Select(node => (node.Title, node.CanonStatus))];
            });
            return statuses;
        }

        var archive = await RawArchive(client, u);
        var restored = await RestoreArchive(client, archive, "Status restored");
        Assert.Equal([("First", CanonStatus.Canon), ("Hello", CanonStatus.Idea), ("Second", CanonStatus.Draft)], await StatusesOf(restored.Id));

        // Version 62 knew no node status: every node restores Draft.
        var older = await RestoreArchive(client, Downgrade(archive, 62), "Status older");
        Assert.All(await StatusesOf(older.Id), node => Assert.Equal(CanonStatus.Draft, node.Item2));

        var refusal = await Refused(await Validate(client, Rewrite(archive, root =>
            Payload(root)["storyNodes"]![0]!["canonStatus"] = 7)));
        Assert.Contains(BackupIssueCodes.InvalidValue, refusal.IssueCodes);
    }

    [Fact]
    public async Task A_node_out_of_its_story_beat_or_levels_is_refused()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "stbkbroken");
        var u = universe.Id;
        var story = await CreateStory(client, u, "Broken");
        var other = await CreateStory(client, u, "Other");
        await SaveCustom(client, story, "speech", "line");
        await SaveCustom(client, other, "speech", "line");
        var (_, beats) = await SceneWithBeats(client, u, story, "Hall", "One", "Two");
        var (_, otherBeats) = await SceneWithBeats(client, u, other, "Road", "Ride");
        var speech = await Node(client, story, "speech", beats[0], title: "Hello");
        await Node(client, story, "line", parentId: speech.Id, title: "First");
        var elsewhere = await Node(client, other, "speech", otherBeats[0], title: "Away");

        var archive = await RawArchive(client, u);
        await Validated(client, archive);

        async Task AssertRefused(string code, Action<JsonArray, JsonArray> change)
        {
            var refusal = await Refused(await Validate(client, Rewrite(archive, root =>
                change(Payload(root)["storyNodes"]!.AsArray(), Payload(root)["storyLevels"]!.AsArray()))));
            Assert.Contains(code, refusal.IssueCodes);
        }

        JsonObject Titled(JsonArray nodes, string title) => nodes.Single(node => (string?)node!["title"] == title)!.AsObject();

        await AssertRefused(BackupIssueCodes.MissingReference, (nodes, _) => Titled(nodes, "Hello")["beatId"] = otherBeats[0].ToString());
        await AssertRefused(BackupIssueCodes.MissingReference, (nodes, _) => Titled(nodes, "First")["parentId"] = elsewhere.Id.ToString());
        await AssertRefused(BackupIssueCodes.MissingReference, (nodes, _) =>
        {
            Titled(nodes, "First")["beatId"] = beats[1].ToString();
        });
        await AssertRefused(BackupIssueCodes.InvalidValue, (nodes, _) => Titled(nodes, "Hello")["parentId"] = (string?)Titled(nodes, "First")["id"]);
        await AssertRefused(BackupIssueCodes.InvalidValue, (nodes, _) => Titled(nodes, "Hello")["level"] = "line");
        await AssertRefused(BackupIssueCodes.InvalidValue, (nodes, _) => Titled(nodes, "Hello")["level"] = "beat");
        await AssertRefused(BackupIssueCodes.InvalidValue, (_, levels) =>
        {
            // Without its saved levels the story takes the Writing defaults, which hold no node.
            foreach (var level in levels.Where(level => (string?)level!["storyId"] == story.ToString()).ToList())
            {
                levels.Remove(level);
            }
        });
    }
}
