using System.Text.Json;
using LorEvolve.Api.Features.Mcp;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using static LorEvolve.Api.Tests.McpTestClient;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;

namespace LorEvolve.Api.Tests;

/// <summary>The MCP structure reads show an author's own level names, on a Series, a Comic and a story (#689).</summary>
public sealed class McpConfiguredLevelTests(McpProjectEntityFixture fixture) : IClassFixture<McpProjectEntityFixture>
{
    private LorEvolveApiFactory Api => fixture.Api;

    private SharedWorld W => fixture.World;

    [Theory]
    [InlineData(ProjectKind.Series, "tv-show")]
    [InlineData(ProjectKind.Comic, "manga")]
    public async Task The_structure_tool_shows_a_renamed_and_a_custom_level(ProjectKind kind, string format)
    {
        var project = await McpProjectEntityFixture.PostJson<ProjectDetail>(
            W.Owner,
            "/api/projects",
            new ProjectRequest($"Named {kind}", kind, ProjectLifecycle.Active, null, null, W.U, null, format));
        await RenameFirstAndAddMoment(project.Id);

        await using var client = await SdkClient(Api, W.U, fixture.Viewer.AccessToken);
        var structure = await Call(client, LorEvolveMcpProjectEntityTools.StructureTool, new() { ["projectId"] = project.Id.ToString() });

        AssertNames(structure);
    }

    [Fact]
    public async Task A_story_read_shows_a_renamed_and_a_custom_level_label()
    {
        var story = await CreateStory(W.Owner, W.U, "Named Tale");
        await RenameFirstAndAddMoment(story);

        await using var client = await SdkClient(Api, W.U, fixture.Viewer.AccessToken);
        var read = await Call(client, "get_story", new() { ["storyId"] = story.ToString() });

        AssertNames(read);
    }

    private async Task RenameFirstAndAddMoment(Guid owner)
    {
        var levels = await Levels(W.Owner, owner);
        await Saved(await PutLevels(W.Owner, owner, levels.Version,
        [
            .. levels.Levels.Select((level, at) => at == 0 ? Keep(level) with { Label = "Part" } : Keep(level)),
            new ProjectLevelInput(null, "moment", "Moment", false),
        ]));
    }

    private static void AssertNames(JsonElement read)
    {
        var listed = read.GetProperty("levels").EnumerateArray().ToList();
        Assert.Equal("Part", listed[0].GetProperty("label").GetString());
        Assert.Equal(("moment", "Moment"), (listed[^1].GetProperty("key").GetString(), listed[^1].GetProperty("label").GetString()));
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
