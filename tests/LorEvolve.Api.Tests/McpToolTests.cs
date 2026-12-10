using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using static LorEvolve.Api.Tests.CollaborationTestClient;
using static LorEvolve.Api.Tests.ManuscriptTestClient;
using static LorEvolve.Api.Tests.McpTestClient;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>A shared universe with a viewer's connection to it, made once for the class.</summary>
public sealed class McpToolFixture : IAsyncLifetime
{
    public LorEvolveApiFactory Api { get; } = new();

    internal SharedWorld World { get; private set; } = null!;

    internal Connection Viewer { get; private set; } = null!;

    /// <summary>A second universe of the same owner, whose ids must read as nothing through the first one's connection.</summary>
    public Guid OtherEntry { get; private set; }

    public async Task InitializeAsync()
    {
        World = await NewSharedWorld(Api, "mcptools");
        Viewer = await Connect(Api, await SignIn(Api, "user-mcptools-viewer"), World.U);
        var other = (await CreateUniverse(World.Owner, "Elsewhere")).Id;
        OtherEntry = await CreateEntity(World.Owner, other, "Ember Vale");
    }

    public Task DisposeAsync()
    {
        Api.Dispose();
        return Task.CompletedTask;
    }
}

/// <summary>
/// The MCP tools (ADR 0046), called through the official MCP SDK's client over the real Streamable HTTP transport and
/// through raw JSON-RPC: what they read, that they only read, that every id is read through the connected universe, and
/// how a manuscript is read a bounded, exact piece at a time.
/// </summary>
public sealed class McpToolTests(McpToolFixture fixture) : IClassFixture<McpToolFixture>
{
    private static readonly string[] ToolNames =
    [
        "browse_timeline", "evaluate_world_logic_rule", "get_arc", "get_entry_audio", "get_lore_entry", "get_lore_image",
        "get_lore_relationships", "get_map_location", "get_project",
        "get_project_entry", "get_project_schema", "get_project_script", "get_project_structure", "get_rule_impact",
        "get_scene", "get_story", "get_system_machine",
        "get_timeline_moment", "get_universe_overview", "get_world_logic_finding", "get_world_logic_rule",
        "list_entry_audio", "list_lore_images", "list_maps", "list_project_entries", "list_projects", "list_systems",
        "list_world_logic_findings", "list_world_logic_rules",
        "measure_map_distance", "read_scene_manuscript", "search_map_locations", "search_scene_manuscript", "search_universe",
    ];

    private LorEvolveApiFactory Api => fixture.Api;

    private SharedWorld W => fixture.World;

    [Fact]
    public async Task An_initialize_era_client_is_answered_with_LorEvolve_s_tools_capability_and_instructions()
    {
        var response = await Post(Api.CreateClient(), W.U, fixture.Viewer.AccessToken, Initialize());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Mcp-Session-Id"));

        var result = (await Message(response)).GetProperty("result");
        Assert.Equal("2025-11-25", result.GetProperty("protocolVersion").GetString());
        Assert.Equal("LorEvolve", result.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.True(result.GetProperty("capabilities").TryGetProperty("tools", out _));
        Assert.Contains("read-only", result.GetProperty("instructions").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_SDK_client_finds_exactly_the_read_only_tools()
    {
        await using var client = await SdkClient(Api, W.U, fixture.Viewer.AccessToken);
        var tools = await client.ListToolsAsync();

        Assert.Equal(ToolNames, tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
        Assert.All(tools, tool =>
        {
            var annotations = tool.ProtocolTool.Annotations!;
            Assert.True(annotations.ReadOnlyHint);
            Assert.False(annotations.DestructiveHint);
            Assert.True(annotations.IdempotentHint);
            Assert.False(annotations.OpenWorldHint);
            Assert.False(string.IsNullOrWhiteSpace(tool.Description));
        });
    }

    [Fact]
    public async Task Sessions_are_not_kept_so_GET_and_DELETE_are_not_allowed()
    {
        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Delete })
        {
            using var request = new HttpRequestMessage(method, McpPath(W.U));
            request.Headers.Authorization = new("Bearer", fixture.Viewer.AccessToken);
            request.Headers.Accept.ParseAdd("text/event-stream");
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Api.CreateClient().SendAsync(request)).StatusCode);
        }
    }

