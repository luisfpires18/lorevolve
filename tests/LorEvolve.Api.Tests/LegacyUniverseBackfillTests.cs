using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.ProjectEntities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>The startup backfills on one mixed pre-M16 universe (#688): the path PROD takes, asserted on literal ids.</summary>
// Cited by docs/testing/configurable-structure-matrix.md: rename there too.
public sealed class LegacyUniverseBackfillTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task Every_legacy_row_becomes_a_node_with_its_id_and_nothing_else_changes()
    {
        var seeded = await LegacyUniverseSeed.Write(_factory, "backfill");
        var before = await Export(seeded);
        var rows = await LegacyUniverseSnapshot.Rows(_factory);

        await Backfill();

        await WithDb(_factory, async db =>
        {
            await LegacyUniverseRows.AssertConverted(db, seeded.Universe, before, id => id);

            // The nodes the feature film already had keep their places; the sequence follows them.
            Assert.Equal(
                ["Setup 0", "Payoff 1", "Chase 2"],
                await db.ProjectNodes.Where(node => node.ProjectId == seeded.ActFilm && node.ParentId == null)
                    .OrderBy(node => node.SortOrder).Select(node => node.Title + " " + node.SortOrder).ToListAsync());

            var panels = await db.ProjectNodes.AsNoTracking()
                .Where(node => node.ProjectId == seeded.Comic && node.Level == "panel")
                .OrderBy(node => node.SortOrder).ToListAsync();
            Assert.Equal([seeded.Live, seeded.Trashed, null], panels.Select(panel => panel.CanonEntityId));
            Assert.Equal(seeded.ErasedPanel, panels[2].Id);
        });

        var after = await LegacyUniverseSnapshot.Rows(_factory);
        var changed = rows.Except(after).Concat(after.Except(rows)).ToList();
        string[] converted =
        [
            "ProjectSeasons", "ProjectEpisodes", "ProjectPages", "ProjectPanels", "ProjectNodes", "ProjectLevels",
            "ComicCollections", "ComicCollectionEntries",
        ];
        Assert.NotEmpty(changed);
        Assert.All(changed, row => Assert.Contains(row.Split('|')[0], converted));

        // The Game and the other owner's film share those tables.
        Assert.All(changed, row =>
        {
            Assert.DoesNotContain(seeded.Game.ToString(), row, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(seeded.OtherFilm.ToString(), row, StringComparison.OrdinalIgnoreCase);
        });

        await Backfill();

        Assert.Equal(after.Order(), (await LegacyUniverseSnapshot.Rows(_factory)).Order());
    }

    [Fact]
    public async Task Converted_projects_read_the_same_by_their_legacy_ids()
    {
        var seeded = await LegacyUniverseSeed.Write(_factory, "backfillread");
        var before = await Export(seeded);

        await Backfill();

        await LegacyUniverseReads.AssertReadable(_factory, seeded.Client, seeded.Universe, before, id => id);
    }

    private static async Task<UniverseBackupPayload> Export(LegacyUniverseSeed.Seeded seeded) =>
        (await Backup(seeded.Client, seeded.Universe)).Payload;

    /// <summary>Both, over every universe, in the order the host starts them.</summary>
    private Task Backfill() => WithDb(_factory, async db =>
    {
        await ComicLegacyBackfill.RunAsync(db, NullLogger.Instance, CancellationToken.None);
        await CinemaLegacyBackfill.RunAsync(db, NullLogger.Instance, null, CancellationToken.None);
    });
}
