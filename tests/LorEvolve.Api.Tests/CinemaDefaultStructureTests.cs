using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;
using static LorEvolve.Api.Tests.ProjectLevelTests;
using static LorEvolve.Api.Tests.RestoreTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// A Film or Series without a format (#600 C1, ADR 0074): its kind default levels (a Film's sequences, scenes and beats;
/// a Series' tv-show list), the level routes, a backup round trip, and the format change guard between Cinema kinds.
/// The project keeps its null format.
/// </summary>
public sealed class CinemaDefaultStructureTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task A_film_without_a_format_takes_sequences_scenes_and_beats_and_refuses_an_act()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "cinefilm");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, null);

        var sequence = await Add(client, film.Id, "sequence");
        var scene = await Add(client, film.Id, "scene", sequence.Id);
        await Add(client, film.Id, "beat", scene.Id);

        var tree = await Tree(client, film.Id);
        Assert.Null(tree.Format);
        Assert.Equal(["sequence"], tree.Roots);
        Assert.Equal(["sequence", "scene", "beat"], tree.Levels.Select(level => level.Key));
        Assert.Equal(3, tree.Nodes.Count);

        await AssertRefused(await Post(client, film.Id, new ProjectNodeRequest("act")), "level");
        await AssertRefused(await Post(client, film.Id, new ProjectNodeRequest("act", sequence.Id)), "level");
        await AssertRefused(await Post(client, film.Id, new ProjectNodeRequest("scene")), "level");
        Assert.Null((await client.GetFromJsonAsync<ProjectDetail>($"/api/projects/{film.Id}"))!.Format);
    }

    [Fact]
    public async Task A_series_without_a_format_takes_seasons_episodes_an_optional_act_scenes_and_beats()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "cineseries");
        var series = await NewProject(client, universe.Id, ProjectKind.Series, null);

        var season = await Add(client, series.Id, "season");
        var episode = await Add(client, series.Id, "episode", season.Id);
        var act = await Add(client, series.Id, "act", episode.Id);
        await Add(client, series.Id, "scene", act.Id);
        var direct = await Add(client, series.Id, "scene", episode.Id);
        await Add(client, series.Id, "beat", direct.Id);

        var tree = await Tree(client, series.Id);
        Assert.Null(tree.Format);
        Assert.Equal(["season"], tree.Roots);
        Assert.Equal(ProjectStructures.DefaultLevels("tv-show")!.Select(level => level.Key), tree.Levels.Select(level => level.Key));
        Assert.Equal(6, tree.Nodes.Count);

        await AssertRefused(await Post(client, series.Id, new ProjectNodeRequest("episode")), "level");
        await AssertRefused(await Post(client, series.Id, new ProjectNodeRequest("beat", episode.Id)), "level");
        Assert.Null((await client.GetFromJsonAsync<ProjectDetail>($"/api/projects/{series.Id}"))!.Format);
    }

    [Theory]
    [InlineData(ProjectKind.Film)]
    [InlineData(ProjectKind.Series)]
    public async Task The_level_routes_answer_the_kind_default_as_default(ProjectKind kind)
    {
        var (client, universe) = await SignedInWithUniverse(_factory, $"cinelevels{kind}".ToLowerInvariant());
        var project = await NewProject(client, universe.Id, kind, null);

        var levels = await Levels(client, project.Id);

        Assert.True(levels.IsDefault);
        Assert.True(levels.IsEditable);
        Assert.Equal(ProjectStructures.DefaultLevels(kind, null)!.Select(level => level.Key), levels.Levels.Select(level => level.Key));
        Assert.All(levels.Levels, level => Assert.Null(level.Label));
        Assert.Equal(levels.Levels, (await Tree(client, project.Id)).Levels);
    }

    [Fact]
    public async Task A_backup_round_trip_keeps_the_tree_of_a_film_and_a_series_without_a_format()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "cinebackup");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, null, "Plain Film");
        var sequence = await Add(client, film.Id, "sequence");
        await Add(client, film.Id, "beat", (await Add(client, film.Id, "scene", sequence.Id)).Id);
        var series = await NewProject(client, universe.Id, ProjectKind.Series, null, "Plain Series");
        var episode = await Add(client, series.Id, "episode", (await Add(client, series.Id, "season")).Id);
        await Add(client, series.Id, "scene", (await Add(client, series.Id, "act", episode.Id)).Id);

        var restored = await RestoreArchive(client, await RawArchive(client, universe.Id), "Cinema restored");

        await WithDb(_factory, async db =>
        {
            var copies = await db.CreativeProjects.AsNoTracking().Where(each => each.UniverseId == restored.Id).ToListAsync();
            Assert.Equal(2, copies.Count);
            Assert.All(copies, copy => Assert.Null(copy.Format));

            var ids = copies.Select(copy => (Guid?)copy.Id).ToList();
            var nodes = await db.ProjectNodes.AsNoTracking().Where(node => ids.Contains(node.ProjectId)).ToListAsync();
            string Path(ProjectNode node) =>
                node.ParentId is { } parent ? $"{Path(nodes.Single(each => each.Id == parent))}/{node.Level}" : node.Level;

            var film = copies.Single(copy => copy.Kind == ProjectKind.Film).Id;
            Assert.Equal(
                ["sequence", "sequence/scene", "sequence/scene/beat"],
                nodes.Where(node => node.ProjectId == film).Select(Path).Order(StringComparer.Ordinal));
            Assert.Equal(
                ["season", "season/episode", "season/episode/act", "season/episode/act/scene"],
                nodes.Where(node => node.ProjectId != film).Select(Path).Order(StringComparer.Ordinal));
        });
    }

    [Fact]
    public async Task A_cinema_format_change_that_strands_a_node_is_refused_with_counts()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "cineguard");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, null);
        var sequence = await Add(client, film.Id, "sequence");
        await Add(client, film.Id, "beat", (await Add(client, film.Id, "scene", sequence.Id)).Id);

        // A feature film starts at acts: the root sequence has no place. The scene under it and its beat still fit.
        var refused = await Conflict(await PutProject(client, film, ProjectKind.Film, "feature-film"), ProjectLevels.StructureConflictCode);
        Assert.Equal(1, refused.GetProperty("affectedNodes").GetInt32());
        Assert.Equal("sequence", refused.GetProperty("levels")[0].GetProperty("key").GetString());
        Assert.Null((await client.GetFromJsonAsync<ProjectDetail>($"/api/projects/{film.Id}"))!.Format);

        // A Series default has no sequence: the change to Series is refused too.
        await Conflict(await PutProject(client, film, ProjectKind.Series, null), ProjectLevels.StructureConflictCode);

        // A change that strands nothing passes: an empty Film takes a format, a short film becomes a special.
        var empty = await NewProject(client, universe.Id, ProjectKind.Film, null, "Empty Film");
        var passed = await PutProject(client, empty, ProjectKind.Film, "feature-film");
        Assert.True(passed.IsSuccessStatusCode, await passed.Content.ReadAsStringAsync());
        var shortFilm = await NewProject(client, universe.Id, ProjectKind.Film, "short-film", "Short Film");
        await Add(client, shortFilm.Id, "beat", (await Add(client, shortFilm.Id, "scene")).Id);
        var special = await PutProject(client, shortFilm, ProjectKind.Film, "special");
        Assert.True(special.IsSuccessStatusCode, await special.Content.ReadAsStringAsync());

        // Other kinds behave as before: a change to a Game is not checked here.
        var current = (await client.GetFromJsonAsync<ProjectDetail>($"/api/projects/{film.Id}"))!;
        var game = await PutProject(client, current, ProjectKind.Game, null);
        Assert.True(game.IsSuccessStatusCode, await game.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{film.Id}/structure")).StatusCode);
    }
}
