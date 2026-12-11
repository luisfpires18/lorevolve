using System.Net.Http.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LorEvolve.Api.Tests;

/// <summary>
/// The MCP migration (ADR 0046) walked down and up over a real SQLite file: additive - five new tables and nothing else
/// touched - with a connection gone when its universe or account goes, and a rollback that drops exactly what it added.
/// </summary>
public sealed class McpConnectionMigrationTests : IDisposable
{
    private const string Password = "Test-password-123!";

    /// <summary>The migration immediately before MCP.</summary>
    private const string Before = "20261014124009_AddSuggestedChanges";

    private static readonly string[] Added = ["McpConnections", "OpenIddictApplications", "OpenIddictAuthorizations", "OpenIddictScopes", "OpenIddictTokens"];

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "lorevolve-mcp-migration", Guid.NewGuid().ToString("n"));

    private string DataSource => Path.Combine(_directory, "lorevolve.db");

    [Fact]
    public async Task The_tables_are_added_beside_everything_else_and_removed_cleanly()
    {
        Directory.CreateDirectory(_directory);
        Guid universeId;
        await using (var host = new FileHost(DataSource))
        {
            var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
            (await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest("user-mcpmig", "mcpmig@example.test", Password))).EnsureSuccessStatusCode();
            universeId = (await PlotTestClient.CreateUniverse(client, "Migrated world")).Id;
            await PlotTestClient.CreateEntity(client, universeId, "Kept");
        }

        SqliteConnection.ClearAllPools();

        string before;
        await using (var db = Context())
        {
            Assert.Equal(Added, await Tables(db));
            Assert.Equal(
                ["Id", "AuthorizationId", "ClientId", "UserId", "UniverseId", "CreatedAt", "LastUsedAt", "CanPropose", "CanProposeSchema"],
                await Strings(db, "SELECT name AS Value FROM pragma_table_info('McpConnections') ORDER BY cid"));
            Assert.Equal(
                ["AspNetUsers CASCADE", "Universes CASCADE"],
                await Strings(db, "SELECT \"table\" || ' ' || on_delete AS Value FROM pragma_foreign_key_list('McpConnections') ORDER BY \"table\""));

            before = await Fingerprint(db);
            await db.GetService<IMigrator>().MigrateAsync(Before);
            Assert.Empty(await Tables(db));
            Assert.Equal(before, await Fingerprint(db));
        }

        SqliteConnection.ClearAllPools();

        await using (var db = Context())
        {
            await db.GetService<IMigrator>().MigrateAsync();
            Assert.False(db.Database.HasPendingModelChanges());
            Assert.Equal(Added, await Tables(db));
            Assert.Equal(before, await Fingerprint(db));

            // A connection to the universe goes when the universe does.
            var userId = (await Strings(db, "SELECT Id AS Value FROM AspNetUsers"))[0];
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO McpConnections (Id, AuthorizationId, ClientId, UserId, UniverseId, CreatedAt) VALUES ({0}, 'auth-1', 'client-1', {1}, {2}, '2026-10-19 00:00:00')",
                Guid.NewGuid().ToString().ToUpperInvariant(), userId, universeId.ToString().ToUpperInvariant());
            await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON; DELETE FROM Universes WHERE Id = {0}", universeId.ToString().ToUpperInvariant());
            Assert.Equal(0, await db.McpConnections.CountAsync());
        }
    }

    private LorEvolveDbContext Context() => new(new DbContextOptionsBuilder<LorEvolveDbContext>().UseSqlite($"Data Source={DataSource}").Options);

    private static async Task<List<string>> Tables(LorEvolveDbContext db) =>
        await Strings(db, "SELECT name AS Value FROM sqlite_master WHERE type = 'table' AND (name LIKE 'OpenIddict%' OR name = 'McpConnections') ORDER BY name");

    /// <summary>Everything that was there before: every table but the new ones (and the later type groups), with its row count.</summary>
    private static async Task<string> Fingerprint(LorEvolveDbContext db)
    {
        var tables = await Strings(db, "SELECT name AS Value FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'OpenIddict%' AND name <> 'McpConnections' AND name NOT LIKE 'EntityTypeGroup%' AND name NOT LIKE 'AiChange%' AND name NOT LIKE 'EntityEra%' AND name NOT LIKE 'EntityProgression%' AND name <> 'RelationshipPeriods' AND name NOT LIKE 'EntityForm%' AND name NOT LIKE 'EntityAbilit%' AND name NOT LIKE 'EntityAppearance%' AND name <> 'EntityFieldSections' AND name <> 'EntityPrivateNotes' AND name <> 'KnowledgeRecords' AND name <> 'AdminAuditRecords' AND name <> 'UniverseMaps' AND name <> 'MapPins' AND name <> 'MapCalibrations' AND name <> 'AiChangeMedia' AND name <> 'McpUniverseAliases' AND name <> 'FeedbackReports' AND name <> 'UniverseAiHelpOff' AND name NOT LIKE 'IdeaBoard%' AND name <> 'ChapterArcs' AND name <> 'SceneBeats' AND name NOT LIKE 'PlotBeat%' AND name <> 'IdeaPlotBeatReferences' AND name <> 'CreativeProjects' AND name NOT LIKE 'ProjectSeason%' AND name NOT LIKE 'Cinema%' AND name NOT LIKE 'ComicCollection%' AND name <> 'ProjectNodeImages' AND name NOT LIKE 'ProjectEpisode%' AND name NOT LIKE 'ProjectPage%' AND name NOT LIKE 'ProjectPanel%' AND name NOT LIKE 'TypeTemplate%' AND name NOT LIKE 'LoreSystem%' AND name NOT LIKE 'SystemRule%' AND name <> 'SystemMachines' AND name <> 'SystemStates' AND name <> 'SystemTransitions' AND name NOT LIKE 'WorldLogicFinding%' AND name NOT LIKE 'SemanticFinding%' AND name <> 'EntityFieldImages' AND name <> 'EntityFieldAudios' AND name <> 'ProjectNodes' AND name <> 'ProjectLevels' AND name <> 'EntityTypeTombstones' AND name NOT LIKE 'sqlite_%' AND name NOT LIKE '%SearchIndex%' AND name <> '__EFMigrationsHistory' AND name <> 'StoryCovers' AND name <> 'ProjectCovers' ORDER BY name");
        var parts = new List<string>();
        foreach (var table in tables)
        {
            parts.Add($"{table}:{(await Strings(db, $"SELECT COUNT(*) || '' AS Value FROM \"{table}\""))[0]}");
        }

        return string.Join(",", parts);
    }

    private static async Task<List<string>> Strings(LorEvolveDbContext db, string sql) => await db.Database.SqlQueryRaw<string>(sql).ToListAsync();

    /// <summary>The real host on the file, outside Development, so startup migrates it the way a deployment does.</summary>
    private sealed class FileHost(string dataSource) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Staging");
            builder.UseSetting($"ConnectionStrings:{DatabaseSetup.ConnectionStringName}", $"Data Source={dataSource}");
            builder.UseSetting("Media:Provider", "InMemory");
        }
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
