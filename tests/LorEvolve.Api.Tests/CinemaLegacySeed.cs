using LorEvolve.Api.Features.ProjectEntities;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Legacy Film and Series rows written straight to the database (#670): their routes are gone. "First" holds "Opening"
/// and "Second"; "Later" holds "Third"; "Empty" holds none.
/// </summary>
internal static class CinemaLegacySeed
{
    public static readonly DateTime Created = new(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc);

    public static readonly DateTime Updated = new(2025, 4, 5, 6, 7, 8, DateTimeKind.Utc);

    public sealed record Seeded(Guid First, Guid Later, Guid Empty, Guid Opening, Guid Second, Guid Third);

    public static async Task<Seeded> Write(LorEvolveApiFactory factory, Guid projectId)
    {
        var ids = new Seeded(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await WithDb(factory, async db =>
        {
            ProjectSeason Season(Guid id, string name, int order, params ProjectEpisode[] episodes) => new()
            {
                Id = id,
                ProjectId = projectId,
                Name = name,
                Summary = $"{name} summary",
                SortOrder = order,
                CreatedAt = Created,
                UpdatedAt = Updated,
                Episodes = [.. episodes],
            };

            ProjectEpisode Episode(Guid id, string title, int order) => new()
            {
                Id = id,
                Title = title,
                Synopsis = $"{title} synopsis",
                Script = $"{title} script",
                SortOrder = order,
                CreatedAt = Created,
                UpdatedAt = Updated,
                Version = 3,
            };

            // Written out of order on purpose: the places say the order, not the rows.
            db.ProjectSeasons.AddRange(
                Season(ids.Empty, "Empty", 2),
                Season(ids.Later, "Later", 1, Episode(ids.Third, "Third", 0)),
                Season(ids.First, "First", 0, Episode(ids.Second, "Second", 1), Episode(ids.Opening, "Opening", 0)));

            await db.SaveChangesAsync();
        });

        return ids;
    }
}
