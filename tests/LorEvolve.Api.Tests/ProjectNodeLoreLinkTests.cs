using System.Net.Http.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelTests;
using static LorEvolve.Api.Tests.StoryStructureTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// A structure node's lore link (#665): set, read back with the entry's name, cleared by a save that sends none, refused
/// by field for another universe's or a trashed entry, named by nothing (and kept by a save) once its entry is trashed
/// or erased, scoped to
/// the node it was saved on, and refused on a Writing story's node.
/// </summary>
public sealed class ProjectNodeLoreLinkTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task A_panel_links_reads_the_name_and_clears()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "nodelore");
        var comic = await NewProject(client, universe.Id, ProjectKind.Comic, "one-shot");
        var page = await Add(client, comic.Id, "page");
        var panel = await Add(client, comic.Id, "panel", page.Id);
        var lore = await CreateEntity(client, universe.Id, "Alenna Vance");

        Assert.Null(panel.CanonEntityId);

        var linked = await Put(client, comic.Id, panel.Id, new ProjectNodeUpdate(null, null, "Close", panel.Version, CanonEntityId: lore));
        Assert.Equal((lore, "Alenna Vance"), (linked.CanonEntityId, linked.CanonEntityName));
        var read = await Get(client, comic.Id, panel.Id);
        Assert.Equal((lore, "Alenna Vance"), (read.CanonEntityId, read.CanonEntityName));

        // Accepted on any level: a page holds one as well.
        var pageLinked = await Put(client, comic.Id, page.Id, new ProjectNodeUpdate(null, null, null, page.Version, CanonEntityId: lore));
        Assert.Equal("Alenna Vance", pageLinked.CanonEntityName);

        var cleared = await Put(client, comic.Id, panel.Id, new ProjectNodeUpdate(null, null, "Close", linked.Version));
        Assert.Equal((null, null), (cleared.CanonEntityId, cleared.CanonEntityName));
        Assert.Null((await Get(client, comic.Id, panel.Id)).CanonEntityId);
    }

    [Fact]
    public async Task Another_universes_entry_and_a_trashed_entry_are_refused_and_a_trashed_link_names_nothing()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "nodelorerefuse");
        var comic = await NewProject(client, universe.Id, ProjectKind.Comic, "one-shot");
        var page = await Add(client, comic.Id, "page");
        var panel = await Add(client, comic.Id, "panel", page.Id);
        var elsewhere = await CreateEntity(client, (await CreateUniverse(client, "Elsewhere")).Id, "Stranger");
        var lore = await CreateEntity(client, universe.Id, "Alenna Vance");
        var gone = await CreateEntity(client, universe.Id, "Gone Soon");
        (await client.DeleteAsync($"/api/universes/{universe.Id}/entities/{gone}")).EnsureSuccessStatusCode();

        foreach (var refused in new[] { elsewhere, gone, Guid.NewGuid() })
        {
            var response = await client.PutAsJsonAsync(
                $"/api/projects/{comic.Id}/structure/{panel.Id}",
                new ProjectNodeUpdate(null, null, null, panel.Version, CanonEntityId: refused));
            await AssertRefused(response, "canonEntityId");
        }

        Assert.Equal(panel.Version, (await Get(client, comic.Id, panel.Id)).Version);

        // A link whose entry goes to the Trash, then is erased, keeps the id and names nothing.
        await Put(client, comic.Id, panel.Id, new ProjectNodeUpdate(null, null, null, panel.Version, CanonEntityId: lore));
        (await client.DeleteAsync($"/api/universes/{universe.Id}/entities/{lore}")).EnsureSuccessStatusCode();
        var trashed = await Get(client, comic.Id, panel.Id);
        Assert.Equal((lore, null), (trashed.CanonEntityId, trashed.CanonEntityName));

        // A save that keeps that link as it was still saves: only a changed link is checked.
        var kept = await Put(client, comic.Id, panel.Id, new ProjectNodeUpdate(null, null, "Still", trashed.Version, CanonEntityId: lore));
        Assert.Equal((lore, null), (kept.CanonEntityId, kept.CanonEntityName));

        await WithDb(_factory, async db =>
        {
            await db.Entities.IgnoreQueryFilters().Where(entity => entity.Id == lore).ExecuteDeleteAsync();
        });
        Assert.Null((await Get(client, comic.Id, panel.Id)).CanonEntityName);
    }

    [Fact]
    public async Task A_save_in_one_project_leaves_another_projects_nodes_and_a_story_node_takes_no_link()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "nodeloreisolated");
        var first = await NewProject(client, universe.Id, ProjectKind.Comic, "one-shot", "First");
        var second = await NewProject(client, universe.Id, ProjectKind.Comic, "one-shot", "Second");
        var firstPanel = await Add(client, first.Id, "panel", (await Add(client, first.Id, "page")).Id);
        var secondPanel = await Add(client, second.Id, "panel", (await Add(client, second.Id, "page")).Id);
        var lore = await CreateEntity(client, universe.Id, "Alenna Vance");

        await Put(client, first.Id, firstPanel.Id, new ProjectNodeUpdate(null, null, null, firstPanel.Version, CanonEntityId: lore));

        var untouched = await Get(client, second.Id, secondPanel.Id);
        Assert.Equal((null, secondPanel.Version), (untouched.CanonEntityId, untouched.Version));

        // A node of one project is not found through another project's route.
        var crossed = await client.PutAsJsonAsync(
            $"/api/projects/{second.Id}/structure/{firstPanel.Id}",
            new ProjectNodeUpdate(null, null, null, null));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, crossed.StatusCode);
        Assert.Equal(lore, (await Get(client, first.Id, firstPanel.Id)).CanonEntityId);

        var story = await CreateStory(client, universe.Id, "Lore Tale");
        await SaveCustom(client, story, "speech");
        var (_, beats) = await SceneWithBeats(client, universe.Id, story, "Hall", "Arrive");
        var said = await Node(client, story, "speech", beats[0], title: "Hello");
        var refused = await client.PutAsJsonAsync(
            $"/api/projects/{story}/structure/{said.Id}",
            new ProjectNodeUpdate("Hello", null, null, said.Version, CanonEntityId: lore));
        await AssertRefused(refused, "canonEntityId");
    }

    private static async Task<ProjectNodeDetail> Get(HttpClient client, Guid owner, Guid node) =>
        (await client.GetFromJsonAsync<ProjectNodeDetail>($"/api/projects/{owner}/structure/{node}"))!;

    private static async Task<ProjectNodeDetail> Put(HttpClient client, Guid owner, Guid node, ProjectNodeUpdate update)
    {
        var response = await client.PutAsJsonAsync($"/api/projects/{owner}/structure/{node}", update);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ProjectNodeDetail>())!;
    }
}
