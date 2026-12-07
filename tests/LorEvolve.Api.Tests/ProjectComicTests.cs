using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// A comic project (#147, #666): its templates are three forms chosen by the subtype, and its structure is nodes, so the
/// season, episode, page and panel routes do not exist for it.
/// </summary>
public sealed class ProjectComicTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task A_comic_has_no_seasons_episodes_pages_or_panels_route()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "comicnoroutes");
        var comic = await NewComic(client, universe.Id, null);
        var seasons = $"/api/projects/{comic.Id}/seasons";
        var chapter = $"{seasons}/{Guid.NewGuid()}/episodes/{Guid.NewGuid()}";

        foreach (var path in new[] { seasons, chapter, $"{chapter}/pages", $"{chapter}/pages/{Guid.NewGuid()}/panels" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        }

        var added = await client.PostAsJsonAsync(seasons, new ProjectSeasonRequest("Volume one", null));
        Assert.Equal(HttpStatusCode.NotFound, added.StatusCode);
    }

    [Fact]
    public async Task A_comic_without_a_format_reads_its_tree_and_levels()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "comicnoformat");
        var comic = await NewComic(client, universe.Id, null);

        var tree = await client.GetFromJsonAsync<ProjectStructureTree>($"/api/projects/{comic.Id}/structure");
        var levels = await client.GetFromJsonAsync<ProjectLevelsResponse>($"/api/projects/{comic.Id}/levels");

        Assert.Empty(tree!.Nodes);
        Assert.Equal(["chapter", "page", "panel"], tree.Levels.Select(level => level.Key));
        Assert.Equal(["chapter", "page", "panel"], levels!.Levels.Select(level => level.Key));
        Assert.True(levels.IsDefault);
    }

    [Fact]
    public async Task Comic_manga_and_webtoon_are_three_templates_chosen_by_the_subtype()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "comictemplates");

        var plain = await NewComic(client, universe.Id, subtype: null);
        var manga = await NewComic(client, universe.Id, subtype: "manga");
        var webtoon = await NewComic(client, universe.Id, subtype: "  WEBTOON  ");
        var novel = await NewComic(client, universe.Id, subtype: "graphic novel");

        Assert.Equal("Comic", (await Template(client, plain.Id)).Name);
        Assert.Equal("Manga", (await Template(client, manga.Id)).Name);

        // Matched loosely and trimmed, because the subtype is free text an author typed.
        Assert.Equal("Webtoon", (await Template(client, webtoon.Id)).Name);

        // Anything unrecognised starts somewhere rather than nowhere.
        Assert.Equal("Comic", (await Template(client, novel.Id)).Name);

        // The published unit is the form's own word, and a manga's character carries a first appearance.
        Assert.Equal(["Character", "Location", "Issue"], (await Template(client, plain.Id)).Types);
        Assert.Equal(["Character", "Location", "Chapter"], (await Template(client, manga.Id)).Types);
        Assert.Equal(["Character", "Location", "Episode"], (await Template(client, webtoon.Id)).Types);

        var applied = await Apply(client, manga.Id);
        var character = applied.First(type => type.Name == "Character");
        Assert.Contains("First appears in", character.Fields.Select(field => field.Name));

        // And they are ordinary types once written: renamed, deleted, added to.
        var renamed = await Put<ProjectEntityTypeResponse>(
            client,
            $"/api/projects/{manga.Id}/entity-types/{character.Id}",
            new ProjectEntityTypeRequest("Cast member", null, null, null));

        Assert.Equal("Cast member", renamed.Name);
    }

    private static async Task<ProjectDetail> NewComic(HttpClient client, Guid universeId, string? subtype)
    {
        var response = await client.PostAsJsonAsync(
            "/api/projects",
            new ProjectRequest("Low Tide", ProjectKind.Comic, ProjectLifecycle.Active, subtype, null, universeId, null));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectDetail>())!;
    }


    private static async Task<ProjectTemplateResponse> Template(HttpClient client, Guid projectId) =>
        (await client.GetFromJsonAsync<ProjectTemplateResponse>($"/api/projects/{projectId}/template"))!;

    private static async Task<List<ProjectEntityTypeResponse>> Apply(HttpClient client, Guid projectId)
    {
        var response = await client.PostAsync($"/api/projects/{projectId}/template", null);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<List<ProjectEntityTypeResponse>>())!;
    }

    private static async Task<ProjectEntityTypeResponse> NewType(HttpClient client, Guid projectId, string name)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/entity-types",
            new ProjectEntityTypeRequest(name, null, null, null));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectEntityTypeResponse>())!;
    }

    private static async Task<Guid> NewProjectEntry(HttpClient client, Guid projectId, Guid typeId, string name)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/projects/{projectId}/entities",
            new ProjectEntityRequest(typeId, name, null));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<EntityDetail>())!.Id;
    }

    private static async Task Post(HttpClient client, string path, object request) =>
        (await client.PostAsJsonAsync(path, request)).EnsureSuccessStatusCode();

    private static async Task Delete(HttpClient client, string path) =>
        (await client.DeleteAsync(path)).EnsureSuccessStatusCode();

    private static async Task<T> Put<T>(HttpClient client, string path, object request)
    {
        var response = await client.PutAsJsonAsync(path, request);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }
}
