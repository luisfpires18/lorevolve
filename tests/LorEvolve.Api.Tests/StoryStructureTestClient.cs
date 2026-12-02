using System.Net;
using System.Net.Http.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Stories;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;

namespace LorEvolve.Api.Tests;

/// <summary>Steps shared by the Writing story structure tests (#616), all through the real host over HTTP.</summary>
internal static class StoryStructureTestClient
{
    /// <summary>A story with the built-ins and the custom levels given after Beat, each named after its key.</summary>
    public static async Task<ProjectLevelsResponse> SaveCustom(HttpClient client, Guid story, params string[] custom)
    {
        var current = await Levels(client, story);
        return await Saved(await PutLevels(
            client,
            story,
            current.Version,
            [
                .. current.Levels.Where(level => level.Key is "arc" or "chapter" or "scene" or "beat").Select(Keep),
                .. custom.Select(key => current.Levels.FirstOrDefault(level => level.Key == key) is { } kept
                    ? Keep(kept)
                    : new ProjectLevelInput(null, key, char.ToUpperInvariant(key[0]) + key[1..], false)),
            ]));
    }

    /// <summary>A scene with these beats, and its beats' ids in order.</summary>
    public static async Task<(Guid Scene, List<Guid> Beats)> SceneWithBeats(
        HttpClient client, Guid universe, Guid story, string title, params string[] beats)
    {
        var scene = await CreateScene(client, universe, story, title);
        var saved = await SetBeats(client, universe, story, scene, beats);
        return (scene, [.. saved.Beats!.OrderBy(beat => beat.SortOrder).Select(beat => beat.Id)]);
    }

    public static Task<HttpResponseMessage> PostNode(
        HttpClient client, Guid owner, string level, Guid? beatId = null, Guid? parentId = null, int? place = null, string? title = null) =>
        client.PostAsJsonAsync($"/api/projects/{owner}/structure", new ProjectNodeRequest(level, parentId, title, Place: place, BeatId: beatId));

    public static async Task<ProjectNodeDetail> Node(
        HttpClient client, Guid owner, string level, Guid? beatId = null, Guid? parentId = null, int? place = null, string? title = null)
    {
        var response = await PostNode(client, owner, level, beatId, parentId, place, title);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<ProjectNodeDetail>())!;
    }

    public static Task<HttpResponseMessage> Move(HttpClient client, Guid owner, Guid node, int place, Guid? parentId = null, Guid? beatId = null) =>
        client.PostAsJsonAsync($"/api/projects/{owner}/structure/{node}/move", new ProjectNodeMove(place, parentId, beatId));

    /// <summary>Saves a scene's beats as given (an id keeps that beat, null adds one), everything else as it is.</summary>
    public static async Task<HttpResponseMessage> SaveBeats(
        HttpClient client, Guid universe, Guid story, Guid sceneId, params (Guid? Id, string Title)[] beats)
    {
        var path = $"{Story(universe, story)}/scenes/{sceneId}";
        var scene = (await client.GetFromJsonAsync<SceneResponse>(path))!;
        return await client.PutAsJsonAsync(path, new SceneRequest(
            scene.Title,
            scene.Summary,
            scene.Notes,
            scene.Pov?.EntityId,
            scene.Chronology,
            [.. scene.Entities.Select(entity => entity.EntityId)],
            scene.ChapterId,
            scene.Version,
            [.. beats.Select(beat => new SceneBeatInput(beat.Title, null, beat.Id))]));
    }

    /// <summary>The story's tree nodes as (title, beat, parent, place), roots and children in tree order.</summary>
    public static async Task<List<(string? Title, Guid? Beat, Guid? Parent, int Place)>> Rows(HttpClient client, Guid owner) =>
        [.. (await ProjectLevelTests.Tree(client, owner)).Nodes.Select(node => (node.Title, node.BeatId, node.ParentId, node.SortOrder))];
}
