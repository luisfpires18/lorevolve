using System.Net.Http.Json;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using static LorEvolve.Api.Tests.PlotTestClient;

namespace LorEvolve.Api.Tests;

/// <summary>
/// Legacy Comic rows written straight to the database (#666): their routes are gone. "First" holds chapters "Opening"
/// (one page, three panels: linked, trashed link, erased link) and "Second"; "Later" holds "Third"; "Empty" holds none.
/// </summary>
internal static class ComicLegacySeed
{
    public static readonly DateTime Created = new(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc);

    public static readonly DateTime Updated = new(2025, 4, 5, 6, 7, 8, DateTimeKind.Utc);

    public sealed record Seeded(
        Guid First, Guid Later, Guid Empty,
        Guid Opening, Guid Second, Guid Third,
        Guid Page, Guid LinkedPanel, Guid TrashedPanel, Guid ErasedPanel,
        Guid Live, Guid Trashed);

    /// <param name="erased">False leaves the third panel unlinked: a backup of an erased link is refused as it stands.</param>
    public static async Task<Seeded> Write(
        LorEvolveApiFactory factory, HttpClient client, Guid universeId, Guid projectId, bool erased = true)
    {
        var live = await Entry(client, universeId, $"Live {projectId:N}");
        var trashed = await Entry(client, universeId, $"Trashed {projectId:N}");
        var ids = new Seeded(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            live, trashed);

        await WithDb(factory, async db =>
        {
            (await db.Entities.FindAsync(trashed))!.DeletedAt = Updated;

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

            ProjectPanel Panel(Guid id, Guid? entry, int order) => new()
            {
                Id = id,
                Description = $"Panel {order}",
                Dialogue = $"Line {order}",
                CanonEntityId = entry,
                SortOrder = order,
                CreatedAt = Created,
                UpdatedAt = Updated,
            };

            // Written out of order on purpose: the places say the order, not the rows.
            db.ProjectSeasons.AddRange(
                Season(ids.Empty, "Empty", 2),
                Season(ids.Later, "Later", 1, Episode(ids.Third, "Third", 0)),
                Season(ids.First, "First", 0, Episode(ids.Second, "Second", 1), Episode(ids.Opening, "Opening", 0)));
            db.ProjectPages.Add(new ProjectPage
            {
                Id = ids.Page,
                EpisodeId = ids.Opening,
                Name = "Splash",
                Notes = "Page notes",
                SortOrder = 0,
                CreatedAt = Created,
                UpdatedAt = Updated,
                Panels =
                [
                    Panel(ids.LinkedPanel, live, 0),
                    Panel(ids.TrashedPanel, trashed, 1),
                    Panel(ids.ErasedPanel, erased ? Guid.NewGuid() : null, 2),
                ],
            });

            await db.SaveChangesAsync();
        });

        return ids;
    }

    private static async Task<Guid> Entry(HttpClient client, Guid universeId, string name)
    {
        var types = (await client.GetFromJsonAsync<List<EntityTypeResponse>>($"/api/universes/{universeId}/entity-types"))!;
        var response = await client.PostAsJsonAsync(
            $"/api/universes/{universeId}/entities",
            new EntityRequest(types.First(type => type.Name == "Character").Id, name, null, CanonStatus.Canon, null, null, null));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<EntityDetail>())!.Id;
    }
}
