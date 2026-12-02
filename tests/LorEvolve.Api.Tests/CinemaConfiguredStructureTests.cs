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
/// A Film or Series, with and without a format (#600 C1): a renamed level keeps its nodes, a custom level takes nodes
/// only under a valid parent, status Idea and Canon holds on a built-in and on a custom level, and neither a second
/// project of the same owner nor another user's project changes.
/// </summary>
public sealed class CinemaConfiguredStructureTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Theory]
    [InlineData(ProjectKind.Film, null)]
    [InlineData(ProjectKind.Film, "short-film")]
    [InlineData(ProjectKind.Series, null)]
    [InlineData(ProjectKind.Series, "tv-show")]
    public async Task Renamed_and_custom_levels_hold_nodes_and_status_and_touch_no_other_project(ProjectKind kind, string? format)
    {
        var (client, universe) = await SignedInWithUniverse(_factory, $"cineconf{kind}{format}".ToLowerInvariant());
        var project = await NewProject(client, universe.Id, kind, format);
        var second = await NewProject(client, universe.Id, kind, format, "Second Project");
        var (stranger, strangerUniverse) = await SignedInWithUniverse(_factory, $"cineother{kind}{format}".ToLowerInvariant());
        var theirs = await NewProject(stranger, strangerUniverse.Id, kind, format, "Their Project");

        // One node per required built-in level, top down.
        var defaults = await Levels(client, project.Id);
        var chain = new List<ProjectNodeDetail>();
        foreach (var level in defaults.Levels.Where(level => !level.IsOptional))
        {
            chain.Add(await Add(client, project.Id, level.Key, chain.LastOrDefault()?.Id));
        }

        // Rename the top level and add a custom level under the last one.
        var top = defaults.Levels[0];
        var saved = await Saved(await PutLevels(
            client,
            project.Id,
            defaults.Version,
            [.. defaults.Levels.Select(level => level.Id == top.Id ? Keep(level) with { Label = "Part" } : Keep(level)),
                new ProjectLevelInput(null, "moment", "Moment", false)]));
        Assert.False(saved.IsDefault);
        Assert.Equal("Part", saved.Levels[0].Label);
        Assert.Equal(top.Id, saved.Levels[0].Id);

        var tree = await Tree(client, project.Id);
        Assert.Equal(chain.Select(node => (node.Id, node.Level)).Order(), tree.Nodes.Select(node => (node.Id, node.Level)).Order());

        var moment = await Add(client, project.Id, "moment", chain[^1].Id);
        await AssertRefused(await Post(client, project.Id, new ProjectNodeRequest("moment")), "level");
        await AssertRefused(await Post(client, project.Id, new ProjectNodeRequest("moment", chain[0].Id)), "level");

        foreach (var status in new[] { CanonStatus.Idea, CanonStatus.Canon })
        {
            foreach (var node in new[] { chain[0], moment })
            {
                await SetStatus(client, project.Id, node.Id, status);
            }

            var read = await Tree(client, project.Id);
            Assert.Equal(status, read.Nodes.Single(node => node.Id == chain[0].Id).CanonStatus);
            Assert.Equal(status, read.Nodes.Single(node => node.Id == moment.Id).CanonStatus);
        }

        Assert.Equal(format, (await client.GetFromJsonAsync<ProjectDetail>($"/api/projects/{project.Id}"))!.Format);

        // The owner's second project and another user's project keep their defaults and hold nothing.
        foreach (var (owner, other) in new[] { (client, second), (stranger, theirs) })
        {
            var levels = await Levels(owner, other.Id);
            Assert.True(levels.IsDefault);
            Assert.Equal(defaults.Levels.Select(level => (level.Key, level.Label)), levels.Levels.Select(level => (level.Key, level.Label)));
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
