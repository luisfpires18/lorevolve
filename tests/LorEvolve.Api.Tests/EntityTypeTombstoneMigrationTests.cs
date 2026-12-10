using System.Net.Http.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Auth;
using LorEvolve.Api.Features.Lore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Type tombstones (<c>AddEntityTypeTombstones</c>, #638), walked down, up and down again over a real SQLite file. One new
/// table and nothing else touched: EntityTypes is never rebuilt, so its triggers and every other index survive the
/// rollback, and a tombstone lives and dies with its type.
/// </summary>
public sealed class EntityTypeTombstoneMigrationTests : IDisposable
{
    /// <summary>The migration immediately before tombstones.</summary>
    private const string Before = "20261201125603_AddStoryStructureLevels";

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "lorevolve-type-tombstone-migration", Guid.NewGuid().ToString("n"));

    private string DataSource => Path.Combine(_directory, "lorevolve.db");

    [Fact]
    public async Task Rolled_back_and_forward_only_the_tombstone_table_moves_and_a_tombstone_goes_with_its_type()
    {
        Directory.CreateDirectory(_directory);

        await using (var host = new FileHost(DataSource))
        {
            var client = host.CreateHttpsClient();
            (await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest("user-tombmigrate", "user-tombmigrate@example.test", $"m-{Guid.NewGuid():n}")))
                .EnsureSuccessStatusCode();
            var universe = (await PlotTestClient.CreateUniverse(client, "Tombstone migrate")).Id;
            await PlotTestClient.CreateEntity(client, universe, "Kept");
        }

        SqliteConnection.ClearAllPools();

        List<string> indexes;
        List<string> triggers;
        int types;

        await using (var db = Context())
        {
            indexes = await Strings(db, "SELECT name || ' on ' || tbl_name AS Value FROM sqlite_master WHERE type = 'index' AND name IS NOT NULL ORDER BY name");
            triggers = await Strings(db, "SELECT name AS Value FROM sqlite_master WHERE type = 'trigger' ORDER BY name");
            types = await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM \"EntityTypes\"").SingleAsync();
            Assert.Contains("sqlite_autoindex_EntityTypeTombstones_1 on EntityTypeTombstones", indexes);

            for (var round = 0; round < 2; round++)
            {
                await db.GetService<IMigrator>().MigrateAsync(Before);

                Assert.Empty(await Strings(db, "SELECT name AS Value FROM sqlite_master WHERE name = 'EntityTypeTombstones'"));
                Assert.Equal(
                    indexes.Where(name => !name.EndsWith(" on EntityTypeTombstones", StringComparison.Ordinal) && !name.EndsWith(" on EntityFieldAudios", StringComparison.Ordinal)),
                    await Strings(db, "SELECT name || ' on ' || tbl_name AS Value FROM sqlite_master WHERE type = 'index' AND name IS NOT NULL ORDER BY name"));
                Assert.Equal(triggers, await Strings(db, "SELECT name AS Value FROM sqlite_master WHERE type = 'trigger' ORDER BY name"));
                Assert.Equal(types, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM \"EntityTypes\"").SingleAsync());

                await db.GetService<IMigrator>().MigrateAsync();

                Assert.False(db.Database.HasPendingModelChanges());
                Assert.Equal(indexes, await Strings(db, "SELECT name || ' on ' || tbl_name AS Value FROM sqlite_master WHERE type = 'index' AND name IS NOT NULL ORDER BY name"));
                Assert.Equal(triggers, await Strings(db, "SELECT name AS Value FROM sqlite_master WHERE type = 'trigger' ORDER BY name"));
            }
        }

        SqliteConnection.ClearAllPools();

        await using (var db = Context())
        {
            // A tombstone needs its type.
            db.EntityTypeTombstones.Add(new EntityTypeTombstone { EntityTypeId = Guid.NewGuid(), OriginalName = "Orphan", DeletedAt = DateTime.UtcNow });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();

            // And goes with it: a type no entry uses, so nothing else refuses the delete.
            var type = new EntityType
            {
                UniverseId = await db.Universes.Select(universe => universe.Id).SingleAsync(),
                Name = "Spare",
            };
            db.EntityTypes.Add(type);
            await db.SaveChangesAsync();
            db.EntityTypeTombstones.Add(new EntityTypeTombstone { EntityTypeId = type.Id, OriginalName = "Spare", DeletedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
            Assert.Equal(1, await db.EntityTypeTombstones.CountAsync());
            await db.Database.ExecuteSqlRawAsync("DELETE FROM \"EntityTypes\" WHERE \"Id\" = {0}", type.Id.ToString().ToUpperInvariant());
            Assert.Equal(0, await db.EntityTypeTombstones.CountAsync());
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

        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
