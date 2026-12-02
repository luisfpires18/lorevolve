using System.Net.Http.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Auth;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// AddProjectNodeCanonStatus (#598) walked over a real SQLite file: Down drops the column and keeps every node, and Up
/// gives every node that existed before it Draft (1), including one written without the column.
/// </summary>
public sealed class ProjectNodeStatusMigrationTests : IDisposable
{
    /// <summary>The migration immediately before this one.</summary>
    private const string Before = "20261201151513_AddEntityTypeTombstones";

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "lorevolve-node-status-migration", Guid.NewGuid().ToString("n"));

    private string DataSource => Path.Combine(_directory, "lorevolve.db");

    private const string Nodes = """SELECT "Id" || '|' || "ProjectId" || '|' || IFNULL("ParentId", '') || '|' || "Level" || '|' || IFNULL("Title", '') || '|' || "SortOrder" || '|' || "Version" AS Value FROM "ProjectNodes" ORDER BY "Id" """;

    [Fact]
    public async Task Down_keeps_every_node_and_up_reads_them_all_as_draft()
    {
        Directory.CreateDirectory(_directory);

        await using (var host = new FileHost(DataSource))
        {
            var client = host.CreateHttpsClient();
            (await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest("user-nsmigrate", "user-nsmigrate@example.test", $"m-{Guid.NewGuid():n}")))
                .EnsureSuccessStatusCode();
            var u = (await CreateUniverse(client, "Status migration")).Id;
            var film = await PostJson<ProjectDetail>(client, "/api/projects", new ProjectRequest("Film", ProjectKind.Film, ProjectLifecycle.Active, null, null, u, null, "feature-film"));
            var act = await PostJson<ProjectNodeDetail>(client, $"/api/projects/{film.Id}/structure", new ProjectNodeRequest("act", Title: "One"));
            await PostJson<ProjectNodeDetail>(client, $"/api/projects/{film.Id}/structure", new ProjectNodeRequest("scene", act.Id, "Open"));
        }

        SqliteConnection.ClearAllPools();

        List<string> before;

        await using (var db = Context())
        {
            // Canon on one row first, so Up visibly resets it rather than reading what was there.
            await db.Database.ExecuteSqlRawAsync("""UPDATE "ProjectNodes" SET "CanonStatus" = 2 WHERE "Level" = 'act'""");
            before = await Strings(db, Nodes);
            Assert.Equal(2, before.Count);

            await db.GetService<IMigrator>().MigrateAsync(Before);

            Assert.Equal(before, await Strings(db, Nodes));
            Assert.Equal(["0"], await Strings(db, """SELECT CAST(COUNT(*) AS TEXT) AS Value FROM pragma_table_info('ProjectNodes') WHERE name = 'CanonStatus'"""));
            Assert.Empty(await Strings(db, "SELECT \"table\" AS Value FROM pragma_foreign_key_check"));

            // A node written by the older schema, which has no status to give.
            await db.Database.ExecuteSqlRawAsync(
                """INSERT INTO "ProjectNodes" ("Id", "ProjectId", "Level", "Title", "SortOrder", "CreatedAt", "UpdatedAt", "Version") SELECT {0}, "ProjectId", 'act', 'Two', 1, '2026-12-01', '2026-12-01', 1 FROM "ProjectNodes" LIMIT 1""",
                Guid.NewGuid().ToString().ToUpperInvariant());
            before = await Strings(db, Nodes);
        }

        SqliteConnection.ClearAllPools();

        await using (var db = Context())
        {
            await db.GetService<IMigrator>().MigrateAsync();

            Assert.False(db.Database.HasPendingModelChanges());
            Assert.Equal(before, await Strings(db, Nodes));
            Assert.Equal(["1", "1", "1"], await Strings(db, """SELECT CAST("CanonStatus" AS TEXT) AS Value FROM "ProjectNodes" ORDER BY "Id" """));
            Assert.Empty(await Strings(db, "SELECT \"table\" AS Value FROM pragma_foreign_key_check"));
        }
    }

    private LorEvolveDbContext Context() =>
        new(new DbContextOptionsBuilder<LorEvolveDbContext>().UseSqlite($"Data Source={DataSource}").Options);

    private static async Task<List<string>> Strings(LorEvolveDbContext db, string sql) =>
        await db.Database.SqlQueryRaw<string>(sql).ToListAsync();

    /// <summary>The real host on the file, outside Development, so startup migrates it the way a deployment does.</summary>
    private sealed class FileHost(string dataSource) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Staging");
            builder.UseSetting($"ConnectionStrings:{DatabaseSetup.ConnectionStringName}", $"Data Source={dataSource}");
            builder.UseSetting("Media:Provider", "InMemory");
        }

        public HttpClient CreateHttpsClient() => CreateClient(
            new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();

        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // A handle Windows has not let go of yet; the directory is under the temp root and named for this run.
        }
    }
}
