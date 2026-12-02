using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelTests;

namespace LorEvolve.Api.Tests;

/// <summary>
/// The levels API (#615): read, rename, reorder, add and remove, restore defaults, the version token, and a Writing
/// story's read-only defaults. Validation, stranding and isolation are in <see cref="ProjectLevelGuardTests"/>.
/// </summary>
public sealed class ProjectLevelEndpointTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task A_film_on_defaults_reads_its_four_levels_with_derived_ids_and_a_version()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlread");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");

        var levels = await Levels(client, film.Id);

        Assert.Equal(["act", "sequence", "scene", "beat"], levels.Levels.Select(level => level.Key));
        Assert.Equal([false, true, false, false], levels.Levels.Select(level => level.IsOptional));
        Assert.Equal(levels.Levels.Select(level => ProjectLevels.DefaultId(film.Id, level.Key)), levels.Levels.Select(level => level.Id));
        Assert.True(levels.IsDefault);
        Assert.True(levels.IsEditable);
        Assert.Matches("^[0-9a-f]{16}$", levels.Version);
    }

    [Fact]
    public async Task A_rename_keeps_ids_keys_and_nodes_and_a_saved_default_list_keeps_its_version()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlrename");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var act = await Add(client, film.Id, "act");
        var sequence = await Add(client, film.Id, "sequence", act.Id);
        var before = await Levels(client, film.Id);

        // Saving the defaults unchanged stores them with their derived ids: same content, same version.
        var same = await Saved(await PutLevels(client, film.Id, before.Version, [.. before.Levels.Select(Keep)]));
        Assert.Equal(before.Version, same.Version);
        Assert.False(same.IsDefault);

        var renamed = await Saved(await PutLevels(client, film.Id, same.Version,
            [.. same.Levels.Select(level => level.Key == "sequence" ? Keep(level) with { Label = "  Movement  " } : Keep(level))]));

        Assert.Equal(before.Levels.Select(level => (level.Id, level.Key)), renamed.Levels.Select(level => (level.Id, level.Key)));
        Assert.Equal("Movement", renamed.Levels[1].Label);
        Assert.NotEqual(same.Version, renamed.Version);
        var tree = await Tree(client, film.Id);
        Assert.Equal("Movement", tree.Levels.Single(level => level.Key == "sequence").Label);
        Assert.Equal("sequence", tree.Nodes.Single(node => node.Id == sequence.Id).Level);
        AssertSame(renamed, await Levels(client, film.Id));
    }

    [Fact]
    public async Task Reordering_empty_levels_moves_the_root()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlorder");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var levels = await Levels(client, film.Id);
        var byKey = levels.Levels.ToDictionary(level => level.Key);

        var saved = await Saved(await PutLevels(client, film.Id, levels.Version,
            Keep(byKey["scene"]), Keep(byKey["act"]), Keep(byKey["sequence"]), Keep(byKey["beat"])));

        Assert.Equal(["scene", "act", "sequence", "beat"], saved.Levels.Select(level => level.Key));
        Assert.Equal(["scene"], (await Tree(client, film.Id)).Roots);
        await Add(client, film.Id, "scene");
        await AssertRefused(await Post(client, film.Id, new ProjectNodeRequest("act")), "level");
    }

    [Fact]
    public async Task Removing_an_empty_top_level_and_adding_a_custom_level_reshape_node_create()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvladd");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var levels = await Levels(client, film.Id);

        var saved = await Saved(await PutLevels(client, film.Id, levels.Version,
            [.. levels.Levels.Skip(1).Select(Keep), new ProjectLevelInput(null, "speech", "Speech", false)]));

        var speechLevel = saved.Levels.Single(level => level.Key == "speech");
        Assert.DoesNotContain(levels.Levels, level => level.Id == speechLevel.Id);
        await PlotTestClient.WithDb(_factory, async db =>
            Assert.Equal(speechLevel.Id, await db.Set<ProjectLevel>().Where(level => level.ProjectId == film.Id && level.Key == "speech").Select(level => level.Id).SingleAsync()));

        // The next level is the root now; the custom level sits under a beat through the ordinary node route.
        var sequence = await Add(client, film.Id, "sequence");
        var scene = await Add(client, film.Id, "scene");
        var beat = await Add(client, film.Id, "beat", scene.Id);
        await Add(client, film.Id, "speech", beat.Id);
        await AssertRefused(await Post(client, film.Id, new ProjectNodeRequest("speech", scene.Id)), "level");
        await AssertRefused(await Post(client, film.Id, new ProjectNodeRequest("act")), "level");
        Assert.Equal("sequence", sequence.Level);
    }

    [Fact]
    public async Task A_stale_version_is_refused_with_the_current_one_and_a_missing_one_is_a_400()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlversion");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var levels = await Levels(client, film.Id);
        var renamed = await Saved(await PutLevels(client, film.Id, levels.Version,
            [.. levels.Levels.Select(level => Keep(level) with { Label = $"{level.Key} label" })]));

        var stale = await PutLevels(client, film.Id, levels.Version, [.. levels.Levels.Select(Keep)]);
        var problem = await Conflict(stale, ProjectLevels.LevelsChangedCode);
        Assert.Equal(renamed.Version, problem.GetProperty("currentVersion").GetString());
        await Conflict(await Restore(client, film.Id, levels.Version), ProjectLevels.LevelsChangedCode);

        await AssertRefused(await PutLevels(client, film.Id, null, [.. levels.Levels.Select(Keep)]), "expectedVersion");
        await AssertRefused(await client.DeleteAsync($"/api/projects/{film.Id}/levels"), "expectedVersion");
        AssertSame(renamed, await Levels(client, film.Id));
    }

    [Fact]
    public async Task Restoring_defaults_clears_saved_rows_unless_a_custom_level_holds_nodes()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlrestore");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var defaults = await Levels(client, film.Id);
        var saved = await Saved(await PutLevels(client, film.Id, defaults.Version,
            [.. defaults.Levels.Select(Keep), new ProjectLevelInput(null, "speech", "Speech", false)]));
        var act = await Add(client, film.Id, "act");
        var scene = await Add(client, film.Id, "scene", act.Id);
        var beat = await Add(client, film.Id, "beat", scene.Id);
        var speech = await Add(client, film.Id, "speech", beat.Id);

        var refused = await Conflict(await Restore(client, film.Id, saved.Version), ProjectLevels.StructureConflictCode);
        Assert.Equal(1, refused.GetProperty("affectedNodes").GetInt32());
        AssertSame(saved, await Levels(client, film.Id));

        Assert.True((await client.DeleteAsync($"/api/projects/{film.Id}/structure/{speech.Id}")).IsSuccessStatusCode);
        var restored = await Saved(await Restore(client, film.Id, saved.Version));

        Assert.True(restored.IsDefault);
        Assert.Equal(defaults.Levels.Select(level => level.Id), restored.Levels.Select(level => level.Id));
        Assert.Equal(defaults.Version, restored.Version);
        await PlotTestClient.WithDb(_factory, async db =>
            Assert.False(await db.Set<ProjectLevel>().AnyAsync(level => level.ProjectId == film.Id)));

        // Restoring a project already on its defaults is a no-op 200.
        AssertSame(restored, await Saved(await Restore(client, film.Id, restored.Version)));
    }

    [Fact]
    public async Task A_writing_story_reads_its_defaults_and_saves_them_with_the_same_ids()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlstory");
        var story = await CreateStory(client, universe.Id, "Levels Tale");
        var outsider = await SignedIn(_factory, "user-lvlstory-out");

        var levels = await Levels(client, story);

        Assert.Equal(["arc", "chapter", "scene", "beat"], levels.Levels.Select(level => level.Key));
        Assert.Equal([true, true, false, false], levels.Levels.Select(level => level.IsOptional));
        Assert.Equal(levels.Levels.Select(level => ProjectLevels.DefaultId(story, level.Key)), levels.Levels.Select(level => level.Id));
        Assert.Equal(story, levels.ProjectId);
        Assert.True(levels.IsDefault);
        Assert.True(levels.IsEditable);

        var saved = await Saved(await PutLevels(client, story, levels.Version, [.. levels.Levels.Select(Keep)]));
        Assert.Equal(levels.Levels, saved.Levels);
        Assert.False(saved.IsDefault);
        AssertSame(levels, await Saved(await Restore(client, story, saved.Version)));
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync($"/api/projects/{story}/levels")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PutLevels(outsider, story, levels.Version, [.. levels.Levels.Select(Keep)])).StatusCode);
    }

    // ---------- helpers ----------

    internal static async Task<ProjectLevelsResponse> Levels(HttpClient client, Guid projectId) =>
        (await client.GetFromJsonAsync<ProjectLevelsResponse>($"/api/projects/{projectId}/levels"))!;

    internal static Task<HttpResponseMessage> PutLevels(HttpClient client, Guid projectId, string? version, params ProjectLevelInput[] levels) =>
        client.PutAsJsonAsync($"/api/projects/{projectId}/levels", new ProjectLevelsRequest(levels, version));

    internal static Task<HttpResponseMessage> Restore(HttpClient client, Guid projectId, string version) =>
        client.DeleteAsync($"/api/projects/{projectId}/levels?expectedVersion={version}");

    /// <summary>A level sent back as it was read.</summary>
    internal static ProjectLevelInput Keep(ProjectLevelSummary level) => new(level.Id, level.Key, level.Label, level.IsOptional);

    internal static async Task<ProjectLevelsResponse> Saved(HttpResponseMessage response)
    {
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<ProjectLevelsResponse>())!;
    }

    internal static void AssertSame(ProjectLevelsResponse expected, ProjectLevelsResponse actual)
    {
        Assert.Equal(expected.Levels, actual.Levels);
        Assert.Equal((expected.ProjectId, expected.Version, expected.IsDefault, expected.IsEditable), (actual.ProjectId, actual.Version, actual.IsDefault, actual.IsEditable));
    }

    internal static async Task<JsonElement> Conflict(HttpResponseMessage response, string code)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"{(int)response.StatusCode}: {text}");
        var problem = JsonDocument.Parse(text).RootElement.Clone();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }
}
