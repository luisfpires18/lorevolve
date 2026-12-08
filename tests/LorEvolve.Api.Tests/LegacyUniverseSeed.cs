using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using static LorEvolve.Api.Tests.ComicCollectionTests;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// One universe as it stood before M16 (#688): a story, a Series, a Film, a Film that already has two act nodes, a Comic
/// with a live, a trashed and an erased panel link, and a Game; beside it, another owner's universe. Every row of the
/// converted projects has a label (its title, else its text) used once in the universe, so a restore's new ids can be
/// matched to the file's.
///
/// Fixtures/LegacyUniverse/pre-m16-universe.json is this universe's export taken once, before any backfill: the
/// archive's document with formatVersion 59, without projectLevels, storyLevels, storyNodes, entityTypeTombstones and
/// without each node's canonStatus and canonEntityId, one row per line. The third panel keeps its dangling id.
/// </summary>
internal static class LegacyUniverseSeed
{
    private static readonly DateTime Start = new(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc);

    public sealed record Seeded(
        HttpClient Client,
        Guid Universe,
        Guid Series,
        Guid Film,
        Guid ActFilm,
        Guid Comic,
        Guid Game,
        Guid OtherUniverse,
        Guid OtherFilm,
        Guid Live,
        Guid Trashed,
        Guid ErasedPanel);

    public static async Task<Seeded> Write(LorEvolveApiFactory factory, string tag)
    {
        // The MCP consent flow needs a browser that follows no redirect.
        var (client, _) = await McpTestClient.NewBrowser(factory, tag);
        var universe = (await PublishingTestClient.CreateUniverse(client, $"Mixed {tag}")).Id;

        var story = await CreateStory(client, universe, "The long road");
        var arc = await CreateArc(client, universe, story, "Departure", "Arc description", "Arc notes");
        var chapter = await CreateChapter(client, universe, story, "Leaving");
        await MoveChapterToArc(client, universe, story, chapter, arc.Id);
        var scene = await CreateScene(client, universe, story, "At the gate", chapter);
        await SetBeats(client, universe, story, scene, "Knock", "Answer");
        await ManuscriptTestClient.WriteManuscript(client, universe, story, scene, "The gate was shut.\n\nNobody answered.");

        var series = (await Project(client, universe, "Show", ProjectKind.Series, null)).Id;
        var film = (await Project(client, universe, "Movie", ProjectKind.Film, null)).Id;
        var actFilm = (await Project(client, universe, "Epic", ProjectKind.Film, "feature-film")).Id;
        await Node(client, actFilm, "act", "Setup");
        await Node(client, actFilm, "act", "Payoff");
        var comic = (await Project(client, universe, "Book", ProjectKind.Comic, null)).Id;

        var game = (await Project(client, universe, "Play", ProjectKind.Game, null)).Id;
        var type = await PostJson<ProjectEntityTypeResponse>(
            client, $"/api/projects/{game}/entity-types", new ProjectEntityTypeRequest("Unit", null, null, null));
        await PostJson<ProjectEntitySummary>(client, $"/api/projects/{game}/entities", new ProjectEntityRequest(type.Id, "Scout", null));

        var live = await CreateEntity(client, universe, "Mara");
        var trashed = await CreateEntity(client, universe, "Old keeper");
        var erasedPanel = Guid.NewGuid();
        var rows = 0;

        // Each row its own dates, so a swapped date shows.
        DateTime Made() => Start.AddHours(++rows);

        ProjectEpisode Episode(string title, int order)
        {
            var made = Made();
            return new()
            {
                Id = Guid.NewGuid(),
                Title = title,
                Synopsis = $"{title} synopsis",
                Script = $"{title} script",
                SortOrder = order,
                CreatedAt = made,
                UpdatedAt = made.AddDays(30),
                Version = 3,
            };
        }

        ProjectSeason Season(Guid project, string name, int order, params ProjectEpisode[] episodes)
        {
            var made = Made();
            return new()
            {
                Id = Guid.NewGuid(),
                ProjectId = project,
                Name = name,
                Summary = $"{name} summary",
                SortOrder = order,
                CreatedAt = made,
                UpdatedAt = made.AddDays(30),
                Episodes = [.. episodes],
            };
        }

        ProjectPanel Panel(Guid id, Guid entry, int order)
        {
            var made = Made();
            return new()
            {
                Id = id,
                Description = $"Panel {order}",
                Dialogue = $"Line {order}",
                CanonEntityId = entry,
                SortOrder = order,
                CreatedAt = made,
                UpdatedAt = made.AddDays(30),
            };
        }

        ProjectPage Page(Guid episode, string name, int order, params ProjectPanel[] panels)
        {
            var made = Made();
            return new()
            {
                Id = Guid.NewGuid(),
                EpisodeId = episode,
                Name = name,
                Notes = $"{name} notes",
                SortOrder = order,
                CreatedAt = made,
                UpdatedAt = made.AddDays(30),
                Panels = [.. panels],
            };
        }

        await WithDb(factory, async db =>
        {
            (await db.Entities.FindAsync(trashed))!.DeletedAt = Start;

            var opening = Episode("Issue one", 0);

            // Written out of order on purpose: the places say the order, not the rows.
            db.ProjectSeasons.AddRange(
                Season(series, "Season two", 1, Episode("Return", 0)),
                Season(series, "Season one", 0, Episode("Second", 1), Episode("Pilot", 0)),
                Season(film, "Cold open", 0, Episode("Rooftop", 0), Episode("Alley", 1)),
                Season(actFilm, "Chase", 0, Episode("Bridge", 0)),
                Season(comic, "Volume one", 0, Episode("Issue two", 1), opening));
            db.ProjectPages.AddRange(
                Page(opening.Id, "Quiet page", 1),
                Page(
                    opening.Id,
                    "Splash",
                    0,
                    Panel(Guid.NewGuid(), live, 0),
                    Panel(Guid.NewGuid(), trashed, 1),
                    Panel(erasedPanel, Guid.NewGuid(), 2)));

            await db.SaveChangesAsync();
        });

        var other = await SignedIn(factory, $"other-{tag}");
        var elsewhere = (await CreateUniverse(other, $"Elsewhere {tag}")).Id;
        var tale = await CreateStory(other, elsewhere, "Another tale");
        await CreateScene(other, elsewhere, tale, "Another scene");
        var otherFilm = (await Project(other, elsewhere, "Their film", ProjectKind.Film, null)).Id;
        await Node(other, otherFilm, "sequence", "Their sequence");

        return new(client, universe, series, film, actFilm, comic, game, elsewhere, otherFilm, live, trashed, erasedPanel);
    }

    /// <summary>The older backup file, zipped as a restore takes it.</summary>
    public static byte[] FixtureArchive() =>
        RestoreTestClient.Zip([new(BackupArchive.DocumentPath, File.ReadAllBytes(FixturePath))]);

    public static string FixturePath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "LegacyUniverse", "pre-m16-universe.json");

    public static UniverseBackupPayload FixturePayload() => RestoreTestClient.BackupOf(FixtureArchive()).Payload;
}
