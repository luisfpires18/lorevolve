using System.Net.Http.Json;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Auth;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using LorEvolve.Api.Features.Stories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using static LorEvolve.Api.Tests.PlotTestClient;
using static LorEvolve.Api.Tests.ProjectLevelEndpointTests;
using static LorEvolve.Api.Tests.StoryStructureTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// AddStoryStructureLevels (#616) walked over a real SQLite file: it rebuilds ProjectNodes and ProjectLevels, so every
/// project row and every story, arc, chapter, scene and beat must come through Up and Down untouched; Down drops the
/// story-owned rows, which have no project to keep them under, and nothing else.
/// </summary>
public sealed class StoryStructureMigrationTests : IDisposable
{
    /// <summary>The migration immediately before this one: levels and nodes belong to projects only.</summary>
    private const string Before = "20261201090248_AddProjectLevels";

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "lorevolve-story-structure-migration", Guid.NewGuid().ToString("n"));

    private string DataSource => Path.Combine(_directory, "lorevolve.db");

    /// <summary>The rows that must survive, read with the columns both schemas have.</summary>
    private static readonly string[] Kept =
    [
        """SELECT "Id" || '|' || "ProjectId" || '|' || IFNULL("ParentId", '') || '|' || "Level" || '|' || IFNULL("Title", '') || '|' || "SortOrder" AS Value FROM "ProjectNodes" WHERE "ProjectId" IS NOT NULL ORDER BY "Id" """,
        """SELECT "Id" || '|' || "ProjectId" || '|' || "Key" || '|' || IFNULL("Label", '') || '|' || "SortOrder" || '|' || "IsOptional" AS Value FROM "ProjectLevels" WHERE "ProjectId" IS NOT NULL ORDER BY "Id" """,
        """SELECT "Id" || '|' || "Title" || '|' || "Version" AS Value FROM "Stories" ORDER BY "Id" """,
        """SELECT "Id" || '|' || "Title" || '|' || "SortOrder" AS Value FROM "PlotArcs" ORDER BY "Id" """,
        """SELECT "Id" || '|' || "Title" || '|' || "SortOrder" AS Value FROM "Chapters" ORDER BY "Id" """,
        """SELECT "Id" || '|' || "Title" || '|' || IFNULL("ChapterId", '') || '|' || "SortOrder" AS Value FROM "Scenes" ORDER BY "Id" """,
        """SELECT "Id" || '|' || "SceneId" || '|' || "Title" || '|' || "SortOrder" AS Value FROM "SceneBeats" ORDER BY "Id" """,
        """SELECT "SceneId" || '|' || length("Content") AS Value FROM "SceneManuscripts" ORDER BY "SceneId" """,
    ];

    [Fact]
    public async Task Up_and_down_keep_every_project_and_story_row_and_down_drops_only_story_owned_rows()
    {
        Directory.CreateDirectory(_directory);

        await using (var host = new FileHost(DataSource))
        {
            var client = host.CreateHttpsClient();
            (await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest("user-ssmigrate", "user-ssmigrate@example.test", $"m-{Guid.NewGuid():n}")))
                .EnsureSuccessStatusCode();
            var u = (await CreateUniverse(client, "Structure migration")).Id;

            var film = await PostJson<ProjectDetail>(client, "/api/projects", new ProjectRequest("Film", ProjectKind.Film, ProjectLifecycle.Active, null, null, u, null, "feature-film"));
            var filmLevels = await Levels(client, film.Id);
            await Saved(await PutLevels(client, film.Id, filmLevels.Version, [.. filmLevels.Levels.Select(Keep), new ProjectLevelInput(null, "speech", "Speech", true)]));
            var act = await PostJson<ProjectNodeDetail>(client, $"/api/projects/{film.Id}/structure", new ProjectNodeRequest("act", Title: "One"));
            await PostJson<ProjectNodeDetail>(client, $"/api/projects/{film.Id}/structure", new ProjectNodeRequest("scene", act.Id, "Open"));

            var story = await CreateStory(client, u, "Kept");
            await CreateArc(client, u, story, "Rise");
            var chapter = await CreateChapter(client, u, story, "Start");
            var scene = await CreateScene(client, u, story, "Hall", chapter);
            var beats = (await SetBeats(client, u, story, scene, "Arrive", "Leave")).Beats!;
            await ManuscriptTestClient.WriteManuscript(client, u, story, scene, "Rain on the roof.");
            await SaveCustom(client, story, "speech");
            await Node(client, story, "speech", beats[0].Id, title: "Hello");
        }

        SqliteConnection.ClearAllPools();

        List<List<string>> before;

        await using (var db = Context())
        {
            before = await Dump(db);
            Assert.Equal(1, await db.ProjectNodes.CountAsync(node => node.StoryId != null));
            Assert.Equal(5, await db.Set<ProjectLevel>().CountAsync(level => level.StoryId != null));

            await db.GetService<IMigrator>().MigrateAsync(Before);

            Assert.Equal(before, await Dump(db));
            Assert.Equal(["0"], await Strings(db, """SELECT CAST(COUNT(*) AS TEXT) AS Value FROM pragma_table_info('ProjectNodes') WHERE name IN ('StoryId', 'BeatId')"""));
            Assert.Equal(["1|1"], await Strings(db, """SELECT (SELECT "notnull" FROM pragma_table_info('ProjectNodes') WHERE name = 'ProjectId') || '|' || (SELECT "notnull" FROM pragma_table_info('ProjectLevels') WHERE name = 'ProjectId') AS Value"""));
            Assert.Equal(["2|5"], await Strings(db, """SELECT (SELECT COUNT(*) FROM "ProjectNodes") || '|' || (SELECT COUNT(*) FROM "ProjectLevels") AS Value"""));
            Assert.Empty(await Strings(db, "SELECT \"table\" AS Value FROM pragma_foreign_key_check"));
        }

        SqliteConnection.ClearAllPools();

        await using (var db = Context())
        {
            await db.GetService<IMigrator>().MigrateAsync();

            Assert.False(db.Database.HasPendingModelChanges());
            Assert.Equal(before, await Dump(db));
            Assert.Empty(await Strings(db, "SELECT \"table\" AS Value FROM pragma_foreign_key_check"));
            Assert.Equal(
                ["CreativeProjects CASCADE", "ProjectNodes CASCADE", "SceneBeats CASCADE", "Stories CASCADE"],
                await Strings(db, """SELECT "table" || ' ' || on_delete AS Value FROM pragma_foreign_key_list('ProjectNodes') ORDER BY "table" """));

            // A row with no owner, or a story row with no beat, is refused by the check constraints.
            var projectId = await Strings(db, """SELECT "ProjectId" AS Value FROM "ProjectNodes" LIMIT 1""");
            await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(
                """INSERT INTO "ProjectNodes" ("Id", "Level", "SortOrder", "CreatedAt", "UpdatedAt", "Version") VALUES ({0}, 'act', 9, '2026-12-01', '2026-12-01', 1)""",
                Guid.NewGuid().ToString().ToUpperInvariant()));
            await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(
                """INSERT INTO "ProjectLevels" ("Id", "ProjectId", "StoryId", "Key", "SortOrder", "IsOptional", "CreatedAt", "UpdatedAt") SELECT {0}, {1}, "Id", 'extra', 9, 0, '2026-12-01', '2026-12-01' FROM "Stories" LIMIT 1""",
                Guid.NewGuid().ToString().ToUpperInvariant(),
                projectId[0]));
        }
    }

    private static async Task<List<List<string>>> Dump(LorEvolveDbContext db)
    {
        var dump = new List<List<string>>();
        foreach (var query in Kept)
        {
            dump.Add(await Strings(db, query));
        }

        Assert.All(dump.Take(7), rows => Assert.NotEmpty(rows));
        return dump;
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