    [Fact]
    public async Task Every_member_role_reads_through_its_own_connection()
    {
        foreach (var who in Members)
        {
            var connection = await Connect(Api, await SignIn(Api, $"user-mcptools-{who.ToString().ToLowerInvariant()}"), W.U);
            await using var client = await SdkClient(Api, W.U, connection.AccessToken);
            var overview = await Call(client, "get_universe_overview");
            Assert.Equal("Shared mcptools", overview.GetProperty("name").GetString());
        }
    }

    [Fact]
    public async Task Lore_reads_its_fields_aliases_scenes_and_relationships()
    {
        await using var client = await SdkClient(Api, W.U, fixture.Viewer.AccessToken);

        var found = await Call(client, "search_universe", new() { ["query"] = "Ember" });
        var hit = found.GetProperty("results").EnumerateArray().First(result => result.GetProperty("kind").GetString() == "lore");
        Assert.Equal(W.Entry, hit.GetProperty("id").GetGuid());

        var entry = await Call(client, "get_lore_entry", new() { ["loreId"] = W.Entry.ToString() });
        Assert.Equal("Ember Vale", entry.GetProperty("name").GetString());
        Assert.Equal("The heir.", entry.GetProperty("summary").GetString());
        Assert.Equal("Canon", entry.GetProperty("canonStatus").GetString());
        Assert.Equal(1, entry.GetProperty("relationshipCount").GetInt32());

        var relationships = await Call(client, "get_lore_relationships", new() { ["loreId"] = W.Entry.ToString() });
        var link = Assert.Single(relationships.GetProperty("relationships").EnumerateArray());
        Assert.Equal("Ash Vale", link.GetProperty("related").GetProperty("name").GetString());
    }

    /// <summary>A story read lists its levels and only the nodes of its custom levels that are live and its own (#617).</summary>
    [Fact]
    public async Task A_story_lists_its_levels_and_its_live_custom_nodes_only()
    {
        var u = W.U;
        var story = await CreateStory(W.Owner, u, "Level Tale");
        var other = await CreateStory(W.Owner, u, "Other Tale");
        await using var client = await SdkClient(Api, u, fixture.Viewer.AccessToken);
        var args = new Dictionary<string, object?> { ["storyId"] = story.ToString() };

        var defaults = await Call(client, "get_story", args);
        Assert.Equal(["arc", "chapter", "scene", "beat"], defaults.GetProperty("levels").EnumerateArray().Select(level => level.GetProperty("key").GetString()));
        Assert.Empty(defaults.GetProperty("nodes").EnumerateArray());
        Assert.False(defaults.GetProperty("moreNodes").GetBoolean());

        await StoryStructureTestClient.SaveCustom(W.Owner, story, "speech");
        await StoryStructureTestClient.SaveCustom(W.Owner, other, "speech");
        var (live, liveBeats) = await StoryStructureTestClient.SceneWithBeats(W.Owner, u, story, "Hall", "One");
        var (gone, goneBeats) = await StoryStructureTestClient.SceneWithBeats(W.Owner, u, story, "Cellar", "One");
        var (_, otherBeats) = await StoryStructureTestClient.SceneWithBeats(W.Owner, u, other, "Elsewhere", "One");
        var node = await StoryStructureTestClient.Node(W.Owner, story, "speech", liveBeats[0], title: "Greeting");
        await StoryStructureTestClient.Node(W.Owner, story, "speech", goneBeats[0], title: "Hidden");
        await StoryStructureTestClient.Node(W.Owner, other, "speech", otherBeats[0], title: "Foreign");
        Assert.NotEqual(live, gone);
        await W.Owner.DeleteAsync($"/api/universes/{u}/stories/{story}/scenes/{gone}");

        var read = await Call(client, "get_story", args);
        Assert.Equal("speech", read.GetProperty("levels").EnumerateArray().Last().GetProperty("key").GetString());
        var listed = Assert.Single(read.GetProperty("nodes").EnumerateArray());
        Assert.Equal(node.Id, listed.GetProperty("id").GetGuid());
        Assert.Equal(liveBeats[0], listed.GetProperty("beatId").GetGuid());
        Assert.Equal("Greeting", listed.GetProperty("title").GetString());
        Assert.False(listed.TryGetProperty("body", out _));
    }

