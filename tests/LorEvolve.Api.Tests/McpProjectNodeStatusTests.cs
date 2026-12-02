using System.Net.Http.Json;
using System.Text.Json;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Mcp;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using static LorEvolve.Api.Tests.McpTestClient;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>A structure node's own status (#598) in the MCP reads: get_project_structure and get_story's custom nodes;
/// and a project node's lore link (#665) in get_project_structure.</summary>
public sealed class McpProjectNodeStatusTests(McpProjectEntityFixture fixture) : IClassFixture<McpProjectEntityFixture>
{
    private LorEvolveApiFactory Api => fixture.Api;

    private SharedWorld W => fixture.World;

    [Fact]
    public async Task A_project_structure_node_reads_its_own_status()
    {
        var film = await McpProjectEntityFixture.PostJson<ProjectDetail>(
            W.Owner,
            "/api/projects",
            new ProjectRequest("Status Acts", ProjectKind.Film, ProjectLifecycle.Active, null, null, W.U, null, "feature-film"));
        var act = await McpProjectEntityFixture.PostJson<ProjectNodeDetail>(
            W.Owner, $"/api/projects/{film.Id}/structure", new ProjectNodeRequest("act", Title: "Act One"));
        var scene = await McpProjectEntityFixture.PostJson<ProjectNodeDetail>(
            W.Owner, $"/api/projects/{film.Id}/structure", new ProjectNodeRequest("scene", act.Id, "Arrival"));
        await SetStatus(film.Id, act, CanonStatus.Canon);

        await using var client = await SdkClient(Api, W.U, fixture.Viewer.AccessToken);
        var structure = await Call(client, LorEvolveMcpProjectEntityTools.StructureTool, new() { ["projectId"] = film.Id.ToString() });

        var statuses = structure.GetProperty("nodes").EnumerateArray()
            .ToDictionary(node => node.GetProperty("id").GetGuid(), node => node.GetProperty("canonStatus").GetString());
        Assert.Equal("Canon", statuses[act.Id]);
        Assert.Equal("Draft", statuses[scene.Id]);
    }

    [Fact]
    public async Task A_project_structure_node_shows_its_lore_link()
    {
        var comic = await McpProjectEntityFixture.PostJson<ProjectDetail>(
            W.Owner,
            "/api/projects",
            new ProjectRequest("Lore Panels", ProjectKind.Comic, ProjectLifecycle.Active, null, null, W.U, null, "one-shot"));
        var page = await McpProjectEntityFixture.PostJson<ProjectNodeDetail>(
            W.Owner, $"/api/projects/{comic.Id}/structure", new ProjectNodeRequest("page", Title: "One"));
        var panel = await McpProjectEntityFixture.PostJson<ProjectNodeDetail>(
            W.Owner, $"/api/projects/{comic.Id}/structure", new ProjectNodeRequest("panel", page.Id, "Close"));
        var lore = await CreateEntity(W.Owner, W.U, "Panel Lore Hero");
        var response = await W.Owner.PutAsJsonAsync(
            $"/api/projects/{comic.Id}/structure/{panel.Id}",
            new ProjectNodeUpdate(panel.Title, null, null, panel.Version, CanonEntityId: lore));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());

        await using var client = await SdkClient(Api, W.U, fixture.Viewer.AccessToken);
        var structure = await Call(client, LorEvolveMcpProjectEntityTools.StructureTool, new() { ["projectId"] = comic.Id.ToString() });

        var links = structure.GetProperty("nodes").EnumerateArray()
            .ToDictionary(
                node => node.GetProperty("id").GetGuid(),
                node => node.TryGetProperty("canonEntityId", out var id) && id.ValueKind == JsonValueKind.String ? id.GetGuid() : (Guid?)null);
        Assert.Equal(lore, links[panel.Id]);
        Assert.Null(links[page.Id]);
    }

    [Fact]
    public async Task A_story_custom_node_reads_its_own_status()
    {
        var story = await CreateStory(W.Owner, W.U, "Status Tale");
        await StoryStructureTestClient.SaveCustom(W.Owner, story, "speech");
        var (_, beats) = await StoryStructureTestClient.SceneWithBeats(W.Owner, W.U, story, "Hall", "One", "Two");
        var idea = await StoryStructureTestClient.Node(W.Owner, story, "speech", beats[0], title: "Greeting");
        var draft = await StoryStructureTestClient.Node(W.Owner, story, "speech", beats[1], title: "Farewell");
        await SetStatus(story, idea, CanonStatus.Idea);

        await using var client = await SdkClient(Api, W.U, fixture.Viewer.AccessToken);
        var read = await Call(client, "get_story", new() { ["storyId"] = story.ToString() });

        var statuses = read.GetProperty("nodes").EnumerateArray()
            .ToDictionary(node => node.GetProperty("id").GetGuid(), node => node.GetProperty("canonStatus").GetString());
        Assert.Equal("Idea", statuses[idea.Id]);
        Assert.Equal("Draft", statuses[draft.Id]);
    }

    private async Task SetStatus(Guid owner, ProjectNodeDetail node, CanonStatus status)
    {
        var response = await W.Owner.PutAsJsonAsync(
            $"/api/projects/{owner}/structure/{node.Id}",
            new ProjectNodeUpdate(node.Title, node.Summary, node.Body, node.Version, CanonStatus: status));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> Call(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var result = await client.CallToolAsync(tool, arguments);
        Assert.False(result.IsError ?? false, Text(result));
        using var json = JsonDocument.Parse(Text(result));
        return json.RootElement.Clone();
    }

    private static string Text(CallToolResult result) => result.Content.OfType<TextContentBlock>().Last().Text;
}
