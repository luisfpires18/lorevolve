using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.Projects;
using static LorEvolve.Api.Tests.CollaborationTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Select all must only name what the caller may act on (LOREX-139): the three ids routes ask the capability their bulk
/// action asks. The owner and an Editor may Manage Trash; a Reviewer and a Viewer may not; a stranger is told nothing exists.
/// </summary>
public sealed class SelectionAccessTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task Lore_ids_and_trash_keys_need_Manage_Trash()
    {
        var w = await NewSharedWorld(_factory, "selaccess");

        foreach (var path in new[] { $"/api/universes/{w.U}/entities/ids", $"/api/universes/{w.U}/trash/keys" })
        {
            await Ok(w.Owner.GetAsync(path));
            await Ok(w.Editor.GetAsync(path));
            await AssertDenied(await w.Reviewer.GetAsync(path), $"reviewer {path}");
            await AssertDenied(await w.Viewer.GetAsync(path), $"viewer {path}");
            await AssertHidden(await w.Outsider.GetAsync(path), $"outsider {path}");
        }
    }

    [Fact]
    public async Task Project_ids_need_the_projects_write_access_and_Manage_Trash()
    {
        var w = await NewSharedWorld(_factory, "selproject");
        var created = await w.Owner.PostAsJsonAsync(
            "/api/projects",
            new ProjectRequest("Board", ProjectKind.Game, ProjectLifecycle.Active, null, null, w.U, null, null));
        created.EnsureSuccessStatusCode();
        var project = (await created.Content.ReadFromJsonAsync<ProjectDetail>())!;
        var path = $"/api/projects/{project.Id}/entities/ids";

        await Ok(w.Owner.GetAsync(path));
        await Ok(w.Editor.GetAsync(path));
        await AssertDenied(await w.Reviewer.GetAsync(path), "reviewer");
        await AssertDenied(await w.Viewer.GetAsync(path), "viewer");
        await AssertHidden(await w.Outsider.GetAsync(path), "outsider");
        Assert.Equal(HttpStatusCode.NotFound, (await w.Owner.GetAsync($"/api/projects/{Guid.NewGuid()}/entities/ids")).StatusCode);
    }
}