    [Fact]
    public async Task A_story_caps_its_custom_nodes_and_says_there_are_more()
    {
        var story = await CreateStory(W.Owner, W.U, "Crowd Tale");
        await StoryStructureTestClient.SaveCustom(W.Owner, story, "speech");
        var (_, beats) = await StoryStructureTestClient.SceneWithBeats(W.Owner, W.U, story, "Hall", "One");
        for (var count = 0; count <= 80; count++)
        {
            await StoryStructureTestClient.Node(W.Owner, story, "speech", beats[0]);
        }

        await using var client = await SdkClient(Api, W.U, fixture.Viewer.AccessToken);
        var read = await Call(client, "get_story", new() { ["storyId"] = story.ToString() });
        Assert.Equal(80, read.GetProperty("nodes").GetArrayLength());
        Assert.True(read.GetProperty("moreNodes").GetBoolean());
    }

    [Fact]
    public async Task Stories_scenes_and_the_timeline_read_without_prose()
    {
        await using var client = await SdkClient(Api, W.U, fixture.Viewer.AccessToken);

        var story = await Call(client, "get_story", new() { ["storyId"] = W.Story.ToString() });
        Assert.Equal("The drowned heir", story.GetProperty("title").GetString());
        Assert.Equal("Low water", Assert.Single(story.GetProperty("chapters").EnumerateArray()).GetProperty("title").GetString());
        Assert.Contains(story.GetProperty("scenes").EnumerateArray(), scene => scene.GetProperty("id").GetGuid() == W.Scene);
        Assert.Equal("Inheritance", Assert.Single(story.GetProperty("arcs").EnumerateArray()).GetProperty("title").GetString());

        var scene = await Call(client, "get_scene", new() { ["sceneId"] = W.Scene.ToString() });
        Assert.Equal("The causeway", scene.GetProperty("scene").GetProperty("title").GetString());
        Assert.False(scene.GetProperty("scene").TryGetProperty("prose", out _));
        Assert.Equal("She ran.".Length, scene.GetProperty("manuscript").GetProperty("characters").GetInt32());
        Assert.Equal(2, scene.GetProperty("manuscript").GetProperty("version").GetInt32());
        Assert.Equal("The will is read", Assert.Single(scene.GetProperty("scene").GetProperty("beats").EnumerateArray()).GetProperty("title").GetString());

        // From an arc to what it holds: its chapter, and that chapter's scene with its beats.
        var arc = await Call(client, "get_arc", new() { ["arcId"] = W.Arc.ToString() });
        Assert.Equal("Inheritance", arc.GetProperty("title").GetString());
        Assert.Equal(W.Story, arc.GetProperty("storyId").GetGuid());
        Assert.Equal(W.Chapter, Assert.Single(arc.GetProperty("chapters").EnumerateArray()).GetProperty("id").GetGuid());
        var held = Assert.Single(arc.GetProperty("scenes").EnumerateArray());
        Assert.Equal(W.Scene, held.GetProperty("id").GetGuid());
        Assert.Equal("The will is read", Assert.Single(held.GetProperty("beats").EnumerateArray()).GetString());

        var moment = await Call(client, "get_timeline_moment", new() { ["momentId"] = W.Moment.ToString() });
        Assert.Equal("The flood", moment.GetProperty("title").GetString());

        var timeline = await Call(client, "browse_timeline");
        Assert.Contains(timeline.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == W.Moment);
    }

