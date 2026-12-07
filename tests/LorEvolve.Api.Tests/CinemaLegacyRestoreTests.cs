using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;
using static LorEvolve.Api.Tests.ComicCollectionTests;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.RestoreTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>Restoring a backup that still holds legacy Film and Series rows (#670).</summary>
public sealed class CinemaLegacyRestoreTests(LorEvolveApiFactory factory) : IClassFixture<LorEvolveApiFactory>
{
    private readonly LorEvolveApiFactory _factory = factory;

    [Theory]
    [InlineData(ProjectKind.Series)]
    [InlineData(ProjectKind.Film)]
    public async Task Legacy_rows_in_a_file_restore_as_nodes(ProjectKind kind)
    {
        var client = await SignedIn(_factory, $"cinemarestore{kind}");
        var u = (await PublishingTestClient.CreateUniverse(client, "Old world")).Id;
        var project = await Project(client, u, "Old", kind, null);
        await CinemaLegacySeed.Write(_factory, project.Id);

        var restored = await RestoreArchive(client, await RawArchive(client, u), "Old world restored");

        await WithDb(_factory, async db =>
        {
            var id = await ProjectOf(db, restored.Id);
            Assert.False(await db.ProjectSeasons.AnyAsync(season => season.ProjectId == id));
            var nodes = await db.ProjectNodes.AsNoTracking().Where(node => node.ProjectId == id).ToListAsync();
            var roots = nodes.Where(node => node.ParentId == null).OrderBy(node => node.SortOrder).ToList();
            Assert.Equal(["First", "Later", "Empty"], roots.Select(node => node.Title));
            Assert.Equal(
                [("Opening", "Opening script"), ("Second", "Second script")],
                nodes.Where(node => node.ParentId == roots[0].Id).OrderBy(node => node.SortOrder)
                    .Select(node => (node.Title!, node.Body!)));
        });
    }

    [Fact]
    public async Task A_conversion_that_fails_does_not_fail_the_restore()
    {
        var client = await SignedIn(_factory, "cinemarestorefail");
        var u = (await PublishingTestClient.CreateUniverse(client, "Broken world")).Id;
        var film = await Project(client, u, "Old film", ProjectKind.Film, null);
        await CinemaLegacySeed.Write(_factory, film.Id);
        var archive = await RawArchive(client, u);

        _factory.Commands.FailWhen = command => command.CommandText.Contains("DELETE FROM \"ProjectSeasons\"", StringComparison.Ordinal);
        Guid restored;
        try
        {
            restored = (await RestoreArchive(client, archive, "Broken world restored")).Id;
        }
        finally
        {
            _factory.Commands.FailWhen = null;
        }

        await WithDb(_factory, async db =>
        {
            var id = await ProjectOf(db, restored);
            Assert.Equal(3, await db.ProjectSeasons.CountAsync(season => season.ProjectId == id));
            Assert.False(await db.ProjectNodes.AnyAsync(node => node.ProjectId == id));
        });
    }

    private static Task<Guid> ProjectOf(Data.LorEvolveDbContext db, Guid universeId) =>
        db.CreativeProjects.Where(project => project.UniverseId == universeId).Select(project => project.Id).SingleAsync();
}
