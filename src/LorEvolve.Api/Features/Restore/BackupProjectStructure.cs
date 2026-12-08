using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Restore;

/// <summary>
/// One node of a project's structure (since version 51, #290), flat, naming its parent node (null for a root) by this
/// file's own ids. Which levels may sit where is the project format's rules (<see cref="Projects.ProjectStructures"/>).
/// Since version 54 (#295) a panel's script and a page's or panel's picture; the picture's
/// <see cref="BackupFieldImage.FieldDefinitionId"/> is the node's own id. Since version 63 (#598) its status; since
/// version 64 (#665) the lore entry it names, which must be an entry of this file.
/// </summary>
public sealed record BackupProjectNode(
    Guid Id,
    Guid ProjectId,
    Guid? ParentId,
    string Level,
    string? Title,
    string? Summary,
    string? Body,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    string? Dialogue = null,
    string? Caption = null,
    string? Sfx = null,
    string? Notes = null,
    BackupFieldImage? Image = null,
    CanonStatus CanonStatus = CanonStatus.Draft,
    Guid? CanonEntityId = null);

/// <summary>
/// One structure level a project saved (since version 60, #614): its key, its label (null for the built-in word), its
/// place and whether a parent may skip it. A project with none uses its format's defaults.
/// </summary>
public sealed record BackupProjectLevel(
    Guid Id,
    Guid ProjectId,
    string Key,
    string? Label,
    int SortOrder,
    bool IsOptional,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>
/// The backup of a project's authored structure: its nodes (#290) and its saved levels (#614), exported, normalized
/// and restored here so the large backup files do not grow.
/// </summary>
internal static class BackupProjectStructure
{
    /// <summary>Every structure node of every project of this universe, flat (version 51, #290).</summary>
    internal static async Task<IReadOnlyList<BackupProjectNode>> ExportNodesAsync(
        LorEvolveDbContext db,
        Guid universeId,
        Dictionary<Guid, ProjectNodeImage> nodeImages,
        CancellationToken cancellationToken) =>
        [.. (await db.ProjectNodes.AsNoTracking()
            .Where(node => node.Project!.UniverseId == universeId)
            .OrderBy(node => node.ProjectId)
            .ThenBy(node => node.ParentId)
            .ThenBy(node => node.SortOrder)
            .Select(node => new BackupProjectNode(
                node.Id,
                node.ProjectId!.Value,
                node.ParentId,
                node.Level,
                node.Title,
                node.Summary,
                node.Body,
                node.SortOrder,
                node.CreatedAt,
                node.UpdatedAt,
                node.Dialogue,
                node.Caption,
                node.Sfx,
                node.Notes,
                null,
                node.CanonStatus,
                // Only a link to an entry this file holds (Trash included): an erased entry's id would fail the restore.
                node.CanonEntityId != null
                    && db.Entities.Any(entity => entity.Id == node.CanonEntityId && entity.UniverseId == universeId)
                    ? node.CanonEntityId
                    : null))
            .ToListAsync(cancellationToken))
            .Select(node => nodeImages.TryGetValue(node.Id, out var image)
                ? node with
                {
                    Image = new BackupFieldImage(
                        node.Id,
                        image.FileName,
                        image.ContentType,
                        image.Width,
                        image.Height,
                        image.ByteSize,
                        BackupArchive.NodeImageMediaPathFor(node.Id, image.ContentType),
                        new BackupImageCrop(image.CropX, image.CropY, image.CropWidth, image.CropHeight)),
                }
                : node)];

    /// <summary>Every saved structure level of every project of this universe, by project then place (version 60, #614).</summary>
    internal static async Task<IReadOnlyList<BackupProjectLevel>> ExportLevelsAsync(
        LorEvolveDbContext db,
        Guid universeId,
        CancellationToken cancellationToken) =>
        await db.Set<ProjectLevel>().AsNoTracking()
            .Where(level => level.Project!.UniverseId == universeId)
            .OrderBy(level => level.ProjectId)
            .ThenBy(level => level.SortOrder)
            .Select(level => new BackupProjectLevel(
                level.Id,
                level.ProjectId!.Value,
                level.Key,
                level.Label,
                level.SortOrder,
                level.IsOptional,
                level.CreatedAt,
                level.UpdatedAt))
            .ToListAsync(cancellationToken);

    // Structure nodes arrived at version 51 (#290): an older file has none, even when it carries some.
    // A panel's script and a page's or panel's picture arrived at version 54 (#295).
    // A node's status arrived at version 63 (#598): an older file's nodes are Draft, even when they carry one.
    // A node's lore link arrived at version 64 (#665): an older file's nodes name none.
    internal static IReadOnlyList<BackupProjectNode>? NormalizeNodes(UniverseBackupPayload payload, int version) =>
        version >= 64 || payload.ProjectNodes is null
            ? payload.ProjectNodes
            : version >= 51
                ? [.. payload.ProjectNodes.Select(node => node is null
                    ? null!
                    : version >= 63
                        ? node with { CanonEntityId = null }
                        : version >= 54
                            ? node with { CanonStatus = CanonStatus.Draft, CanonEntityId = null }
                            : node with { Dialogue = null, Caption = null, Sfx = null, Notes = null, Image = null, CanonStatus = CanonStatus.Draft, CanonEntityId = null })]
                : null;

    /// <summary>
    /// Below version 64 a legacy panel's link was no key, so an erased entry left its id in the file (#688). Such a link
    /// reads as no link, as the startup backfill reads it. Null items stay, for validation to report.
    /// </summary>
    internal static IReadOnlyList<BackupProjectSeason>? NormalizeSeasons(UniverseBackupPayload payload, int version)
    {
        if (version >= 64 || payload.ProjectSeasons is null)
        {
            return payload.ProjectSeasons;
        }

        var entries = (payload.Entities ?? []).Where(entry => entry is not null).Select(entry => entry.Id).ToHashSet();

        BackupProjectPanel Panel(BackupProjectPanel panel) =>
            panel?.CanonEntityId is { } shown && !entries.Contains(shown) ? panel with { CanonEntityId = null } : panel!;

        BackupProjectPage Page(BackupProjectPage page) =>
            page?.Panels is null ? page! : page with { Panels = [.. page.Panels.Select(Panel)] };

        BackupProjectEpisode Episode(BackupProjectEpisode episode) =>
            episode?.Pages is null ? episode! : episode with { Pages = [.. episode.Pages.Select(Page)] };

        return [.. payload.ProjectSeasons.Select(season =>
            season?.Episodes is null ? season! : season with { Episodes = [.. season.Episodes.Select(Episode)] })];
    }

    /// <summary>Saved levels arrived at version 60 (#614): an older file has none, even when it carries some.</summary>
    internal static IReadOnlyList<BackupProjectLevel>? NormalizeLevels(UniverseBackupPayload payload, int version) =>
        version >= 60 ? payload.ProjectLevels : [];

    // The projects' structure nodes (version 51, #290), parents before children so every parent row exists first.
    internal static void RestoreNodes(LorEvolveDbContext db, IReadOnlyList<BackupProjectNode>? nodes, RestoreIdentity ids)
    {
        var nodesById = (nodes ?? []).ToDictionary(node => node.Id);

        int Depth(BackupProjectNode node) =>
            node.ParentId is { } parentId && nodesById.TryGetValue(parentId, out var parent) ? 1 + Depth(parent) : 0;

        foreach (var node in nodesById.Values.OrderBy(Depth))
        {
            db.ProjectNodes.Add(new ProjectNode
            {
                Id = ids.Map(node.Id),
                ProjectId = ids.Map(node.ProjectId),
                ParentId = node.ParentId is { } parentId ? ids.Map(parentId) : null,
                Level = node.Level,
                Title = node.Title,
                Summary = node.Summary,
                Body = node.Body,
                Dialogue = node.Dialogue,
                Caption = node.Caption,
                Sfx = node.Sfx,
                Notes = node.Notes,
                SortOrder = node.SortOrder,
                CreatedAt = node.CreatedAt,
                UpdatedAt = node.UpdatedAt,
                Version = 1,
                CanonStatus = node.CanonStatus,
                CanonEntityId = node.CanonEntityId is { } shown ? ids.Map(shown) : null,
            });
        }
    }

    /// <summary>
    /// The projects' saved levels (version 60, #614), after their projects, before the nodes that use them; then the
    /// Writing stories' levels and custom nodes (version 61, #616). One save inserts them all, parents first.
    /// </summary>
    internal static void RestoreLevels(LorEvolveDbContext db, UniverseBackupPayload payload, RestoreIdentity ids)
    {
        BackupStoryStructure.Restore(db, payload.StoryLevels, payload.StoryNodes, ids);

        foreach (var level in payload.ProjectLevels ?? [])
        {
            db.Set<ProjectLevel>().Add(new ProjectLevel
            {
                Id = ids.Map(level.Id),
                ProjectId = ids.Map(level.ProjectId),
                Key = level.Key,
                Label = level.Label,
                SortOrder = level.SortOrder,
                IsOptional = level.IsOptional,
                CreatedAt = level.CreatedAt,
                UpdatedAt = level.UpdatedAt,
            });
        }
    }
}