    /// <summary>
    /// The one paged read of the universe itself (issue #155): a page holds 25, the pages join back to the whole
    /// timeline with nothing repeated and nothing lost, a page below the first is the first, and a page past the end is
    /// empty rather than an error. Its own universe, because the shared one's timeline is asserted whole elsewhere.
    /// </summary>
    [Fact]
    public async Task The_timeline_is_browsed_a_page_at_a_time()
    {
        var (browser, _) = await NewBrowser(Api, "mcppaging");
        var universe = (await CreateUniverse(browser, "Long reckoning")).Id;
        for (var year = 1; year <= 26; year++)
        {
            await RuleValidationTestClient.CreateMoment(
                browser, universe, RuleValidationTestClient.Moment($"Year {year}", null, year: year));
        }

        var connection = await Connect(Api, browser, universe);
        await using var client = await SdkClient(Api, universe, connection.AccessToken);

        var first = await Call(client, "browse_timeline");
        var second = await Call(client, "browse_timeline", new() { ["page"] = 2 });

        Assert.Equal(1, first.GetProperty("page").GetInt32());
        Assert.Equal(2, first.GetProperty("totalPages").GetInt32());
        Assert.Equal(25, first.GetProperty("items").GetArrayLength());
        Assert.Equal(2, second.GetProperty("page").GetInt32());
        Assert.Equal(1, second.GetProperty("items").GetArrayLength());

        // Nothing is on both pages, and between them they are the whole timeline.
        var ids = Ids(first).Concat(Ids(second)).ToList();
        Assert.Equal(26, ids.Distinct().Count());

        // A page below the first is the first; a page past the end is empty, not an error.
        Assert.Equal(Ids(first), Ids(await Call(client, "browse_timeline", new() { ["page"] = 0 })));
        Assert.Empty(Ids(await Call(client, "browse_timeline", new() { ["page"] = 900 })));
    }

