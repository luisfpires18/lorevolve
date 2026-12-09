using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using LorEvolve.Api.Features.Restore;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;
using static LorEvolve.Api.Tests.ProjectLevelTests;
using static LorEvolve.Api.Tests.RestoreTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Saved structure levels in a universe backup (#614, format 60): they round trip with new ids, a node at a custom level
/// restores only beside them, an older file restores with none, and every broken level is refused.
/// </summary>
public sealed class ProjectLevelBackupTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task Saved_levels_and_a_node_at_a_custom_level_round_trip_and_an_older_file_restores_without_them()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlbackup");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        await SaveLevels(_factory, film.Id, ("act", false), ("sequence", true), ("scene", false), ("beat", false), ("speech", true));
        var act = await Add(client, film.Id, "act");
        var scene = await Add(client, film.Id, "scene", act.Id);
        var beat = await Add(client, film.Id, "beat", scene.Id);
        await Add(client, film.Id, "speech", beat.Id);

        var archive = await RawArchive(client, universe.Id);
        var restored = await RestoreArchive(client, archive, "Levels restored");

        await WithDb(_factory, async db =>
        {
            var copy = await db.CreativeProjects.AsNoTracking().SingleAsync(each => each.UniverseId == restored.Id);
            var levels = await db.Set<ProjectLevel>().AsNoTracking()
                .Where(level => level.ProjectId == copy.Id).OrderBy(level => level.SortOrder).ToListAsync();
            var original = await db.Set<ProjectLevel>().AsNoTracking().Where(level => level.ProjectId == film.Id).ToListAsync();

            Assert.Equal(["act", "sequence", "scene", "beat", "speech"], levels.Select(level => level.Key));
            Assert.Equal([false, true, false, false, true], levels.Select(level => level.IsOptional));
            Assert.Empty(levels.Select(level => level.Id).Intersect(original.Select(level => level.Id)));

            var nodes = await db.ProjectNodes.AsNoTracking().Where(node => node.ProjectId == copy.Id).ToListAsync();
            var speech = nodes.Single(node => node.Level == "speech");
            Assert.Equal("beat", nodes.Single(node => node.Id == speech.ParentId).Level);
        });

        // Version 59 knew no levels: without the custom node it restores, and its project has none.
        var older = Downgrade(Rewrite(archive, root => RemoveSpeech(Payload(root))), 59);
        var olderCopy = await RestoreArchive(client, older, "Levels older");
        await WithDb(_factory, async db =>
        {
            var copy = await db.CreativeProjects.AsNoTracking().SingleAsync(each => each.UniverseId == olderCopy.Id);
            Assert.False(await db.Set<ProjectLevel>().AnyAsync(level => level.ProjectId == copy.Id));
            Assert.Equal(3, await db.ProjectNodes.CountAsync(node => node.ProjectId == copy.Id));
        });
    }

    [Fact]
    public async Task Every_broken_level_is_refused()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlbroken");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var game = await NewProject(client, universe.Id, ProjectKind.Game, null, "A Game");
        await SaveLevels(_factory, film.Id, ("act", false), ("sequence", true), ("scene", false), ("beat", false), ("speech", false));
        var act = await Add(client, film.Id, "act");
        var scene = await Add(client, film.Id, "scene", act.Id);
        var beat = await Add(client, film.Id, "beat", scene.Id);
        await Add(client, film.Id, "speech", beat.Id);

        var archive = await RawArchive(client, universe.Id);
        await Validated(client, archive);

        async Task AssertRefused(string code, Action<JsonArray> change)
        {
            var refusal = await Refused(await Validate(client, Rewrite(archive, root =>
                change(Payload(root)["projectLevels"]!.AsArray()))));
            Assert.Contains(code, refusal.IssueCodes);
        }

        JsonObject At(JsonArray levels, int index) => levels[index]!.AsObject();

        await AssertRefused(BackupIssueCodes.InvalidValue, levels => At(levels, 0)["id"] = Guid.Empty.ToString());
        await AssertRefused(BackupIssueCodes.DuplicateId, levels => At(levels, 1)["id"] = (string?)At(levels, 0)["id"]);
        await AssertRefused(BackupIssueCodes.MissingMember, levels => At(levels, 4)["key"] = " ");
        await AssertRefused(BackupIssueCodes.TooLong, levels => At(levels, 4)["key"] = new string('s', 25));
        await AssertRefused(BackupIssueCodes.InvalidValue, levels => At(levels, 4)["key"] = "Speech");
        await AssertRefused(BackupIssueCodes.InvalidValue, levels => At(levels, 4)["label"] = "  ");
        await AssertRefused(BackupIssueCodes.TooLong, levels => At(levels, 4)["label"] = new string('s', 41));
        await AssertRefused(BackupIssueCodes.MissingReference, levels => At(levels, 0)["projectId"] = Guid.NewGuid().ToString());
        await AssertRefused(BackupIssueCodes.InvalidValue, levels => At(levels, 0)["projectId"] = game.Id.ToString());
        await AssertRefused(BackupIssueCodes.Duplicate, levels => At(levels, 1)["key"] = "act");
        await AssertRefused(BackupIssueCodes.InvalidOrder, levels => At(levels, 4)["sortOrder"] = 9);
        await AssertRefused(BackupIssueCodes.InvalidOrder, levels => At(levels, 4)["sortOrder"] = 3);
        await AssertRefused(BackupIssueCodes.InvalidValue, levels =>
        {
            for (var extra = 5; extra < 13; extra++)
            {
                var level = At(levels, 4).DeepClone().AsObject();
                level["id"] = Guid.NewGuid().ToString();
                level["key"] = $"extra-{extra}";
                level["sortOrder"] = extra;
                levels.Add(level);
            }
        });

        // With no saved levels the format's defaults apply, and they refuse the speech node.
        await AssertRefused(BackupIssueCodes.InvalidValue, levels => levels.Clear());
    }

    [Fact]
    public async Task Each_node_status_round_trips_an_older_file_restores_draft_and_an_unknown_one_is_refused()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "nodestatusbackup");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var act = await Add(client, film.Id, "act");
        var scene = await Add(client, film.Id, "scene", act.Id);
        await Add(client, film.Id, "beat", scene.Id);
        await WithDb(_factory, async db =>
        {
            foreach (var node in await db.ProjectNodes.Where(node => node.ProjectId == film.Id).ToListAsync())
            {
                node.CanonStatus = node.Level switch { "act" => CanonStatus.Idea, "beat" => CanonStatus.Canon, _ => CanonStatus.Draft };
            }

            await db.SaveChangesAsync();
        });

        async Task<Dictionary<string, CanonStatus>> StatusesOf(Guid universeId)
        {
            var statuses = new Dictionary<string, CanonStatus>();
            await WithDb(_factory, async db =>
            {
                var copy = await db.CreativeProjects.AsNoTracking().SingleAsync(each => each.UniverseId == universeId);
                foreach (var node in await db.ProjectNodes.AsNoTracking().Where(node => node.ProjectId == copy.Id).ToListAsync())
                {
                    statuses[node.Level] = node.CanonStatus;
                }
            });
            return statuses;
        }

        var archive = await RawArchive(client, universe.Id);
        var restored = await RestoreArchive(client, archive, "Status restored");
        Assert.Equal(
            new Dictionary<string, CanonStatus> { ["act"] = CanonStatus.Idea, ["scene"] = CanonStatus.Draft, ["beat"] = CanonStatus.Canon },
            await StatusesOf(restored.Id));

        // Version 62 knew no node status: every node restores Draft, even one the file says is Canon.
        var older = await RestoreArchive(client, Downgrade(archive, 62), "Status older");
        Assert.All((await StatusesOf(older.Id)).Values, status => Assert.Equal(CanonStatus.Draft, status));

        var refusal = await Refused(await Validate(client, Rewrite(archive, root =>
            Payload(root)["projectNodes"]![0]!["canonStatus"] = 7)));
        Assert.Contains(BackupIssueCodes.InvalidValue, refusal.IssueCodes);
    }

    [Theory]
    [InlineData(ProjectKind.Series, "tv-show")]
    [InlineData(ProjectKind.Comic, "manga")]
    public async Task A_series_and_a_comic_keep_each_node_status_through_a_backup(ProjectKind kind, string format)
    {
        var (client, universe) = await SignedInWithUniverse(_factory, $"statusbackup{kind}".ToLowerInvariant());
        var project = await NewProject(client, universe.Id, kind, format);
        var levels = await Levels(client, project.Id);
        await Saved(await PutLevels(client, project.Id, levels.Version,
            [.. levels.Levels.Select(Keep), new ProjectLevelInput(null, "moment", "Moment", false)]));
        var chain = new List<ProjectNodeDetail>();
        foreach (var key in levels.Levels.Where(level => !level.IsOptional).Select(level => level.Key).Append("moment"))
        {
            chain.Add(await Add(client, project.Id, key, chain.LastOrDefault()?.Id));
        }

        foreach (var (node, status) in new[] { (chain[0], CanonStatus.Idea), (chain[^1], CanonStatus.Canon) })
        {
            var response = await client.PutAsJsonAsync(
                $"/api/projects/{project.Id}/structure/{node.Id}",
                new ProjectNodeUpdate(node.Title, node.Summary, node.Body, node.Version, CanonStatus: status));
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        }

        var restored = await RestoreArchive(client, await RawArchive(client, universe.Id), $"{kind} statuses");

        await WithDb(_factory, async db =>
        {
            var copy = await db.CreativeProjects.AsNoTracking().SingleAsync(each => each.UniverseId == restored.Id);
            var statuses = await db.ProjectNodes.AsNoTracking()
                .Where(node => node.ProjectId == copy.Id)
                .ToDictionaryAsync(node => node.Level, node => node.CanonStatus);
            Assert.Equal(CanonStatus.Idea, statuses[chain[0].Level]);
            Assert.Equal(CanonStatus.Canon, statuses["moment"]);
            Assert.Equal(chain.Count, statuses.Count);
        });
    }

    private static void RemoveSpeech(JsonObject payload)
    {
        var nodes = payload["projectNodes"]!.AsArray();
        nodes.Remove(nodes.Single(node => (string?)node!["level"] == "speech"));
    }
}
