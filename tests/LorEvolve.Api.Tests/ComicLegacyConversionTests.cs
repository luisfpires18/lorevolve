using System.Data.Common;
using System.Net.Http.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.ComicCollections;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using static LorEvolve.Api.Tests.CollaborationTestClient;
using static LorEvolve.Api.Tests.ComicCollectionTests;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;

namespace LorEvolve.Api.Tests;

/// <summary>The startup conversion of legacy Comic rows into nodes and Volumes (#666).</summary>
public sealed class ComicLegacyConversionTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task Chapters_pages_and_panels_become_nodes_and_volumes_become_volumes_with_their_ids()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "legacyconvert");
        var u = universe.Id;
        var comic = await Project(client, u, "Old comic", ProjectKind.Comic, null);
        var existing = await Node(client, comic.Id, "chapter", "Already here");
        var kept = await Collection(client, u, comic.Id, "Already collected");
        var ids = await ComicLegacySeed.Write(_factory, client, u, comic.Id);

        await Run();

        await WithDb(_factory, async db =>
        {
            await AssertNoLegacyRows(db, comic.Id);

            var nodes = await db.ProjectNodes.AsNoTracking().Where(node => node.ProjectId == comic.Id).ToDictionaryAsync(node => node.Id);
            Assert.Equal(8, nodes.Count);
            Assert.Equal(
                [existing, ids.Opening, ids.Second, ids.Third],
                nodes.Values.Where(node => node.ParentId == null).OrderBy(node => node.SortOrder).Select(node => node.Id));

            var chapter = nodes[ids.Opening];
            Assert.Equal(
                ("chapter", "Opening", "Opening synopsis", "Opening script", 3),
                (chapter.Level, chapter.Title, chapter.Summary, chapter.Body, chapter.Version));
            var page = nodes[ids.Page];
            Assert.Equal(("page", "Splash", "Page notes", (Guid?)ids.Opening, 0), (page.Level, page.Title, page.Notes, page.ParentId, page.SortOrder));
            var panel = nodes[ids.LinkedPanel];
            Assert.Equal(("panel", "Panel 0", "Line 0", (Guid?)ids.Page), (panel.Level, panel.Body, panel.Dialogue, panel.ParentId));
            Assert.Equal((Guid?)ids.Live, panel.CanonEntityId);
            Assert.Equal((Guid?)ids.Trashed, nodes[ids.TrashedPanel].CanonEntityId);
            Assert.Null(nodes[ids.ErasedPanel].CanonEntityId);
            Assert.Equal([0, 1, 2], new[] { ids.LinkedPanel, ids.TrashedPanel, ids.ErasedPanel }.Select(id => nodes[id].SortOrder));
            Assert.All(nodes.Values.Where(node => node.Id != existing), node =>
            {
                Assert.Equal((ComicLegacySeed.Created, ComicLegacySeed.Updated), (node.CreatedAt, node.UpdatedAt));
                Assert.Equal(Features.Lore.CanonStatus.Draft, node.CanonStatus);
            });

            var volumes = await db.ComicCollections.AsNoTracking()
                .Include(volume => volume.Entries)
                .Where(volume => volume.ProjectId == comic.Id)
                .OrderBy(volume => volume.SortOrder)
                .ToListAsync();
            Assert.Equal([kept, ids.First, ids.Later, ids.Empty], volumes.Select(volume => volume.Id));
            Assert.All(volumes.Skip(1), volume => Assert.Equal((ComicCollectionKinds.Volume, u), (volume.Kind, volume.UniverseId)));
            Assert.Equal(("First", "First summary"), (volumes[1].Name, volumes[1].Summary));
            Assert.Equal([ids.Opening, ids.Second], volumes[1].Entries.OrderBy(entry => entry.SortOrder).Select(entry => entry.NodeId));
            Assert.Equal([ids.Third], volumes[2].Entries.Select(entry => entry.NodeId));
            Assert.Empty(volumes[3].Entries);

            // The no format default holds the rows, so nothing is saved.
            Assert.False(await db.Set<ProjectLevel>().AnyAsync(level => level.ProjectId == comic.Id));
        });
    }

    [Fact]
    public async Task A_one_shot_saves_a_chapter_level_that_stays_saveable_without_a_name()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "legacyoneshot");
        var comic = await Project(client, universe.Id, "One shot", ProjectKind.Comic, "one-shot");
        await ComicLegacySeed.Write(_factory, client, universe.Id, comic.Id);

        await Run();

        var levels = await Levels(client, comic.Id);
        Assert.False(levels.IsDefault);
        Assert.Equal(["chapter", "page", "panel"], levels.Levels.Select(level => level.Key));
        Assert.Equal(ProjectLevels.DefaultId(comic.Id, "chapter"), levels.Levels[0].Id);
        await Saved(await PutLevels(client, comic.Id, levels.Version, [.. levels.Levels.Select(Keep)]));
    }

    [Fact]
    public async Task A_second_run_changes_nothing_and_other_projects_are_left_alone()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "legacytwice");
        var u = universe.Id;
        var other = (await PublishingTestClient.CreateUniverse(client, "Elsewhere")).Id;
        var comic = await Project(client, u, "Converted", ProjectKind.Comic, "manga");
        var far = await Project(client, other, "Far manga", ProjectKind.Comic, "manga");
        var untouched = await Node(client, far.Id, "chapter", "Far chapter");
        var film = await Project(client, u, "Film", ProjectKind.Film, null);
        var series = await Project(client, other, "Series", ProjectKind.Series, null);
        await ComicLegacySeed.Write(_factory, client, u, comic.Id);
        await ComicLegacySeed.Write(_factory, client, u, film.Id);
        await ComicLegacySeed.Write(_factory, client, other, series.Id);
        var farBefore = await Structure(client, far.Id);

        await Run();
        var after = await Snapshot(comic.Id);
        await Run();

        Assert.Equal(after, await Snapshot(comic.Id));
        Assert.Equivalent(farBefore, await Structure(client, far.Id));
        Assert.Contains(farBefore.Nodes, node => node.Id == untouched);
        await WithDb(_factory, async db =>
        {
            foreach (var id in new[] { film.Id, series.Id })
            {
                Assert.Equal(3, await db.ProjectSeasons.CountAsync(season => season.ProjectId == id));
                Assert.False(await db.ProjectNodes.AnyAsync(node => node.ProjectId == id));
                Assert.False(await db.ComicCollections.AnyAsync(volume => volume.ProjectId == id));
            }
        });
    }

    [Fact]
    public async Task A_failing_project_keeps_its_legacy_rows_and_the_next_one_converts()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "legacyfail");
        var one = await Project(client, universe.Id, "One", ProjectKind.Comic, "manga");
        var two = await Project(client, universe.Id, "Two", ProjectKind.Comic, "manga");

        // The run goes by the stored id (upper case text), so the failing one is the first of the two.
        var (first, second) = string.CompareOrdinal(one.Id.ToString().ToUpperInvariant(), two.Id.ToString().ToUpperInvariant()) < 0
            ? (one, two)
            : (two, one);
        var failing = await ComicLegacySeed.Write(_factory, client, universe.Id, first.Id);
        await ComicLegacySeed.Write(_factory, client, universe.Id, second.Id);

        _factory.Commands.FailWhen = command => command.CommandText.Contains("DELETE FROM \"ProjectSeasons\"", StringComparison.Ordinal)
            && command.Parameters.Cast<DbParameter>().Any(parameter =>
                string.Equals(parameter.Value?.ToString(), failing.First.ToString(), StringComparison.OrdinalIgnoreCase));
        try
        {
            await Run();
        }
        finally
        {
            _factory.Commands.FailWhen = null;
        }

        await WithDb(_factory, async db =>
        {
            Assert.Equal(3, await db.ProjectSeasons.CountAsync(season => season.ProjectId == first.Id));
            Assert.False(await db.ProjectNodes.AnyAsync(node => node.ProjectId == first.Id));
            Assert.False(await db.ComicCollections.AnyAsync(volume => volume.ProjectId == first.Id));
            await AssertNoLegacyRows(db, second.Id);
            Assert.Equal(7, await db.ProjectNodes.CountAsync(node => node.ProjectId == second.Id));
        });

        // The next start picks the kept one up.
        await Run();
        await WithDb(_factory, db => AssertNoLegacyRows(db, first.Id));
    }

    private Task Run() =>
        WithDb(_factory, db => ComicLegacyBackfill.RunAsync(db, NullLogger.Instance, CancellationToken.None));

    private static async Task AssertNoLegacyRows(LorEvolveDbContext db, Guid projectId)
    {
        Assert.False(await db.ProjectSeasons.AnyAsync(season => season.ProjectId == projectId));
        Assert.False(await db.ProjectEpisodes.AnyAsync(episode => episode.Season!.ProjectId == projectId));
        Assert.False(await db.ProjectPages.AnyAsync(page => page.Episode!.Season!.ProjectId == projectId));
        Assert.False(await db.ProjectPanels.AnyAsync(panel => panel.Page!.Episode!.Season!.ProjectId == projectId));
    }

    private async Task<string> Snapshot(Guid projectId)
    {
        var snapshot = "";
        await WithDb(_factory, async db =>
        {
            var nodes = await db.ProjectNodes.AsNoTracking().Where(node => node.ProjectId == projectId).OrderBy(node => node.Id)
                .Select(node => $"{node.Id} {node.ParentId} {node.SortOrder} {node.Version} {node.UpdatedAt:O}").ToListAsync();
            var volumes = await db.ComicCollections.AsNoTracking().Where(volume => volume.ProjectId == projectId).OrderBy(volume => volume.Id)
                .Select(volume => $"{volume.Id} {volume.SortOrder} {volume.Entries.Count} {volume.UpdatedAt:O}").ToListAsync();
            snapshot = string.Join('\n', nodes.Concat(volumes));
        });
        return snapshot;
    }

    private static async Task<Guid> Collection(HttpClient client, Guid universeId, Guid projectId, string name)
    {
        var response = await client.PostAsJsonAsync(
            Base(universeId), new ComicCollectionRequest(ComicCollectionKinds.Volume, name, null, null, projectId));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ComicCollectionResponse>())!.Id;
    }
}