    [Fact]
    public async Task Ids_from_another_universe_the_Trash_or_nowhere_read_as_not_found()
    {
        await using var client = await SdkClient(Api, W.U, fixture.Viewer.AccessToken);

        foreach (var (tool, argument, id) in new (string, string, string)[]
                 {
                     ("get_lore_entry", "loreId", fixture.OtherEntry.ToString()),
                     ("get_lore_entry", "loreId", W.Trash.Entry.ToString()),
                     ("get_lore_entry", "loreId", "not-an-id"),
                     ("get_lore_relationships", "loreId", fixture.OtherEntry.ToString()),
                     ("get_story", "storyId", W.Trash.Story.ToString()),
                     ("get_scene", "sceneId", W.Trash.Scene.ToString()),
                     ("get_arc", "arcId", W.Story.ToString()),
                     ("read_scene_manuscript", "sceneId", W.Trash.Scene.ToString()),
                     ("search_scene_manuscript", "sceneId", Guid.NewGuid().ToString()),
                     ("get_timeline_moment", "momentId", W.Entry.ToString()),
                 })
        {
            var arguments = new Dictionary<string, object?> { [argument] = id };
            if (tool == "search_scene_manuscript")
            {
                arguments["text"] = "ran";
            }

            var result = await client.CallToolAsync(tool, arguments);
            Assert.True(result.IsError, $"{tool}({id}) was not an error.");
            using var json = JsonDocument.Parse(Text(result));
            Assert.Equal("not_found", json.RootElement.GetProperty("error").GetString());
        }

        // Every tool that takes an id answers the same way when it is not an id at all: told it is not there, never an
        // unhandled exception and never a different shape of refusal (issue #155).
        const string Nonsense = "not-an-id";
        foreach (var (tool, arguments) in new (string, Dictionary<string, object?>)[]
                 {
                     ("get_lore_entry", new() { ["loreId"] = Nonsense }),
                     ("get_lore_relationships", new() { ["loreId"] = Nonsense }),
                     ("get_story", new() { ["storyId"] = Nonsense }),
                     ("get_arc", new() { ["arcId"] = Nonsense }),
                     ("get_scene", new() { ["sceneId"] = Nonsense }),
                     ("read_scene_manuscript", new() { ["sceneId"] = Nonsense }),
                     ("search_scene_manuscript", new() { ["sceneId"] = Nonsense, ["text"] = "ran" }),
                     ("get_timeline_moment", new() { ["momentId"] = Nonsense }),
                     ("list_lore_images", new() { ["lore"] = Nonsense }),
                     ("get_lore_image", new() { ["loreId"] = Nonsense, ["imageId"] = Nonsense }),
                     ("list_entry_audio", new() { ["entry"] = Nonsense }),
                     ("get_entry_audio", new() { ["entry"] = Nonsense, ["field"] = Nonsense }),
                     ("get_map_location", new() { ["lore"] = Nonsense }),
                     ("measure_map_distance", new() { ["fromPinId"] = Nonsense, ["toPinId"] = Nonsense }),
                     ("get_project", new() { ["projectId"] = Nonsense }),
                     ("get_project_schema", new() { ["projectId"] = Nonsense }),
                     ("list_project_entries", new() { ["projectId"] = Nonsense }),
                     ("get_project_entry", new() { ["projectId"] = Nonsense, ["entryId"] = Nonsense }),
                     ("get_project_structure", new() { ["projectId"] = Nonsense }),
                     ("get_project_script", new() { ["projectId"] = Nonsense, ["unitId"] = Nonsense }),
                     ("get_world_logic_rule", new() { ["ruleId"] = Nonsense }),
                     ("evaluate_world_logic_rule", new() { ["ruleId"] = Nonsense }),
                     ("get_rule_impact", new() { ["ruleId"] = Nonsense }),
                     ("get_world_logic_finding", new() { ["findingId"] = Nonsense }),
                 })
        {
            var result = await client.CallToolAsync(tool, arguments);
            var text = Text(result);
            Assert.True(result.IsError, $"{tool}(not-an-id) was not an error: {text}");
            Assert.True(text.StartsWith('{'), $"{tool}(not-an-id) did not answer with the error contract: {text}");
            using var json = JsonDocument.Parse(text);
            Assert.Equal("not_found", json.RootElement.GetProperty("error").GetString());
        }

        // A search in this universe never reaches the other one's entry of the same name.
        var found = await Call(client, "search_universe", new() { ["query"] = "Ember" });
        Assert.DoesNotContain(found.GetProperty("results").EnumerateArray(), result => result.GetProperty("id").GetGuid() == fixture.OtherEntry);
    }

    [Fact]
    public async Task Unknown_tools_and_bad_arguments_are_refused()
    {
        await using var client = await SdkClient(Api, W.U, fixture.Viewer.AccessToken);

        // Refused either as a protocol error or as a failed call, depending on the protocol version: never run.
        foreach (var (tool, arguments) in new (string, Dictionary<string, object?>)[] { ("create_lore_entry", new() { ["name"] = "x" }), ("get_lore_entry", []) })
        {
            try
            {
                Assert.True((await client.CallToolAsync(tool, arguments)).IsError);
            }
            catch (McpException)
            {
            }
        }

        var blank = await client.CallToolAsync("search_universe", new Dictionary<string, object?> { ["query"] = " " });
        Assert.True(blank.IsError);

        var protocol = await Message(await Post(Api.CreateClient(), W.U, fixture.Viewer.AccessToken, new { jsonrpc = "2.0", id = 9, method = "tools/call", @params = new { name = "delete_universe", arguments = new { } } }));
        Assert.True(protocol.TryGetProperty("error", out _) || protocol.GetProperty("result").GetProperty("isError").GetBoolean());
    }

