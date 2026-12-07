using System.Data.Common;
using System.Text.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using static LorEvolve.Api.Tests.CollaborationTestClient;
using static LorEvolve.Api.Tests.ComicCollectionTests;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;

namespace LorEvolve.Api.Tests;

/// <summary>The startup conversion of legacy Film and Series rows into nodes (#670).</summary>
public sealed class CinemaLegacyConversionTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Theory]
    [InlineData(ProjectKind.Series, "season", "episode")]
    [InlineData(ProjectKind.Film, "sequence", "scene")]
    public async Task Legacy_rows_become_nodes_with_their_ids_after_the_nodes_already_there(
        ProjectKind kind, string outer, string inner)
    {
        var (client, universe) = await SignedInWithUniverse(_factory, $"cinemaconvert{outer}");
        var project = await Project(client, universe.Id, "Old", kind, null);
        var existing = await Node(client, project.Id, outer, "Already here");
        var ids = await CinemaLegacySeed.Write(_factory, project.Id);

        await Run(universe.Id);

        await WithDb(_factory, async db =>
        {
            await AssertNoLegacyRows(db, project.Id);

            var nodes = await db.ProjectNodes.AsNoTracking().Where(node => node.ProjectId == project.Id).ToDictionaryAsync(node => node.Id);
            Assert.Equal(7, nodes.Count);
            Assert.Equal(
                [existing, ids.First, ids.Later, ids.Empty],
                nodes.Values.Where(node => node.ParentId == null).OrderBy(node => node.SortOrder).Select(node => node.Id));
            Assert.Equal(
                [ids.Opening, ids.Second],
                nodes.Values.Where(node => node.ParentId == ids.First).OrderBy(node => node.SortOrder).Select(node => node.Id));

            var band = nodes[ids.First];
            Assert.Equal((outer, "First", "First summary", 1), (band.Level, band.Title, band.Summary, band.Version));
            var unit = nodes[ids.Second];
            Assert.Equal(
                (inner, "Second", "Second synopsis", "Second script", 3, 1),
                (unit.Level, unit.Title, unit.Summary, unit.Body, unit.Version, unit.SortOrder));
            Assert.All(nodes.Values.Where(node => node.Id != existing), node =>
            {
                Assert.Equal((CinemaLegacySeed.Created, CinemaLegacySeed.Updated), (node.CreatedAt, node.UpdatedAt));
                Assert.Equal(CanonStatus.Draft, node.CanonStatus);
            });

            // The no format default holds the rows, so no level rows are written.
            Assert.False(await db.Set<ProjectLevel>().AnyAsync(level => level.ProjectId == project.Id));
        });

        // A film's script is the project's own, not the universe's lore.
        var searched = await client.GetStringAsync($"/api/universes/{universe.Id}/search?query=Opening");
        Assert.DoesNotContain("Opening script", searched, StringComparison.Ordinal);
        var lore = await client.GetStringAsync($"/api/universes/{universe.Id}/entities");
        Assert.DoesNotContain("Opening", lore, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_changed_list_is_saved_and_shows_in_the_level_routes()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "cinemalevels");
        var film = await Project(client, universe.Id, "Feature", ProjectKind.Film, "feature-film");
        await CinemaLegacySeed.Write(_factory, film.Id);

        await Run(universe.Id);

        var levels = await Levels(client, film.Id);
        Assert.False(levels.IsDefault);
        Assert.Equal(["act", "sequence", "scene", "beat"], levels.Levels.Select(level => level.Key));
        Assert.Equal([true, true, false, false], levels.Levels.Select(level => level.IsOptional));
    }

    [Fact]
    public async Task A_project_that_cannot_convert_keeps_its_rows_and_is_logged_at_every_run()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "cinemarefused");
        var reversed = await Project(client, universe.Id, "Reversed", ProjectKind.Film, null);
        var full = await Project(client, universe.Id, "Full", ProjectKind.Film, null);
        var paged = await Project(client, universe.Id, "Paged", ProjectKind.Series, null);
        var fine = await Project(client, universe.Id, "Fine", ProjectKind.Series, null);
        await SaveLevels(reversed.Id, "scene", "sequence");
        await SaveLevels(full.Id, "a", "b", "c", "d", "e", "f", "g", "h", "i", "j", "k", "scene");
        await CinemaLegacySeed.Write(_factory, reversed.Id);
        await CinemaLegacySeed.Write(_factory, full.Id);
        var pages = await CinemaLegacySeed.Write(_factory, paged.Id);
        await CinemaLegacySeed.Write(_factory, fine.Id);
        await WithDb(_factory, async db =>
        {
            db.ProjectPages.Add(new ProjectPage { Id = Guid.NewGuid(), EpisodeId = pages.Opening, Name = "Stray" });
            await db.SaveChangesAsync();
        });
        Guid[] failing = [reversed.Id, full.Id, paged.Id];

        var first = await Run(universe.Id);
        var second = await Run(universe.Id);

        foreach (var (log, converted) in new[] { (first, 1), (second, 0) })
        {
            var errors = log.Entries.Where(entry => entry.Level == LogLevel.Error).Select(entry => entry.Message).ToList();
            Assert.Equal(3, errors.Count);
            Assert.All(failing, id => Assert.Single(errors, message => message.Contains(id.ToString(), StringComparison.Ordinal)));
            var summary = Assert.Single(log.Entries, entry => entry.Level == LogLevel.Information);
            Assert.EndsWith($": {converted} projects converted, 3 failed.", summary.Message, StringComparison.Ordinal);
        }

        await WithDb(_factory, async db =>
        {
            foreach (var id in failing)
            {
                Assert.Equal(3, await db.ProjectSeasons.CountAsync(season => season.ProjectId == id));
                Assert.False(await db.ProjectNodes.AnyAsync(node => node.ProjectId == id));
            }

            Assert.Equal(1, await db.ProjectPages.CountAsync(page => page.EpisodeId == pages.Opening));
            await AssertNoLegacyRows(db, fine.Id);
        });
    }

    [Fact]
    public async Task A_second_run_changes_nothing_and_other_projects_are_left_alone()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "cinematwice");
        var u = universe.Id;
        var series = await Project(client, u, "Converted", ProjectKind.Series, null);
        var other = await Project(client, u, "Other film", ProjectKind.Film, null);
        var untouched = await Node(client, other.Id, "sequence", "Other sequence");
        var comic = await Project(client, u, "Comic", ProjectKind.Comic, null);
        var game = await Project(client, u, "Game", ProjectKind.Game, null);
        await CinemaLegacySeed.Write(_factory, series.Id);
        await CinemaLegacySeed.Write(_factory, comic.Id);
        await CinemaLegacySeed.Write(_factory, game.Id);
        var otherBefore = await Structure(client, other.Id);

        await Run(u);
        var after = await Snapshot(series.Id);
        await Run(u);

        Assert.Equal(after, await Snapshot(series.Id));
        Assert.Equivalent(otherBefore, await Structure(client, other.Id));
        Assert.Contains(otherBefore.Nodes, node => node.Id == untouched);
        await WithDb(_factory, async db =>
        {
            foreach (var id in new[] { comic.Id, game.Id })
            {
                Assert.Equal(3, await db.ProjectSeasons.CountAsync(season => season.ProjectId == id));
                Assert.False(await db.ProjectNodes.AnyAsync(node => node.ProjectId == id));
            }
        });
    }

    [Fact]
    public async Task A_failing_project_is_rolled_back_and_the_next_one_converts()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "cinemafail");
        var one = await Project(client, universe.Id, "One", ProjectKind.Film, "short-film");
        var two = await Project(client, universe.Id, "Two", ProjectKind.Film, "short-film");

        // The run goes by the stored id (upper case text), so the failing one is the first of the two.
        var (first, second) = string.CompareOrdinal(one.Id.ToString().ToUpperInvariant(), two.Id.ToString().ToUpperInvariant()) < 0
            ? (one, two)
            : (two, one);
        var failing = await CinemaLegacySeed.Write(_factory, first.Id);
        await CinemaLegacySeed.Write(_factory, second.Id);

        _factory.Commands.FailWhen = command => command.CommandText.Contains("DELETE FROM \"ProjectSeasons\"", StringComparison.Ordinal)
            && command.Parameters.Cast<DbParameter>().Any(parameter =>
                string.Equals(parameter.Value?.ToString(), failing.First.ToString(), StringComparison.OrdinalIgnoreCase));
        try
        {
            await Run(universe.Id);
        }
        finally
        {
            _factory.Commands.FailWhen = null;
        }

        await WithDb(_factory, async db =>
        {
            Assert.Equal(3, await db.ProjectSeasons.CountAsync(season => season.ProjectId == first.Id));
            Assert.False(await db.ProjectNodes.AnyAsync(node => node.ProjectId == first.Id));
            Assert.False(await db.Set<ProjectLevel>().AnyAsync(level => level.ProjectId == first.Id));
            await AssertNoLegacyRows(db, second.Id);
            Assert.Equal(6, await db.ProjectNodes.CountAsync(node => node.ProjectId == second.Id));
        });
    }

    [Fact]
    public async Task A_script_read_by_its_legacy_id_over_mcp_is_the_same_after_conversion()
    {
        // The consent flow needs a browser that follows no redirect.
        var (client, _) = await McpTestClient.NewBrowser(_factory, "cinemamcp");
        var universe = await PublishingTestClient.CreateUniverse(client, "Mcp world");
        var series = await Project(client, universe.Id, "Show", ProjectKind.Series, null);
        var ids = await CinemaLegacySeed.Write(_factory, series.Id);
        var connection = await McpTestClient.Connect(_factory, client, universe.Id);
        await using var mcp = await McpTestClient.SdkClient(_factory, universe.Id, connection.AccessToken);

        async Task<string?> Script()
        {
            var result = await mcp.CallToolAsync(
                "get_project_script",
                new Dictionary<string, object?> { ["projectId"] = series.Id.ToString(), ["unitId"] = ids.Opening.ToString() });
            var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));
            Assert.False(result.IsError ?? false, text);
            using var json = JsonDocument.Parse(text);
            return json.RootElement.GetProperty("script").GetString();
        }

        var before = await Script();
        await Run(universe.Id);

        await WithDb(_factory, db => AssertNoLegacyRows(db, series.Id));
        Assert.Equal("Opening script", before);
        Assert.Equal(before, await Script());
    }

    private async Task<CapturedLog> Run(Guid universeId)
    {
        var log = new CapturedLog();
        await WithDb(_factory, db => CinemaLegacyBackfill.RunAsync(db, log, universeId, CancellationToken.None));
        return log;
    }

    private Task SaveLevels(Guid projectId, params string[] keys) => WithDb(_factory, async db =>
    {
        db.Set<ProjectLevel>().AddRange(keys.Select((key, order) =>
            new ProjectLevel { Id = Guid.NewGuid(), ProjectId = projectId, Key = key, SortOrder = order }));
        await db.SaveChangesAsync();
    });

    private static async Task AssertNoLegacyRows(LorEvolveDbContext db, Guid projectId)
    {
        Assert.False(await db.ProjectSeasons.AnyAsync(season => season.ProjectId == projectId));
        Assert.False(await db.ProjectEpisodes.AnyAsync(episode => episode.Season!.ProjectId == projectId));
    }

    private async Task<string> Snapshot(Guid projectId)
    {
        var snapshot = "";
        await WithDb(_factory, async db => snapshot = string.Join('\n', await db.ProjectNodes.AsNoTracking()
            .Where(node => node.ProjectId == projectId).OrderBy(node => node.Id)
            .Select(node => $"{node.Id} {node.ParentId} {node.SortOrder} {node.Version} {node.UpdatedAt:O}").ToListAsync()));
        return snapshot;
    }

    private sealed class CapturedLog : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
