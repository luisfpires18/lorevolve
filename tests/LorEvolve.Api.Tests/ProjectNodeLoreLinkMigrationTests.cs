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
/// AddProjectNodeCanonEntity (#665) walked over a real SQLite file: Down drops the column and keeps every node, and Up
/// gives every node that existed before it no link, including one written without the column.
/// </summary>
public sealed class ProjectNodeLoreLinkMigrationTests : IDisposable
{
    /// <summary>The migration immediately before this one.</summary>
    private const string Before = "20261201155803_AddProjectNodeCanonStatus";

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "lorevolve-node-lore-migration", Guid.NewGuid().ToString("n"));

    private string DataSource => Path.Combine(_directory, "lorevolve.db");

    private const string Nodes = """SELECT "Id" || '|' || "ProjectId" || '|' || IFNULL("ParentId", '') || '|' || "Level" || '|' || IFNULL("Title", '') || '|' || "SortOrder" || '|' || "Version" || '|' || "CanonStatus" AS Value FROM "ProjectNodes" ORDER BY "Id" """;

    [Fact]
    public async Task Down_keeps_every_node_and_up_reads_them_all_with_no_link()
    {
        Directory.CreateDirectory(_directory);

        await using (var host = new FileHost(DataSource))
        {
            var client = host.CreateHttpsClient();
            (await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest("user-nlmigrate", "user-nlmigrate@example.test", $"m-{Guid.NewGuid():n}")))
                .EnsureSuccessStatusCode();
            var u = (await CreateUniverse(client, "Lore link migration")).Id;
            var lore = await CreateEntity(client, u, "Alenna Vance");
            var comic = await PostJson<ProjectDetail>(client, "/api/projects", new ProjectRequest("Comic", ProjectKind.Comic, ProjectLifecycle.Active, null, null, u, null, "one-shot"));
            var page = await PostJson<ProjectNodeDetail>(client, $"/api/projects/{comic.Id}/structure", new ProjectNodeRequest("page", Title: "One"));
            var panel = await PostJson<ProjectNodeDetail>(client, $"/api/projects/{comic.Id}/structure", new ProjectNodeRequest("panel", page.Id, "Close"));
            (await client.PutAsJsonAsync($"/api/projects/{comic.Id}/structure/{panel.Id}", new ProjectNodeUpdate("Close", null, null, panel.Version, CanonEntityId: lore)))
                .EnsureSuccessStatusCode();
        }

        SqliteConnection.ClearAllPools();

        List<string> before;

        await using (var db = Context())
        {
            before = await Strings(db, Nodes);
            Assert.Equal(2, before.Count);
            Assert.Equal(["1"], await Strings(db, """SELECT CAST(COUNT(*) AS TEXT) AS Value FROM "ProjectNodes" WHERE "CanonEntityId" IS NOT NULL"""));

            await db.GetService<IMigrator>().MigrateAsync(Before);

            Assert.Equal(before, await Strings(db, Nodes));
            Assert.Equal(["0"], await Strings(db, """SELECT CAST(COUNT(*) AS TEXT) AS Value FROM pragma_table_info('ProjectNodes') WHERE name = 'CanonEntityId'"""));
            Assert.Empty(await Strings(db, "SELECT \"table\" AS Value FROM pragma_foreign_key_check"));

            // A node written by the older schema, which has no link to give.
            await db.Database.ExecuteSqlRawAsync(
                """INSERT INTO "ProjectNodes" ("Id", "ProjectId", "Level", "Title", "SortOrder", "CreatedAt", "UpdatedAt", "Version", "CanonStatus") SELECT {0}, "ProjectId", 'page', 'Two', 1, '2026-12-02', '2026-12-02', 1, 1 FROM "ProjectNodes" LIMIT 1""",
                Guid.NewGuid().ToString().ToUpperInvariant());
            before = await Strings(db, Nodes);
        }

        SqliteConnection.ClearAllPools();

        await using (var db = Context())
        {
            await db.GetService<IMigrator>().MigrateAsync();

            Assert.False(db.Database.HasPendingModelChanges());
            Assert.Equal(before, await Strings(db, Nodes));
            Assert.Equal(["0"], await Strings(db, """SELECT CAST(COUNT(*) AS TEXT) AS Value FROM "ProjectNodes" WHERE "CanonEntityId" IS NOT NULL"""));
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
