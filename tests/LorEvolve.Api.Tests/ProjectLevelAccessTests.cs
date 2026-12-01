using System.Net;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using LorEvolve.Api.Features.Universes;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;
using static LorEvolve.Api.Tests.ProjectLevelTests;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Every role on the levels routes (#615), outside the over-long universe access matrix: any member reads, the owner
/// and an Editor write (a Writing story's levels are not editable yet), a Reviewer or Viewer is refused 403, and an
/// outsider sees nothing. A refusal changes no row.
/// </summary>
public sealed class ProjectLevelAccessTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task Each_role_gets_the_answer_its_universe_role_allows()
    {
        var (owner, universe) = await SignedInWithUniverse(_factory, "lvlroles");
        var film = await NewProject(owner, universe.Id, ProjectKind.Film, "feature-film");
        var story = await CreateStory(owner, universe.Id, "Roles Tale");
        var clients = new Dictionary<Who, HttpClient> { [Who.Owner] = owner };

        foreach (var (who, role) in new[] { (Who.Editor, UniverseRole.Editor), (Who.Reviewer, UniverseRole.Reviewer), (Who.Viewer, UniverseRole.Viewer) })
        {
            var (client, userId) = await PublishingTestClient.Account(_factory, $"lvlroles-{who}".ToLowerInvariant());
            await CollaborationTestClient.Join(_factory, universe.Id, userId, role);
            clients[who] = client;
        }

        clients[Who.Outsider] = (await PublishingTestClient.Account(_factory, "lvlroles-outsider")).Client;

        foreach (var (who, client) in clients)
        {
            var mayWrite = who is Who.Owner or Who.Editor;

            if (who is Who.Outsider)
            {
                foreach (var id in new[] { film.Id, story })
                {
                    await CollaborationTestClient.AssertHidden(await client.GetAsync($"/api/projects/{id}/levels"), $"{who} GET {id}");
                    await CollaborationTestClient.AssertHidden(await PutLevels(client, id, "0000000000000000", new ProjectLevelInput(null, "act", null, false)), $"{who} PUT {id}");
                    await CollaborationTestClient.AssertHidden(await Restore(client, id, "0000000000000000"), $"{who} DELETE {id}");
                }

                continue;
            }

            var levels = await Levels(client, film.Id);
            Assert.True(levels.IsEditable);
            var storyLevels = await Levels(client, story);
            Assert.False(storyLevels.IsEditable);

            var put = await PutLevels(client, film.Id, levels.Version, [.. levels.Levels.Select(level => Keep(level) with { Label = $"{who} {level.Key}" })]);
            var restore = await Restore(client, film.Id, mayWrite ? (await Saved(put)).Version : levels.Version);
            var storyPut = await PutLevels(client, story, storyLevels.Version, [.. storyLevels.Levels.Select(Keep)]);
            var storyRestore = await Restore(client, story, storyLevels.Version);

            if (mayWrite)
            {
                await Saved(restore);
                await Conflict(storyPut, ProjectLevels.LevelsNotEditableCode);
                await Conflict(storyRestore, ProjectLevels.LevelsNotEditableCode);
            }
            else
            {
                await CollaborationTestClient.AssertDenied(put, $"{who} PUT");
                await CollaborationTestClient.AssertDenied(restore, $"{who} DELETE");
                await CollaborationTestClient.AssertDenied(storyPut, $"{who} story PUT");
                await CollaborationTestClient.AssertDenied(storyRestore, $"{who} story DELETE");
            }
        }

        await PlotTestClient.WithDb(_factory, async db =>
            Assert.False(await db.Set<ProjectLevel>().AnyAsync(level => level.ProjectId == film.Id || level.ProjectId == story)));
    }
}
