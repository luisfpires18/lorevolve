using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Mcp;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Media;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit.Abstractions;
using static LorEvolve.Api.Tests.AiChangeTestClient;
using static LorEvolve.Api.Tests.McpTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Audit of #611: what one picture upload costs the conversation that carries it. Each test records the bytes a call puts on
/// the wire (request and response), prints sizes only (never picture bytes, links or tokens) and asserts the bounds the compact
/// design relies on. The sweeps behind the audit report come from the printed lines.
/// </summary>
public sealed class McpImageTransportBudgetTests(McpProjectEntityFixture fixture, ITestOutputHelper output) : IClassFixture<McpProjectEntityFixture>
{
    private const string Host = "https://files.oaiusercontent.com/file-1/";
    private readonly McpProjectEntityFixture _f = fixture;

    [Fact]
    public async Task A_base64_upload_carries_the_picture_in_the_call_and_answers_in_a_few_hundred_bytes()
    {
        foreach (var (label, bytes) in Pictures())
        {
            var call = await SendAsync(_f.Proposer, new { entry = (await NewUnitAsync("Base " + label)).ToString(), image_base64 = Convert.ToBase64String(bytes) });
            Print($"A base64 {label}: picture {bytes.Length}", call);
            Assert.False(IsError(call.Result), call.Result.ToString());
            Assert.True(call.Request > bytes.Length * 4 / 3, "the request holds the picture as base64");
            Assert.InRange(call.Response, 1, 1024);
            Assert.DoesNotContain("iVBOR", call.Text);
        }
    }

    [Fact]
    public async Task B_file_upload_sends_a_link_of_a_few_hundred_bytes_and_fetches_once()
    {
        foreach (var (label, bytes) in Pictures())
        {
            var stub = Serve(_ => Ok(bytes));
            var call = await SendAsync(_f.Proposer, new { entry = (await NewUnitAsync("File " + label)).ToString(), image_file = File() });
            Print($"B image_file {label}: picture {bytes.Length}", call);
            Assert.False(IsError(call.Result), call.Result.ToString());
            Assert.Single(stub.Seen);
            Assert.InRange(call.Request, 1, 600);
            Assert.InRange(call.Response, 1, 1024);
        }
    }

