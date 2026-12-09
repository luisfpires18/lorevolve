using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Restore;

/// <summary>
/// The legacy season, episode, page and panel rows of a backup (#145, #147). A Series or a Film keeps them; a Comic's
/// are converted before the restore commits (#666), so the two succeed or fail together.
/// </summary>
internal sealed partial class UniverseRestore
{
    private void AddLegacyStructure(UniverseBackupPayload payload, RestoreIdentity ids)
    {
        // The projects' seasons and episodes (version 41, #145), after the projects they belong to.
        foreach (var season in payload.ProjectSeasons ?? [])
        {
            db.ProjectSeasons.Add(new ProjectSeason
            {
                Id = ids.Map(season.Id),
                ProjectId = ids.Map(season.ProjectId),
                Name = season.Name,
                Summary = season.Summary,
                SortOrder = season.SortOrder,
                CreatedAt = season.CreatedAt,
                UpdatedAt = season.UpdatedAt,
            });

            foreach (var episode in season.Episodes ?? [])
            {
                db.ProjectEpisodes.Add(new ProjectEpisode
                {
                    Id = ids.Map(episode.Id),
                    SeasonId = ids.Map(season.Id),
                    Title = episode.Title,
                    Synopsis = episode.Synopsis,
                    Script = episode.Script,
                    SortOrder = episode.SortOrder,
                    CreatedAt = episode.CreatedAt,
                    UpdatedAt = episode.UpdatedAt,
                    Version = 1,
                });

                // A comic chapter's pages and panels (version 43, #147). A panel's lore link is mapped like every
                // other reference, so it names the restored entry rather than the one in the file.
                foreach (var page in episode.Pages ?? [])
                {
                    db.ProjectPages.Add(new ProjectPage
                    {
                        Id = ids.Map(page.Id),
                        EpisodeId = ids.Map(episode.Id),
                        Name = page.Name,
                        Notes = page.Notes,
                        SortOrder = page.SortOrder,
                        CreatedAt = page.CreatedAt,
                        UpdatedAt = page.UpdatedAt,
                    });

                    foreach (var panel in page.Panels ?? [])
                    {
                        db.ProjectPanels.Add(new ProjectPanel
                        {
                            Id = ids.Map(panel.Id),
                            PageId = ids.Map(page.Id),
                            Description = panel.Description,
                            Dialogue = panel.Dialogue,
                            CanonEntityId = panel.CanonEntityId is { } shown ? ids.Map(shown) : null,
                            SortOrder = panel.SortOrder,
                            CreatedAt = panel.CreatedAt,
                            UpdatedAt = panel.UpdatedAt,
                        });
                    }
                }
            }
        }
    }

    private async Task ConvertLegacyComicsAsync(Guid universeId, CancellationToken cancellationToken)
    {
        var comics = await db.CreativeProjects.AsNoTracking()
            .Where(project => project.UniverseId == universeId && project.Kind == ProjectKind.Comic)
            .ToListAsync(cancellationToken);

        foreach (var comic in comics)
        {
            await ComicLegacyConversion.ConvertProjectAsync(db, comic, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
