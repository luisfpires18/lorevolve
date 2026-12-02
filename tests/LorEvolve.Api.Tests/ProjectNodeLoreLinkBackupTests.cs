using System.Net.Http.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using LorEvolve.Api.Features.Restore;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelTests;
using static LorEvolve.Api.Tests.RestoreTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// A structure node's lore link in a universe backup (#665, format 64): it round trips onto the restored entry, a format
/// 63 file restores every node with none, a link to an erased entry is exported as none and the file restores, and a
/// file whose link names no entry of the file is refused.
/// </summary>
public sealed class ProjectNodeLoreLinkBackupTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task A_link_round_trips_and_a_format_63_file_restores_with_none()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "nodelorebackup");
        var comic = await NewProject(client, universe.Id, ProjectKind.Comic, "one-shot");
        var page = await Add(client, comic.Id, "page");
        var panel = await Add(client, comic.Id, "panel", page.Id);
        var lore = await CreateEntity(client, universe.Id, "Alenna Vance");
        await Link(client, comic.Id, panel, lore);

        var archive = await RawArchive(client, universe.Id);
        Assert.Equal(64, BackupOf(archive).FormatVersion);
        Assert.Equal(lore, BackupOf(archive).Payload.ProjectNodes!.Single(node => node.Level == "panel").CanonEntityId);

        var restored = await RestoreArchive(client, archive, "Lore restored");
        Assert.Equal(("panel", "Alenna Vance"), Assert.Single(await LinksOf(restored.Id)));

        var older = await RestoreArchive(client, Downgrade(archive, 63), "Lore older");
        Assert.Empty(await LinksOf(older.Id));
        await WithDb(_factory, async db =>
            Assert.Equal(2, await db.ProjectNodes.CountAsync(node => node.Project!.UniverseId == older.Id)));

        var refusal = await Refused(await Validate(client, Rewrite(archive, root =>
            Payload(root)["projectNodes"]!.AsArray().Single(node => (string?)node!["level"] == "panel")!["canonEntityId"] = Guid.NewGuid())));
        Assert.Contains(BackupIssueCodes.MissingReference, refusal.IssueCodes);
    }

    [Fact]
    public async Task A_link_to_an_erased_entry_is_exported_as_none_and_the_file_restores()
    {
        var (client, universe) = await SignedInWithUniverse(_factory, "nodeloreerased");
        var comic = await NewProject(client, universe.Id, ProjectKind.Comic, "one-shot");
        var panel = await Add(client, comic.Id, "panel", (await Add(client, comic.Id, "page")).Id);
        var lore = await CreateEntity(client, universe.Id, "Gone Soon");
        await Link(client, comic.Id, panel, lore);

        await WithDb(_factory, async db =>
        {
            await db.Entities.IgnoreQueryFilters().Where(entity => entity.Id == lore).ExecuteDeleteAsync();
        });

        var archive = await RawArchive(client, universe.Id);
        Assert.All(BackupOf(archive).Payload.ProjectNodes!, node => Assert.Null(node.CanonEntityId));

        var restored = await RestoreArchive(client, archive, "Lore erased");
        Assert.Empty(await LinksOf(restored.Id));
    }

    private static async Task Link(HttpClient client, Guid comic, ProjectNodeDetail node, Guid lore)
    {
        var response = await client.PutAsJsonAsync(
            $"/api/projects/{comic}/structure/{node.Id}",
            new ProjectNodeUpdate(null, null, null, node.Version, CanonEntityId: lore));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Each linked node of the universe's projects, as its level and the name of the entry it names there.</summary>
    private async Task<List<(string Level, string? Name)>> LinksOf(Guid universeId)
    {
        var links = new List<(string, string?)>();
        await WithDb(_factory, async db =>
        {
            foreach (var node in await db.ProjectNodes.AsNoTracking()
                .Where(node => node.Project!.UniverseId == universeId && node.CanonEntityId != null)
                .ToListAsync())
            {
                links.Add((node.Level, await db.Entities.AsNoTracking()
                    .Where(entity => entity.Id == node.CanonEntityId && entity.UniverseId == universeId)
                    .Select(entity => entity.Name)
                    .SingleOrDefaultAsync()));
            }
        });
        return links;
    }
}
