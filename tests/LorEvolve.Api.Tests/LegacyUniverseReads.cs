using System.Net.Http.Json;
using System.Text.Json;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using ModelContextProtocol.Protocol;
using static LorEvolve.Api.Tests.ComicCollectionTests;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;

namespace LorEvolve.Api.Tests;

/// <summary>The converted projects as an author and an assistant read them (#688): levels, structure and MCP tools.</summary>
internal static class LegacyUniverseReads
{
    public static async Task AssertReadable(
        LorEvolveApiFactory factory, HttpClient client, Guid universeId, UniverseBackupPayload payload, Func<Guid, Guid> id)
    {
        var connection = await McpTestClient.Connect(factory, client, universeId);
        await using var mcp = await McpTestClient.SdkClient(factory, universeId, connection.AccessToken);

        async Task<JsonElement> Tool(string name, Dictionary<string, object?> arguments)
        {
            var result = await mcp.CallToolAsync(name, arguments);
            var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text));
            Assert.False(result.IsError ?? false, text);
            using var json = JsonDocument.Parse(text);
            return json.RootElement.Clone();
        }

        var converted = payload.ProjectSeasons!.Select(season => season.ProjectId).ToHashSet();
        var all = LegacyUniverseRows.Of(payload);

        foreach (var project in payload.CreativeProjects!.Where(project => converted.Contains(project.Id)))
        {
            var projectId = id(project.Id);
            var rows = all.Where(row => row.ProjectId == project.Id).ToList();
            var ids = rows.Select(row => id(row.Id)).Order().ToList();

            // The feature film's required act could not hold a sequence at the root, so the conversion saved it optional.
            var fitted = project.Format == "feature-film";
            var levels = await Levels(client, projectId);
            Assert.Equal(!fitted, levels.IsDefault);
            Assert.Equal(
                ProjectStructures.DefaultLevels(project.Kind, project.Format)!
                    .Select(level => (level.Key, level.IsOptional || (fitted && level.Key == "act"))),
                levels.Levels.Select(level => (level.Key, level.IsOptional)));

            Assert.Equal(ids, (await Structure(client, projectId)).Nodes.Select(node => node.Id).Order());

            var overMcp = await Tool("get_project_structure", new() { ["projectId"] = projectId.ToString() });
            Assert.Equal(ids, overMcp.GetProperty("nodes").EnumerateArray().Select(node => node.GetProperty("id").GetGuid()).Order());

            foreach (var row in rows)
            {
                var node = (await client.GetFromJsonAsync<ProjectNodeDetail>($"/api/projects/{projectId}/structure/{id(row.Id)}"))!;
                Assert.Equal(
                    (row.Title, row.Summary, row.Body, row.Dialogue), (node.Title, node.Summary, node.Body, node.Dialogue));

                if (row.Level is "episode" or "scene" or "chapter")
                {
                    var script = await Tool(
                        "get_project_script",
                        new() { ["projectId"] = projectId.ToString(), ["unitId"] = id(row.Id).ToString() });
                    Assert.Equal(row.Body, script.GetProperty("script").GetString());
                }
            }
        }
    }
}
