using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Project level definitions (#614): the default lists reproduce today's rules exactly, default ids are stable, saved
/// levels shape node create and move for their own project only, and a kind or format change is refused while saved
/// levels exist. Saved rows are written straight through the DbContext: the API that writes them is #615.
/// </summary>
public sealed class ProjectLevelTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    /// <summary>The map every format had before #614, copied literally.</summary>
    private static readonly Dictionary<string, (string[] Roots, Dictionary<string, string[]> Children)> Before = new()
    {
        ["western-comic"] = (["issue"], new() { ["issue"] = ["page"], ["page"] = ["panel"], ["panel"] = [] }),
        ["manga"] = (["chapter"], new() { ["chapter"] = ["page"], ["page"] = ["panel"], ["panel"] = [] }),
        ["graphic-novel"] = (["chapter", "page"], new() { ["chapter"] = ["page"], ["page"] = ["panel"], ["panel"] = [] }),
        ["one-shot"] = (["page"], new() { ["page"] = ["panel"], ["panel"] = [] }),
        ["webcomic"] = (["episode"], new() { ["episode"] = ["page"], ["page"] = ["panel"], ["panel"] = [] }),
        ["feature-film"] = (["act"], new() { ["act"] = ["sequence", "scene"], ["sequence"] = ["scene"], ["scene"] = ["beat"], ["beat"] = [] }),
        ["short-film"] = (["scene"], new() { ["scene"] = ["beat"], ["beat"] = [] }),
        ["special"] = (["scene"], new() { ["scene"] = ["beat"], ["beat"] = [] }),
        ["trailer"] = (["segment"], new() { ["segment"] = ["shot"], ["shot"] = [] }),
        ["tv-show"] = (["season"], new()
        {
            ["season"] = ["episode"], ["episode"] = ["act", "scene"], ["act"] = ["scene"], ["scene"] = ["beat"], ["beat"] = [],
        }),
        ["limited-series"] = (["episode"], new()
        {
            ["episode"] = ["act", "scene"], ["act"] = ["scene"], ["scene"] = ["beat"], ["beat"] = [],
        }),
    };

    [Fact]
    public void Every_format_default_list_derives_the_rules_it_had_before()
    {
        foreach (var (format, (roots, children)) in Before)
        {
            var rules = ProjectStructures.For(format)!;
            Assert.Equal(roots, rules.Roots);
            Assert.Equal(children.Keys.Order(), rules.Children.Keys.Order());
            foreach (var (level, held) in children)
            {
                Assert.Equal(held, rules.Children[level]);
            }
        }

        Assert.Null(ProjectStructures.For("novel"));
        Assert.Null(ProjectStructures.For(null));
    }

    [Fact]
    public void Default_ids_are_name_based_and_stable()
    {
        // The RFC 9562 example: the DNS namespace and "www.example.com".
        Assert.Equal(
            Guid.Parse("2ed6657d-e927-568b-95e1-2665a8aea6a2"),
            ProjectLevels.DefaultId(Guid.Parse("6ba7b810-9dad-11d1-80b4-00c04fd430c8"), "www.example.com"));

        var project = Guid.NewGuid();
        Assert.Equal(ProjectLevels.DefaultId(project, "act"), ProjectLevels.DefaultId(project, "act"));
        Assert.NotEqual(ProjectLevels.DefaultId(project, "act"), ProjectLevels.DefaultId(project, "scene"));
        Assert.NotEqual(ProjectLevels.DefaultId(project, "act"), ProjectLevels.DefaultId(Guid.NewGuid(), "act"));
    }

    [Fact]
    public async Task A_project_without_saved_levels_reads_its_defaults_with_the_same_ids_and_tree_as_before()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvldefault");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var comic = await NewProject(client, universe.Id, ProjectKind.Comic, "graphic-novel");
        var act = await Add(client, film.Id, "act");
        await Add(client, film.Id, "scene", act.Id);
        await Add(client, comic.Id, "page");

        var first = await Tree(client, film.Id);
        var second = await Tree(client, film.Id);
        Assert.Equal(["act", "sequence", "scene", "beat"], first.Levels.Select(level => level.Key));
        Assert.Equal([false, true, false, false], first.Levels.Select(level => level.IsOptional));
        Assert.Equal([0, 1, 2, 3], first.Levels.Select(level => level.Order));
        Assert.All(first.Levels, level => Assert.Null(level.Label));
        Assert.Equal(first.Levels.Select(level => level.Id), second.Levels.Select(level => level.Id));
        Assert.Equal(ProjectLevels.DefaultId(film.Id, "act"), first.Levels[0].Id);
        Assert.Equal(["act"], first.Roots);
        Assert.Equal(["sequence", "scene"], first.Children["act"]);
        Assert.Equal(2, first.Nodes.Count);

        var comicTree = await Tree(client, comic.Id);
        Assert.Equal(["chapter", "page"], comicTree.Roots);
        Assert.Equal(["chapter", "page", "panel"], comicTree.Levels.Select(level => level.Key));
        Assert.Single(comicTree.Nodes);
    }

    [Fact]
    public async Task Saved_levels_shape_create_and_move_and_stay_in_their_project()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlspeech");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var other = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film", "Other Film");
        await SaveLevels(_factory, film.Id, ("act", false), ("sequence", true), ("scene", false), ("beat", false), ("speech", false));

        var act = await Add(client, film.Id, "act");
        var scene = await Add(client, film.Id, "scene", act.Id);
        var beat = await Add(client, film.Id, "beat", scene.Id);
        var otherBeat = await Add(client, film.Id, "beat", scene.Id);
        var speech = await Add(client, film.Id, "speech", beat.Id);

        // Under a scene, a speech is the existing invalid-level 400.
        await AssertRefused(await Post(client, film.Id, new ProjectNodeRequest("speech", scene.Id)), "level");

        var tree = await Tree(client, film.Id);
        Assert.Equal(["act", "sequence", "scene", "beat", "speech"], tree.Levels.Select(level => level.Key));
        Assert.Equal(["speech"], tree.Children["beat"]);
        Assert.Empty(tree.Children["speech"]);

        // Move to another beat: allowed and renumbered. Under a scene or to the root: refused, nothing changes.
        Assert.True((await MoveResponse(client, film.Id, speech.Id, new ProjectNodeMove(0, otherBeat.Id))).IsSuccessStatusCode);
        await AssertRefused(await MoveResponse(client, film.Id, speech.Id, new ProjectNodeMove(0, scene.Id)), "parentId");
        await AssertRefused(await MoveResponse(client, film.Id, speech.Id, new ProjectNodeMove(0)), "parentId");
        var moved = (await Tree(client, film.Id)).Nodes.Single(node => node.Id == speech.Id);
        Assert.Equal(otherBeat.Id, moved.ParentId);
        Assert.Equal(0, moved.SortOrder);

        // Project B keeps its defaults: no speech level.
        var otherAct = await Add(client, other.Id, "act");
        var otherScene = await Add(client, other.Id, "scene", otherAct.Id);
        var otherProjectBeat = await Add(client, other.Id, "beat", otherScene.Id);
        await AssertRefused(await Post(client, other.Id, new ProjectNodeRequest("speech", otherProjectBeat.Id)), "level");
        Assert.Equal(4, (await Tree(client, other.Id)).Levels.Count);
    }

    [Fact]
    public async Task A_kind_or_format_change_is_refused_while_saved_levels_exist()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlguard");
        var comic = await NewProject(client, universe.Id, ProjectKind.Comic, "manga");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film", "Guarded Film");
        await SaveLevels(_factory, comic.Id, ("chapter", false), ("page", false), ("panel", false));
        await SaveLevels(_factory, film.Id, ("act", false), ("scene", false), ("beat", false));

        await AssertLevelsConfigured(await PutProject(client, comic, comic.Kind, "graphic-novel"));
        await AssertLevelsConfigured(await PutProject(client, film, ProjectKind.Game, null));

        var comicNow = (await client.GetFromJsonAsync<ProjectDetail>($"/api/projects/{comic.Id}"))!;
        var filmNow = (await client.GetFromJsonAsync<ProjectDetail>($"/api/projects/{film.Id}"))!;
        Assert.Equal((ProjectKind.Comic, "manga"), (comicNow.Kind, comicNow.Format));
        Assert.Equal((ProjectKind.Film, "feature-film"), (filmNow.Kind, filmNow.Format));
        await PlotTestClient.WithDb(_factory, async db =>
            Assert.Equal(6, await db.Set<ProjectLevel>().CountAsync(level => level.ProjectId == comic.Id || level.ProjectId == film.Id)));

        // Unchanged kind and format: no check, the save goes through.
        Assert.True((await PutProject(client, comic, comic.Kind, "manga")).IsSuccessStatusCode);

        // Without saved rows the Comic fit check is today's: a fit passes, a misfit is project_structure_conflict.
        var plain = await NewProject(client, universe.Id, ProjectKind.Comic, "manga", "Plain Comic");
        var chapter = await Add(client, plain.Id, "chapter");
        await Add(client, plain.Id, "page", chapter.Id);
        var response = await PutProject(client, plain, plain.Kind, "graphic-novel");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        plain = (await response.Content.ReadFromJsonAsync<ProjectDetail>())!;
        await Add(client, plain.Id, "page");
        var misfit = await PutProject(client, plain, plain.Kind, "manga");
        Assert.Equal(HttpStatusCode.Conflict, misfit.StatusCode);
        Assert.Contains(ProjectLevels.StructureConflictCode, await misfit.Content.ReadAsStringAsync());
    }

    // ---------- helpers ----------

    internal static Task SaveLevels(LorEvolveApiFactory factory, Guid projectId, params (string Key, bool IsOptional)[] levels) =>
        PlotTestClient.WithDb(factory, async db =>
        {
            var now = DateTime.UtcNow;
            db.Set<ProjectLevel>().AddRange(levels.Select((level, order) => new ProjectLevel
            {
                Id = Guid.NewGuid(),
                ProjectId = projectId,
                Key = level.Key,
                SortOrder = order,
                IsOptional = level.IsOptional,
                CreatedAt = now,
                UpdatedAt = now,
            }));
            await db.SaveChangesAsync();
        });

    internal static async Task<ProjectDetail> NewProject(
        HttpClient client,
        Guid universeId,
        ProjectKind kind,
        string? format,
        string name = "Level Project")
    {
        var response = await client.PostAsJsonAsync(
            "/api/projects",
            new ProjectRequest(name, kind, ProjectLifecycle.Active, null, null, universeId, null, format));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProjectDetail>())!;
    }

    private static Task<HttpResponseMessage> PutProject(HttpClient client, ProjectDetail current, ProjectKind kind, string? format) =>
        client.PutAsJsonAsync(
            $"/api/projects/{current.Id}",
            new ProjectRequest(current.Name, kind, current.Lifecycle, current.Subtype, current.Summary, current.Universe!.Id, current.Version, format));

    private static Task<HttpResponseMessage> Post(HttpClient client, Guid projectId, ProjectNodeRequest request) =>
        client.PostAsJsonAsync($"/api/projects/{projectId}/structure", request);

    internal static async Task<ProjectNodeDetail> Add(HttpClient client, Guid projectId, string level, Guid? parentId = null)
    {
        var response = await Post(client, projectId, new ProjectNodeRequest(level, parentId));
        Assert.True(response.StatusCode == HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProjectNodeDetail>())!;
    }

    internal static async Task<ProjectStructureTree> Tree(HttpClient client, Guid projectId) =>
        (await client.GetFromJsonAsync<ProjectStructureTree>($"/api/projects/{projectId}/structure"))!;

    private static Task<HttpResponseMessage> MoveResponse(HttpClient client, Guid projectId, Guid nodeId, ProjectNodeMove move) =>
        client.PostAsJsonAsync($"/api/projects/{projectId}/structure/{nodeId}/move", move);

    private static async Task AssertRefused(HttpResponseMessage response, string field)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int)response.StatusCode}: {text}");
        Assert.Contains($"\"{field}\"", text);
    }

    private static async Task AssertLevelsConfigured(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"{(int)response.StatusCode}: {text}");
        Assert.Contains(ProjectLevels.LevelsConfiguredCode, text);
    }
}
