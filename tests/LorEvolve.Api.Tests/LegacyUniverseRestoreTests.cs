using System.Text.Json.Nodes;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.ProjectEntities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.RestoreTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Restoring the pre-M16 file of the mixed universe (#688). A restore gives every record a new id (ADR 0032), so each
/// file id is read as the one record the restore made for it, found by its label.
/// </summary>
public sealed class LegacyUniverseRestoreTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task The_old_file_restores_as_the_backfill_converts_it()
    {
        var seeded = await LegacyUniverseSeed.Write(_factory, "restore");
        await WithDb(_factory, async db =>
        {
            await ComicLegacyBackfill.RunAsync(db, NullLogger.Instance, CancellationToken.None);
            await CinemaLegacyBackfill.RunAsync(db, NullLogger.Instance, null, CancellationToken.None);
        });
        var file = LegacyUniverseSeed.FixturePayload();

        var restored = await RestoreArchive(seeded.Client, LegacyUniverseSeed.FixtureArchive(), "Restored");

        var ids = await Map(restored.Id, file);
        await AssertRestored(restored.Id, file, ids);

        await AssertStoryAndGameKept(seeded.Client, restored.Id);

        // The story, the Game, levels and everything else read as they do where the backfill ran.
        Assert.Equal(
            await LegacyUniverseSnapshot.Content(seeded.Client, seeded.Universe),
            await LegacyUniverseSnapshot.Content(seeded.Client, restored.Id));
    }

    [Fact]
    public async Task A_second_restore_gives_the_same_universe_and_changes_nothing_already_there()
    {
        var seeded = await LegacyUniverseSeed.Write(_factory, "restoretwice");
        var file = LegacyUniverseSeed.FixturePayload();
        var untouched = await LegacyUniverseSnapshot.Rows(_factory);

        var once = await RestoreArchive(seeded.Client, LegacyUniverseSeed.FixtureArchive(), "Once");

        var afterOnce = await LegacyUniverseSnapshot.Rows(_factory);
        Assert.Empty(untouched.Except(afterOnce));
        var first = await Map(once.Id, file);
        await LegacyUniverseReads.AssertReadable(_factory, seeded.Client, once.Id, file, id => first[id]);
        var beforeTwice = await LegacyUniverseSnapshot.Rows(_factory);

        var twice = await RestoreArchive(seeded.Client, LegacyUniverseSeed.FixtureArchive(), "Twice");

        Assert.Empty(beforeTwice.Except(await LegacyUniverseSnapshot.Rows(_factory)));
        var second = await Map(twice.Id, file);
        await AssertRestored(twice.Id, file, second);
        Assert.Empty(first.Values.Intersect(second.Values));
    }

    [Fact]
    public async Task A_current_file_with_a_dangling_panel_link_is_still_refused()
    {
        var seeded = await LegacyUniverseSeed.Write(_factory, "restorecurrent");

        var response = await Validate(seeded.Client, await RawArchive(seeded.Client, seeded.Universe));

        var refusal = await Refused(response);
        Assert.Contains(refusal.Issues, issue => issue.Message.Contains("shows a lore entry this file does not hold", StringComparison.Ordinal));
    }

    /// <summary>The Writing story and the Game against the file itself, because nothing converts them.</summary>
    private static async Task AssertStoryAndGameKept(HttpClient client, Guid universeId)
    {
        var file = JsonNode.Parse(DocumentText(LegacyUniverseSeed.FixtureArchive()))!["payload"]!;
        var restored = JsonNode.Parse(DocumentText(await RawArchive(client, universeId)))!["payload"]!;
        var ids = new Dictionary<string, string>();

        LegacyUniverseSnapshot.AssertKept(file["stories"], restored["stories"], ids, "stories");

        JsonNode Game(JsonNode payload) =>
            payload["creativeProjects"]!.AsArray().Single(project => (string?)project!["name"] == "Play")!;

        LegacyUniverseSnapshot.AssertKept(Game(file), Game(restored), ids, "game");
        // The file's one project entry is the Game's.
        LegacyUniverseSnapshot.AssertKept(file["projectEntities"], restored["projectEntities"], ids, "projectEntities");
        Assert.Equal(ids.Count, ids.Values.Distinct().Count());
    }

    private async Task AssertRestored(Guid universeId, UniverseBackupPayload file, Dictionary<Guid, Guid> ids)
    {
        // No file id survives, and the live and trashed links name the restored entries.
        Assert.Empty(ids.Keys.Intersect(ids.Values));
        Assert.Equal(2, LegacyUniverseRows.Of(file).Count(row => row.Entry is not null));
        await WithDb(_factory, db => LegacyUniverseRows.AssertConverted(db, universeId, file, id => ids[id]));
    }

    /// <summary>File id to restored id for every project, entry, node and Volume; a label used twice or never fails.</summary>
    private async Task<Dictionary<Guid, Guid>> Map(Guid universeId, UniverseBackupPayload file)
    {
        var map = new Dictionary<Guid, Guid>();

        await WithDb(_factory, async db =>
        {
            var projects = await db.CreativeProjects.Where(project => project.UniverseId == universeId).ToListAsync();
            var projectIds = projects.Select(project => project.Id).ToList();
            var nodes = await db.ProjectNodes.AsNoTracking()
                .Where(node => projectIds.Contains(node.ProjectId!.Value)).ToListAsync();
            var entries = await db.Entities.Where(entry => entry.UniverseId == universeId).ToListAsync();
            var volumes = await db.ComicCollections.Where(volume => volume.UniverseId == universeId).ToListAsync();

            foreach (var project in file.CreativeProjects!)
            {
                map[project.Id] = projects.Single(candidate => candidate.Name == project.Name).Id;
            }

            foreach (var entry in file.Entities)
            {
                map[entry.Id] = entries.Single(candidate => candidate.Name == entry.Name).Id;
            }

            foreach (var row in LegacyUniverseRows.Of(file))
            {
                map[row.Id] = nodes.Single(node => (node.Title ?? node.Body) == row.Label).Id;
            }

            foreach (var season in file.ProjectSeasons!)
            {
                // Only the Comic's season is a Volume; the others are nodes, mapped above.
                if (!map.ContainsKey(season.Id))
                {
                    map[season.Id] = volumes.Single(volume => volume.Name == season.Name).Id;
                }
            }
        });

        return map;
    }
}