    [Fact]
    public async Task C_a_read_only_call_is_the_baseline_a_call_without_a_picture_costs()
    {
        var call = await SendAsync(_f.Proposer, new { }, "get_universe_overview");
        Print("C get_universe_overview", call);
        Assert.False(IsError(call.Result), call.Result.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task D_three_uploads_each_checked_with_a_preview_add_a_constant_per_upload(bool asFile)
    {
        var (request, response) = (0L, 0L);
        var sizes = new List<int>();
        var picture = Pictures()[1].Bytes;
        for (var round = 1; round <= 3; round++)
        {
            Serve(_ => Ok(picture));
            var lore = await NewLoreAsync($"Relic {round}");
            var upload = await SendAsync(_f.Proposer, asFile ? new { entry = lore.ToString(), image_file = File() } : new { entry = lore.ToString(), image_base64 = Convert.ToBase64String(picture) });
            Assert.False(IsError(upload.Result), upload.Result.ToString());
            var imageId = await ApproveAndFindAsync(lore, Guid.Parse(Json(upload.Text).GetProperty("proposalId").GetString()!));
            var check = await SendAsync(_f.Viewer, new { loreId = lore.ToString(), imageId = imageId.ToString() }, LorEvolveMcpImageTools.GetTool);
            Print($"D {(asFile ? "image_file" : "base64")} round {round}: upload", upload);
            Print($"D {(asFile ? "image_file" : "base64")} round {round}: preview", check);
            (request, response) = (request + upload.Request + check.Request, response + upload.Response + check.Response);
            sizes.Add(upload.Response);
        }

        output.WriteLine($"D {(asFile ? "image_file" : "base64")} total: request {request} B, response {response} B, picture {picture.Length} B");
        Assert.True(sizes.Max() - sizes.Min() <= 64, string.Join(",", sizes));
    }

    [Fact]
    public async Task E_every_failure_answers_briefly_and_the_text_is_recorded()
    {
        var entry = (await NewUnitAsync("Failing")).ToString();
        var big = new byte[ImagePreparation.MaxUploadBytes + 1];
        var cases = new (string Label, object Arguments, Func<HttpRequestMessage, HttpResponseMessage>? Answer)[]
        {
            ("host not allowed", new { entry, image_file = new { download_url = "https://attacker.example/a.png", file_id = "f" } }, null),
            ("plain http", new { entry, image_file = new { download_url = "http://files.oaiusercontent.com/a.png", file_id = "f" } }, null),
            ("no download_url", new { entry, image_file = new { file_id = "f" } }, null),
            ("expired link (404)", new { entry, image_file = File() }, _ => new HttpResponseMessage(HttpStatusCode.NotFound)),
            ("download failed", new { entry, image_file = File() }, _ => throw new HttpRequestException("down")),
            ("over 8 MB, length known", new { entry, image_file = File() }, _ => Ok(big)),
            ("over 8 MB, length unknown", new { entry, image_file = File() }, _ => new HttpResponseMessage { Content = new Unsized(big) }),
            ("not a picture", new { entry, image_file = File() }, _ => Ok("not a picture"u8.ToArray())),
            ("neither field", new { entry }, null),
            ("invalid base64", new { entry, image_base64 = "%%%" }, null),
            ("base64 over 8 MB", new { entry, image_base64 = new string('A', 12 * 1024 * 1024) }, null),
        };
        foreach (var (label, arguments, answer) in cases)
        {
            Serve(answer ?? (_ => throw new InvalidOperationException("no fetch expected")));
            var call = await SendAsync(_f.Proposer, arguments);
            Assert.True(IsError(call.Result), $"{label}: {call.Result}");
            var text = Json(call.Text);
            output.WriteLine($"E {label}: request {call.Request} B, response {call.Response} B, error {text.GetProperty("error").GetString()}, mentions base64 {call.Text.Contains("base64", StringComparison.OrdinalIgnoreCase)}: {text.GetProperty("message").GetString()}");
            Assert.InRange(call.Response, 1, 1024);
            if (label is "expired link (404)" or "download failed") Assert.Contains("try the file again", text.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
            if (label == "neither field") Assert.Matches("image_file.*image_base64", text.GetProperty("message").GetString());
            if (arguments.GetType().GetProperty("image_file") is not null) Assert.DoesNotContain("base64", call.Text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task F_a_picture_read_back_costs_its_variant_each_time_it_is_fetched()
    {
        var lore = await NewLoreAsync("Relic F");
        var upload = await SendAsync(_f.Proposer, new { entry = lore.ToString(), image_base64 = Convert.ToBase64String(Pictures()[1].Bytes) });
        var imageId = await ApproveAndFindAsync(lore, Guid.Parse(Json(upload.Text).GetProperty("proposalId").GetString()!));
        foreach (var variant in new[] { "preview", "thumbnail", "original", "preview" })
        {
            var call = await SendAsync(_f.Viewer, new { loreId = lore.ToString(), imageId = imageId.ToString(), variant }, LorEvolveMcpImageTools.GetTool);
            Print($"F get_lore_image {variant}", call);
            Assert.False(IsError(call.Result), call.Result.ToString());
        }
    }

    [Fact]
    public async Task H6_the_body_cap_of_the_host_fits_the_base64_ceiling_the_tool_states()
    {
        var limit = _f.Api.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits.MaxRequestBodySize;
        var mcp = _f.Api.Services.GetServices<EndpointDataSource>().SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.StartsWith("/mcp/", StringComparison.Ordinal) == true).ToList();
        Assert.NotEmpty(mcp);
        var ownLimit = mcp.Count(endpoint => endpoint.Metadata.GetMetadata<IRequestSizeLimitMetadata>() is not null);
        output.WriteLine($"H6 Kestrel MaxRequestBodySize {limit} B; /mcp routes {mcp.Count}, with their own size limit {ownLimit}");

        // TestServer does not enforce Kestrel's limit (the 12 MB case in McpEntryImageToolTests reaches the tool), so a real
        // Kestrel with the host's own configured limit answers for the transport.
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = limit);
        await using var app = builder.Build();
        app.MapPost("/mcp", async (HttpRequest request) => { await request.Body.CopyToAsync(Stream.Null); return Results.Ok(); });
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()), Timeout = TimeSpan.FromMinutes(1) };
        var statuses = new Dictionary<int, HttpStatusCode>();
        foreach (var megabytes in new[] { 4, 6, 6.5, 7, 8 })
        {
            var picture = (int)(megabytes * 1_000_000);
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 3, method = "tools/call", @params = new { name = "propose_entry_image", arguments = new { entry = Guid.NewGuid(), image_base64 = new string('A', picture * 4 / 3) } } }));
            // Expect: 100-continue, so Kestrel's 413 reaches the client before it sends the oversized body and a refusal is read as a status.
            using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new ByteArrayContent(body) };
            request.Headers.ExpectContinue = true;
            using var response = await http.SendAsync(request);
            statuses[picture] = response.StatusCode;

