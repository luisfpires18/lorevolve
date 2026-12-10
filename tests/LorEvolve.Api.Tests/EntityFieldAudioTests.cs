using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;

using static LorEvolve.Api.Tests.PublishingTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Audio fields on entry types: one MP3 per field, on Lore and project entries alike ("Main Menu Theme" on a game's entry).
/// The host runs against <see cref="TestMediaObjectStore"/>, so the keys asserted are the keys R2 would hold.
/// </summary>
public sealed class EntityFieldAudioTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Theory]
    [InlineData(new byte[] { (byte)'I', (byte)'D', (byte)'3', 4 }, true)]
    [InlineData(new byte[] { 0xFF, 0xFB, 0x90, 0x00 }, true)]
    [InlineData(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }, false)]
    [InlineData(new byte[] { 0xFF }, false)]
    public void An_MP3_is_told_by_its_first_bytes(byte[] head, bool expected) =>
        Assert.Equal(expected, EntityFieldAudioEndpoints.LooksLikeMp3(head));

    [Fact]
    public async Task A_required_audio_field_is_refused()
    {
        var (client, u, _) = await World("faudreq");
        var project = await NewProject(client, u);
        var type = await NewProjectType(client, project);

        var required = await client.PostAsJsonAsync(
            $"/api/projects/{project}/entity-types/{type}/fields",
            new ProjectEntityFieldRequest("Theme", EntityFieldKind.Audio, IsRequired: true));
        Assert.Equal(HttpStatusCode.BadRequest, required.StatusCode);
    }

    [Fact]
    public async Task A_game_entry_holds_two_tracks_streams_them_replaces_and_removes_them()
    {
        var (client, u, _) = await World("faudgame");
        var (entry, menu, battle, project) = await GameEntryWithTwoAudioFields(client, u);

        var menuTrack = await Uploaded(client, u, entry, menu, Mp3(), "menu.mp3");
        var battleTrack = await Uploaded(client, u, entry, battle, Mp3(), "battle.mp3");
        Assert.Equal("menu.mp3", menuTrack.FileName);
        Assert.NotEqual(menuTrack.AssetId, battleTrack.AssetId);

        var detail = (await client.GetFromJsonAsync<EntityDetail>($"/api/projects/{project}/entities/{entry}"))!;
        Assert.Equal(new[] { menu, battle }.Order(), detail.FieldAudios!.Select(track => track.FieldId).Order());
        Assert.True(_factory.Media.Contains(Key(u, entry, menuTrack)));

        // Streamed as audio, with byte ranges so a player can seek.
        var whole = await client.GetAsync(Url(u, entry, menuTrack));
        Assert.Equal(HttpStatusCode.OK, whole.StatusCode);
        Assert.Equal("audio/mpeg", whole.Content.Headers.ContentType!.MediaType);

        using var ranged = new HttpRequestMessage(HttpMethod.Get, Url(u, entry, menuTrack));
        ranged.Headers.Range = new RangeHeaderValue(0, 3);
        var part = await client.SendAsync(ranged);
        Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
        Assert.Equal(4, (await part.Content.ReadAsByteArrayAsync()).Length);

        // A replacement is a new address; the old object is swept.
        var replaced = await Uploaded(client, u, entry, menu, Mp3(), "menu-v2.mp3");
        Assert.NotEqual(menuTrack.AssetId, replaced.AssetId);
        Assert.False(_factory.Media.Contains(Key(u, entry, menuTrack)));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Url(u, entry, menuTrack))).StatusCode);

        var removed = await client.DeleteAsync(Route(u, entry, menu));
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.False(_factory.Media.Contains(Key(u, entry, replaced)));

        detail = (await client.GetFromJsonAsync<EntityDetail>($"/api/projects/{project}/entities/{entry}"))!;
        Assert.Equal([battle], detail.FieldAudios!.Select(track => track.FieldId));
    }

    [Fact]
    public async Task A_file_that_is_not_an_MP3_is_refused_whatever_it_is_called()
    {
        var (client, u, _) = await World("faudbad");
        var (entry, menu, _, _) = await GameEntryWithTwoAudioFields(client, u);

        var response = await Upload(client, u, entry, menu, [0x89, (byte)'P', (byte)'N', (byte)'G', 0, 0], "theme.mp3");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_audio_upload_to_an_image_field_is_not_found()
    {
        var (client, u, _) = await World("faudkind");
        var project = await NewProject(client, u);
        var type = await NewProjectType(client, project);
        var image = await AddField(client, project, type, new ProjectEntityFieldRequest("Art", EntityFieldKind.Image));
        var entry = await NewEntry(client, project, type);

        var response = await Upload(client, u, entry, image, Mp3(), "theme.mp3");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- Helpers ----------

    /// <summary>An ID3 header and one MPEG frame sync: enough to be told an MP3.</summary>
    private static byte[] Mp3() => [(byte)'I', (byte)'D', (byte)'3', 4, 0, 0, 0, 0, 0, 0, 0xFF, 0xFB, 0x90, 0x00];

    private async Task<(HttpClient Client, Guid U, Guid Character)> World(string tag)
    {
        var (client, _) = await Account(_factory, tag);
        var u = (await CreateUniverse(client, $"World {tag}")).Id;
        var types = (await client.GetFromJsonAsync<List<EntityTypeResponse>>($"/api/universes/{u}/entity-types"))!;
        return (client, u, types.First(type => type.Name == "Character").Id);
    }

    private static async Task<Guid> NewProject(HttpClient client, Guid u)
    {
        var response = await client.PostAsJsonAsync(
            "/api/projects",
            new ProjectRequest("Soundtrack", ProjectKind.Game, ProjectLifecycle.Active, null, null, u, null));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectDetail>())!.Id;
    }

    private static async Task<Guid> NewProjectType(HttpClient client, Guid project)
    {
        var response = await client.PostAsJsonAsync($"/api/projects/{project}/entity-types", new ProjectEntityTypeRequest("Level", null, null, null));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ProjectEntityTypeResponse>())!.Id;
    }

    private static async Task<Guid> AddField(HttpClient client, Guid project, Guid type, ProjectEntityFieldRequest request)
    {
        var added = await client.PostAsJsonAsync($"/api/projects/{project}/entity-types/{type}/fields", request);
        Assert.True(added.IsSuccessStatusCode, await added.Content.ReadAsStringAsync());
        return (await added.Content.ReadFromJsonAsync<ProjectEntityTypeResponse>())!.Fields.Single(each => each.Name == request.Name).Id;
    }

    private static async Task<Guid> NewEntry(HttpClient client, Guid project, Guid type)
    {
        var created = await client.PostAsJsonAsync($"/api/projects/{project}/entities", new ProjectEntityRequest(type, "Overworld", null));
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<EntityDetail>())!.Id;
    }

    /// <summary>A game with a type holding "Main Menu Theme" and "Battleground Theme", and one entry of it.</summary>
    private static async Task<(Guid Entry, Guid Menu, Guid Battle, Guid Project)> GameEntryWithTwoAudioFields(HttpClient client, Guid u)
    {
        var project = await NewProject(client, u);
        var type = await NewProjectType(client, project);
        var menu = await AddField(client, project, type, new ProjectEntityFieldRequest("Main Menu Theme", EntityFieldKind.Audio));
        var battle = await AddField(client, project, type, new ProjectEntityFieldRequest("Battleground Theme", EntityFieldKind.Audio));
        return (await NewEntry(client, project, type), menu, battle, project);
    }

    private static string Route(Guid u, Guid entry, Guid field) => $"/api/universes/{u}/entities/{entry}/field-audio/{field}";

    private static string Url(Guid u, Guid entry, FieldAudioRef track) => $"{Route(u, entry, track.FieldId)}/{track.AssetId}";

    private static string Key(Guid u, Guid entry, FieldAudioRef track) =>
        EntityFieldAudioEndpoints.KeyFor(u, entry, track.FieldId, track.AssetId);

    private static async Task<HttpResponseMessage> Upload(HttpClient client, Guid u, Guid entry, Guid field, byte[] bytes, string fileName)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg");
        form.Add(file, "file", fileName);
        return await client.PutAsync(Route(u, entry, field), form);
    }

    private static async Task<FieldAudioRef> Uploaded(HttpClient client, Guid u, Guid entry, Guid field, byte[] bytes, string fileName)
    {
        var response = await Upload(client, u, entry, field, bytes, fileName);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<FieldAudioRef>())!;
    }
}