    [Fact]
    public async Task A_long_manuscript_is_read_in_bounded_chunks_that_join_back_exactly()
    {
        var story = await CreateStory(W.Owner, W.U, "Long telling");
        var scene = await CreateScene(W.Owner, W.U, story, "The long night");
        var prose = LongProse();
        await WriteManuscript(W.Owner, W.U, story, scene, prose);

        await using var client = await SdkClient(Api, W.U, fixture.Viewer.AccessToken);
        var overview = await Call(client, "get_scene", new() { ["sceneId"] = scene.ToString() });
        Assert.Equal(prose.Length, overview.GetProperty("manuscript").GetProperty("characters").GetInt32());
        Assert.True(overview.GetProperty("manuscript").GetProperty("chunks").GetInt32() > 1);
        var version = overview.GetProperty("manuscript").GetProperty("version").GetInt32();

        var joined = new StringBuilder();
        int? offset = 0;
        var chunks = 0;
        while (offset is { } next)
        {
            var chunk = await Call(client, "read_scene_manuscript", new() { ["sceneId"] = scene.ToString(), ["offset"] = next, ["manuscriptVersion"] = version });
            var text = chunk.GetProperty("text").GetString()!;
            Assert.Equal(next, chunk.GetProperty("offset").GetInt32());
            Assert.Equal(next + text.Length, chunk.GetProperty("endOffset").GetInt32());
            Assert.InRange(text.Length, 1, 8_000);
            joined.Append(text);
            chunks++;
            offset = chunk.TryGetProperty("nextOffset", out var nextOffset) ? nextOffset.GetInt32() : null;
            Assert.Equal(offset is null, chunk.GetProperty("isComplete").GetBoolean());
        }

        Assert.Equal(prose, joined.ToString());
        Assert.True(chunks >= prose.Length / 8_000);

        // Asking for more than the most a read returns gets the most.
        var big = await Call(client, "read_scene_manuscript", new() { ["sceneId"] = scene.ToString(), ["maxCharacters"] = 1_000_000 });
        Assert.InRange(big.GetProperty("text").GetString()!.Length, 9_000, 12_000);

        // A passage found by its words says where it is, exactly.
        var found = await Call(client, "search_scene_manuscript", new() { ["sceneId"] = scene.ToString(), ["text"] = "LIGHTHOUSE" });
        var match = found.GetProperty("matches").EnumerateArray().First();
        var at = match.GetProperty("offset").GetInt32();
        Assert.Equal("lighthouse", prose.Substring(at, "lighthouse".Length));
        Assert.Equal(prose[match.GetProperty("excerptStart").GetInt32()..match.GetProperty("excerptEnd").GetInt32()], match.GetProperty("excerpt").GetString());

        // A manuscript changed between chunks is noticed rather than stitched.
        await WriteManuscript(W.Owner, W.U, story, scene, prose + " One more line.");
        var stale = await client.CallToolAsync("read_scene_manuscript", new Dictionary<string, object?> { ["sceneId"] = scene.ToString(), ["offset"] = 8_000, ["manuscriptVersion"] = version });
        Assert.True(stale.IsError);
        Assert.Contains("manuscript_changed", Text(stale), StringComparison.Ordinal);

        var outside = await client.CallToolAsync("read_scene_manuscript", new Dictionary<string, object?> { ["sceneId"] = scene.ToString(), ["offset"] = prose.Length + 100 });
        Assert.True(outside.IsError);
    }

    // ---------- Helpers ----------

    private static async Task<JsonElement> Call(McpClient client, string tool, Dictionary<string, object?>? arguments = null)
    {
        var result = await client.CallToolAsync(tool, arguments ?? []);
        Assert.False(result.IsError ?? false, Text(result));
        using var json = JsonDocument.Parse(Text(result));
        return json.RootElement.Clone();
    }

    private static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    /// <summary>The ids of a reading's items, in the order they were read.</summary>
    private static List<Guid> Ids(JsonElement reading) =>
        [.. reading.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];

    /// <summary>About 30,000 characters in paragraphs, with surrogate pairs and one findable word.</summary>
    private static string LongProse()
    {
        var builder = new StringBuilder();
        for (var paragraph = 0; builder.Length < 30_000; paragraph++)
        {
            builder.Append("The tide counted the stones again, 🌊 and the heir walked on");
            if (paragraph == 17)
            {
                builder.Append(" toward the lighthouse");
            }

            builder.Append(paragraph % 3 == 0 ? ".\n\n" : ". ");
        }

        return builder.ToString();
    }
}