            output.WriteLine($"H6 picture {picture} B -> request body {body.Length} B -> HTTP {(int)statuses[picture]}");
        }

        Assert.Equal(HttpStatusCode.OK, statuses[6_000_000]);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, statuses[6_500_000]);
    }

    private Stub Serve(Func<HttpRequestMessage, HttpResponseMessage> answer)
    {
        var stub = new Stub(answer);
        _f.Api.ImageDownloads = stub;
        return stub;
    }

    private static HttpResponseMessage Ok(byte[] bytes) => new() { Content = new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } } };

    private static object File() => new { download_url = Host + "picture.png", file_id = "file-1", mime_type = "image/png", file_name = "picture.png" };

    private static readonly Lazy<(string Label, byte[] Bytes)[]> Sizes = new(() => [("640x480", PublishingTestClient.Png(640, 480)), ("1536x1024 noisy", Noise(1536, 1024, 16)), ("2300x1050 noise", Noise(2300, 1050, 256))]);

    private static (string Label, byte[] Bytes)[] Pictures() => Sizes.Value;

    private static byte[] Noise(int width, int height, int levels)
    {
        var random = new Random(7);
        using var image = new Image<Rgb24>(width, height);
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < rows.Height; y++)
            {
                foreach (ref var pixel in rows.GetRowSpan(y))
                {
                    pixel = new Rgb24((byte)random.Next(levels), (byte)random.Next(levels), (byte)random.Next(levels));
                }
            }
        });
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    private async Task<Guid> NewUnitAsync(string name) =>
        (await McpProjectEntityFixture.PostJson<EntityDetail>(_f.World.Owner, $"/api/projects/{_f.Project}/entities", new ProjectEntityRequest(_f.UnitType, name, null))).Id;

    private async Task<Guid> NewLoreAsync(string name) =>
        (await McpProjectEntityFixture.PostJson<EntityDetail>(_f.World.Owner, $"/api/universes/{_f.World.U}/entities", new EntityRequest(_f.LoreType, name, null, CanonStatus.Idea, null, null, null))).Id;

    private async Task<Guid> ApproveAndFindAsync(Guid lore, Guid proposalId)
    {
        await ApproveAll(_f.World.Owner, _f.World.U, proposalId);
        var asset = Guid.Empty;
        await PlotTestClient.WithDb(_f.Api, async db => asset = (await db.EntityImages.AsNoTracking().SingleAsync(image => image.EntityId == lore)).AssetId);
        return asset;
    }

    private async Task<Call> SendAsync(Connection connection, object arguments, string tool = LorEvolveMcpEntryImageTools.ProposeImageTool)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(new { jsonrpc = "2.0", id = 3, method = "tools/call", @params = new { name = tool, arguments } });
        using var request = new HttpRequestMessage(HttpMethod.Post, McpPath(connection.UniverseId)) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", "2025-11-25");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", connection.AccessToken);
        using var response = await _f.Api.CreateClient().SendAsync(request);
        var raw = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = Encoding.UTF8.GetString(raw);
        var json = response.Content.Headers.ContentType?.MediaType == "text/event-stream"
            ? string.Join("\n", text.Split('\n').Where(line => line.StartsWith("data:", StringComparison.Ordinal)).Select(line => line[5..].Trim()))
            : text;
        using var document = JsonDocument.Parse(json);
        var result = document.RootElement.GetProperty("result").Clone();
        return new Call(body.Length, raw.Length, result, result.GetProperty("content").EnumerateArray().Where(block => block.TryGetProperty("text", out _)).Select(block => block.GetProperty("text").GetString()).FirstOrDefault() ?? string.Empty);
    }

    private void Print(string label, Call call) => output.WriteLine($"{label}: request {call.Request} B, response {call.Response} B");

    private static bool IsError(JsonElement result) => result.TryGetProperty("isError", out var flag) && flag.GetBoolean();

    private static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    private sealed record Call(int Request, int Response, JsonElement Result, string Text);

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<Uri> Seen { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen.Add(request.RequestUri!);
            return Task.FromResult(answer(request));
        }
    }

    /// <summary>A body that does not announce its length, as a chunked download does.</summary>
    private sealed class Unsized(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
