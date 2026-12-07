using System.Net.Http.Json;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.ComicCollectionTests;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.RestoreTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>Restoring a backup that still holds legacy Comic rows (#666).</summary>
public sealed class ComicLegacyRestoreTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Fact]
    public async Task Legacy_rows_in_a_file_restore_as_nodes_and_volumes()
    {
        var client = await SignedIn(_factory, "legacyrestore");
        var u = (await PublishingTestClient.CreateUniverse(client, "Old world")).Id;
        var comic = await Project(client, u, "Old comic", ProjectKind.Comic, null);
        await ComicLegacySeed.Write(_factory, client, u, comic.Id, erased: false);

        var restored = await RestoreArchive(client, await RawArchive(client, u), "Old world restored");

        var project = await ProjectOf(restored.Id);
        await WithDb(_factory, async db =>
        {
            Assert.False(await db.ProjectSeasons.AnyAsync(season => season.ProjectId == project));
            var nodes = await db.ProjectNodes.AsNoTracking().Where(node => node.ProjectId == project).ToListAsync();
            Assert.Equal(
                ["Opening", "Second", "Third"],
                nodes.Where(node => node.ParentId == null).OrderBy(node => node.SortOrder).Select(node => node.Title));
            Assert.Equal(3, nodes.Count(node => node.Level == "panel"));

            // The links name the restored entries, the trashed one too.
            var linked = nodes.Where(node => node.CanonEntityId != null).Select(node => node.CanonEntityId!.Value).ToList();
            Assert.Equal(2, await db.Entities.CountAsync(entity => entity.UniverseId == restored.Id && linked.Contains(entity.Id)));
            Assert.Equal(2, linked.Count);

            Assert.Equal(
                ["First", "Later", "Empty"],
                await db.ComicCollections.Where(volume => volume.ProjectId == project).OrderBy(volume => volume.SortOrder)
                    .Select(volume => volume.Name).ToListAsync());
        });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("one-shot")]
    public async Task A_converted_comic_round_trips(string? format)
    {
        var client = await SignedIn(_factory, $"legacytrip{format?.Length ?? 0}");
        var u = (await PublishingTestClient.CreateUniverse(client, "Trip world")).Id;
        var comic = await Project(client, u, "Old comic", ProjectKind.Comic, format);
        await ComicLegacySeed.Write(_factory, client, u, comic.Id, erased: false);
        var once = await RestoreArchive(client, await RawArchive(client, u), "Trip once");

        var twice = await RestoreArchive(client, await RawArchive(client, once.Id), "Trip twice");

        Assert.Equal(await Shape(once.Id), await Shape(twice.Id));
    }

    [Fact]
    public async Task A_restore_whose_conversion_fails_restores_nothing()
    {
        var client = await SignedIn(_factory, "legacyrestorefail");
        var u = (await PublishingTestClient.CreateUniverse(client, "Broken world")).Id;
        var comic = await Project(client, u, "Old comic", ProjectKind.Comic, "manga");
        await ComicLegacySeed.Write(_factory, client, u, comic.Id, erased: false);
        var archive = await RawArchive(client, u);
        var before = await Universes();

        _factory.Commands.FailWhen = command => command.CommandText.Contains("DELETE FROM \"ProjectSeasons\"", StringComparison.Ordinal);
        try
        {
            var failed = await Record.ExceptionAsync(() => RestoreArchive(client, archive, "Broken world restored"));
            Assert.NotNull(failed);
        }
        finally
        {
            _factory.Commands.FailWhen = null;
        }

        Assert.Equal(before, await Universes());
    }

    private async Task<int> Universes()
    {
        var count = 0;
        await WithDb(_factory, async db => count = await db.Universes.CountAsync());
        return count;
    }

    private async Task<Guid> ProjectOf(Guid universeId)
    {
        var id = Guid.Empty;
        await WithDb(_factory, async db => id = await db.CreativeProjects
            .Where(project => project.UniverseId == universeId).Select(project => project.Id).SingleAsync());
        return id;
    }

    /// <summary>The comic's levels, nodes and Volumes without their ids, which every restore remints.</summary>
    private async Task<string> Shape(Guid universeId)
    {
        var project = await ProjectOf(universeId);
        var shape = "";
        await WithDb(_factory, async db =>
        {
            var levels = await db.Set<ProjectLevel>().Where(level => level.ProjectId == project).OrderBy(level => level.SortOrder)
                .Select(level => $"{level.Key} {level.IsOptional}").ToListAsync();
            var nodes = await db.ProjectNodes.AsNoTracking().Where(node => node.ProjectId == project)
                .Select(node => $"{node.Level} {node.Title} {node.Body} {node.Parent!.Title} {node.SortOrder} {node.CanonEntityId != null}")
                .ToListAsync();
            var volumes = await db.ComicCollections.Where(volume => volume.ProjectId == project).OrderBy(volume => volume.SortOrder)
                .Select(volume => $"{volume.Name} {volume.Summary} {volume.Entries.Count}").ToListAsync();
            Assert.Equal(7, nodes.Count);
            shape = string.Join('\n', levels.Concat(nodes.Order(StringComparer.Ordinal)).Concat(volumes));
        });
        return shape;
    }
}
