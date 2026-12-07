using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;
using static LorEvolve.Api.Tests.ProjectLevelTests;

namespace LorEvolve.Api.Tests;

/// <summary>
/// A project's kind or format change and its saved levels (#615, ADR 0074 amended): a metadata save leaves them alone;
/// a kind or format change resets them to the new defaults when every node fits, and is refused with counts when not.
/// Without saved levels the Comic fit check is #294's.
/// </summary>
public sealed class ProjectLevelFormatChangeTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task A_name_or_summary_save_keeps_saved_levels()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlmeta");
        var film = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film");
        var levels = await Levels(client, film.Id);
        var saved = await Saved(await PutLevels(client, film.Id, levels.Version, [.. levels.Levels.Select(level => Keep(level) with { Label = "Named" })]));

        var response = await client.PutAsJsonAsync(
            $"/api/projects/{film.Id}",
            new ProjectRequest("Renamed Film", film.Kind, film.Lifecycle, film.Subtype, "A summary", film.Universe!.Id, film.Version, film.Format));

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        AssertSame(saved, await Levels(client, film.Id));
    }

    [Fact]
    public async Task A_format_change_resets_saved_levels_when_every_node_fits_the_new_defaults()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlformat");
        var comic = await NewProject(client, universe.Id, ProjectKind.Comic, "manga");
        await SaveLevels(_factory, comic.Id, ("chapter", false), ("page", false), ("panel", false), ("balloon", false));
        var chapter = await Add(client, comic.Id, "chapter");
        var page = await Add(client, comic.Id, "page", chapter.Id);
        var panel = await Add(client, comic.Id, "panel", page.Id);
        var balloon = await Add(client, comic.Id, "balloon", panel.Id);

        // The balloon has no place in the graphic-novel defaults: refused with counts, nothing changes.
        var misfit = await Conflict(await PutProject(client, comic, comic.Kind, "graphic-novel"), ProjectLevels.StructureConflictCode);
        Assert.Equal(1, misfit.GetProperty("affectedNodes").GetInt32());
        Assert.Equal("manga", (await client.GetFromJsonAsync<ProjectDetail>($"/api/projects/{comic.Id}"))!.Format);
        await AssertSavedCount(comic.Id, 4);

        Assert.True((await client.DeleteAsync($"/api/projects/{comic.Id}/structure/{balloon.Id}")).IsSuccessStatusCode);

        // chapter > page > panel fits graphic-novel's defaults (chapter optional): the change goes and the rows go.
        var moved = await PutProject(client, comic, comic.Kind, "graphic-novel");
        Assert.True(moved.IsSuccessStatusCode, await moved.Content.ReadAsStringAsync());
        await AssertSavedCount(comic.Id, 0);
        var levels = await Levels(client, comic.Id);
        Assert.True(levels.IsDefault);
        Assert.Equal(ProjectStructures.DefaultLevels("graphic-novel")!.Select(level => level.Key), levels.Levels.Select(level => level.Key));

        // Without saved rows the Comic fit check is today's: a root page does not fit manga.
        await Add(client, comic.Id, "page");
        var current = (await client.GetFromJsonAsync<ProjectDetail>($"/api/projects/{comic.Id}"))!;
        await Conflict(await PutProject(client, current, current.Kind, "manga"), ProjectLevels.StructureConflictCode);
    }

    [Fact]
    public async Task A_kind_change_to_one_without_a_structure_clears_saved_levels_only_with_no_nodes()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlkind");
        var empty = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film", "Empty Film");
        var full = await NewProject(client, universe.Id, ProjectKind.Film, "feature-film", "Full Film");
        await SaveLevels(_factory, empty.Id, ("act", false), ("scene", false), ("beat", false));
        await SaveLevels(_factory, full.Id, ("act", false), ("scene", false), ("beat", false));
        var act = await Add(client, full.Id, "act");
        await Add(client, full.Id, "scene", act.Id);

        var refused = await Conflict(await PutProject(client, full, ProjectKind.Game, null), ProjectLevels.StructureConflictCode);
        Assert.Equal(2, refused.GetProperty("affectedNodes").GetInt32());
        Assert.Equal(ProjectKind.Film, (await client.GetFromJsonAsync<ProjectDetail>($"/api/projects/{full.Id}"))!.Kind);
        await AssertSavedCount(full.Id, 3);

        var response = await PutProject(client, empty, ProjectKind.Game, null);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        await AssertSavedCount(empty.Id, 0);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/projects/{empty.Id}/levels")).StatusCode);
    }

    [Fact]
    public async Task A_comic_without_a_format_is_checked_against_its_chapter_defaults()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "lvlnoformat");
        var comic = await NewProject(client, universe.Id, ProjectKind.Comic, null);
        await Add(client, comic.Id, "chapter");

        // A root chapter has no place in western-comic (issues), and one in manga.
        await Conflict(await PutProject(client, comic, comic.Kind, "western-comic"), ProjectLevels.StructureConflictCode);
        var manga = await PutProject(client, comic, comic.Kind, "manga");
        Assert.True(manga.IsSuccessStatusCode, await manga.Content.ReadAsStringAsync());

        var current = (await client.GetFromJsonAsync<ProjectDetail>($"/api/projects/{comic.Id}"))!;
        var back = await PutProject(client, current, current.Kind, null);
        Assert.True(back.IsSuccessStatusCode, await back.Content.ReadAsStringAsync());
    }

    private Task AssertSavedCount(Guid projectId, int count) =>
        PlotTestClient.WithDb(_factory, async db =>
            Assert.Equal(count, await db.Set<ProjectLevel>().CountAsync(level => level.ProjectId == projectId)));
}
