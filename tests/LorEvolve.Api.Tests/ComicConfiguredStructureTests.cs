using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;
using static LorEvolve.Api.Tests.ProjectLevelTests;

namespace LorEvolve.Api.Tests;

/// <summary>
/// A Comic's configured structure (#668): every format keeps its default levels, a custom level between Issue and Page
/// takes nodes only under a valid parent, status Idea and Canon holds on a built-in and on a custom level, and neither
/// a second Comic of the same owner nor another user's Comic changes.
/// </summary>
public sealed class ComicConfiguredStructureTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Theory]
    [InlineData("western-comic", "issue", "issue>page page>panel panel>")]
    [InlineData("manga", "chapter", "chapter>page page>panel panel>")]
    [InlineData("graphic-novel", "chapter,page", "chapter>page page>panel panel>")]
    [InlineData("one-shot", "page", "page>panel panel>")]
    [InlineData("webcomic", "episode", "episode>page page>panel panel>")]
    [InlineData(null, "chapter", "chapter>page page>panel panel>")]
    public async Task A_new_Comic_of_each_format_has_its_default_levels(string? format, string roots, string children)
    {
        var (client, universe) = await SignedInWithUniverse(_factory, $"comicdef{format}".Replace("-", ""));
        var project = await NewProject(client, universe.Id, ProjectKind.Comic, format);

        Assert.True((await Levels(client, project.Id)).IsDefault);
        var tree = await Tree(client, project.Id);
        Assert.Equal(roots.Split(','), tree.Roots);
        Assert.Equal(
            children,
            string.Join(' ', tree.Children
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}>{string.Join(',', pair.Value)}")));
    }

    [Fact]
    public async Task A_custom_level_holds_nodes_and_status_and_touches_no_other_Comic()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "comicconf");
        var project = await NewProject(client, universe.Id, ProjectKind.Comic, "western-comic");
        var second = await NewProject(client, universe.Id, ProjectKind.Comic, "western-comic", "Second Comic");
        var (stranger, strangerUniverse) = await SignedInWithUniverse(_factory, "comicother");
        var theirs = await NewProject(stranger, strangerUniverse.Id, ProjectKind.Comic, "western-comic", "Their Comic");

        var defaults = await Levels(client, project.Id);
        var saved = await Saved(await PutLevels(
            client,
            project.Id,
            defaults.Version,
            Keep(defaults.Levels[0]),
            new ProjectLevelInput(null, "spread", "Spread", true),
            Keep(defaults.Levels[1]),
            Keep(defaults.Levels[2])));
        Assert.False(saved.IsDefault);

        var shape = await Tree(client, project.Id);
        Assert.Equal(["spread", "page"], shape.Children["issue"]);
        Assert.Equal(["page"], shape.Children["spread"]);

        var issue = await Add(client, project.Id, "issue");
        var spread = await Add(client, project.Id, "spread", issue.Id);
        var page = await Add(client, project.Id, "page", spread.Id);
        await Add(client, project.Id, "page", issue.Id);
        await AssertRefused(await Post(client, project.Id, new ProjectNodeRequest("spread")), "level");
        await AssertRefused(await Post(client, project.Id, new ProjectNodeRequest("spread", page.Id)), "level");

        foreach (var status in new[] { CanonStatus.Idea, CanonStatus.Canon })
        {
            await SetStatus(client, project.Id, page.Id, status);
            await SetStatus(client, project.Id, spread.Id, status);

            var read = await Tree(client, project.Id);
            Assert.Equal(status, read.Nodes.Single(node => node.Id == page.Id).CanonStatus);
            Assert.Equal(status, read.Nodes.Single(node => node.Id == spread.Id).CanonStatus);
            Assert.Equal(CanonStatus.Draft, read.Nodes.Single(node => node.Id == issue.Id).CanonStatus);
        }

        // The owner's second Comic and another user's Comic keep their defaults and hold nothing.
        foreach (var (owner, other) in new[] { (client, second), (stranger, theirs) })
        {
            var levels = await Levels(owner, other.Id);
            Assert.True(levels.IsDefault);
            Assert.Equal(["issue", "page", "panel"], levels.Levels.Select(level => level.Key));
            Assert.Empty((await Tree(owner, other.Id)).Nodes);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"/api/projects/{project.Id}/levels")).StatusCode);
    }

    private static async Task SetStatus(HttpClient client, Guid projectId, Guid nodeId, CanonStatus status)
    {
        var node = (await client.GetFromJsonAsync<ProjectNodeDetail>($"/api/projects/{projectId}/structure/{nodeId}"))!;
        var response = await client.PutAsJsonAsync(
            $"/api/projects/{projectId}/structure/{nodeId}",
            new ProjectNodeUpdate(node.Title, node.Summary, node.Body, node.Version, CanonStatus: status));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }
}
