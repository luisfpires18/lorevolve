using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Restore;

/// <summary>
/// One structure level a Writing story saved (since version 61, #616): the built-ins it keeps and its custom levels
/// after Beat. A story with none uses the Writing defaults.
/// </summary>
public sealed record BackupStoryLevel(
    Guid Id,
    Guid StoryId,
    string Key,
    string? Label,
    int SortOrder,
    bool IsOptional,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>
/// One custom-level node of a Writing story (since version 61, #616), flat: its story, the beat it sits under, and its
/// parent node (null directly under the beat), all by this file's own ids.
/// </summary>
public sealed record BackupStoryNode(
    Guid Id,
    Guid StoryId,
    Guid BeatId,
    Guid? ParentId,
    string Level,
    string? Title,
    string? Summary,
    string? Body,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    CanonStatus CanonStatus = CanonStatus.Draft);

/// <summary>The backup of the Writing stories' own levels and nodes (#616): export and restore.</summary>
internal static class BackupStoryStructure
{
    /// <summary>Every saved level of every story of this universe, by story then place.</summary>
    internal static async Task<IReadOnlyList<BackupStoryLevel>> ExportLevelsAsync(
        LorEvolveDbContext db,
        Guid universeId,
        CancellationToken cancellationToken) =>
        await db.Set<ProjectLevel>().AsNoTracking()
            .Where(level => level.Story!.UniverseId == universeId)
            .OrderBy(level => level.StoryId)
            .ThenBy(level => level.SortOrder)
            .Select(level => new BackupStoryLevel(
                level.Id,
                level.StoryId!.Value,
                level.Key,
                level.Label,
                level.SortOrder,
                level.IsOptional,
                level.CreatedAt,
                level.UpdatedAt))
            .ToListAsync(cancellationToken);

    /// <summary>Story nodes arrived at version 61 (#616) and their status at 63 (#598): an older file's nodes are Draft.</summary>
    internal static IReadOnlyList<BackupStoryNode>? NormalizeNodes(UniverseBackupPayload payload, int version) =>
        version >= 63 ? payload.StoryNodes
        : version < 61 ? []
        : payload.StoryNodes is null ? null
        : [.. payload.StoryNodes.Select(node => node is null ? null! : node with { CanonStatus = CanonStatus.Draft })];

    /// <summary>Every node of every story of this universe, flat, under scenes in the Trash included.</summary>
    internal static async Task<IReadOnlyList<BackupStoryNode>> ExportNodesAsync(
        LorEvolveDbContext db,
        Guid universeId,
        CancellationToken cancellationToken) =>
        await db.ProjectNodes.AsNoTracking()
            .Where(node => node.Story!.UniverseId == universeId)
            .OrderBy(node => node.StoryId)
            .ThenBy(node => node.BeatId)
            .ThenBy(node => node.ParentId)
            .ThenBy(node => node.SortOrder)
            .Select(node => new BackupStoryNode(
                node.Id,
                node.StoryId!.Value,
                node.BeatId!.Value,
                node.ParentId,
                node.Level,
                node.Title,
                node.Summary,
                node.Body,
                node.SortOrder,
                node.CreatedAt,
                node.UpdatedAt,
                node.CanonStatus))
            .ToListAsync(cancellationToken);

    /// <summary>Every id this file's story structure takes, for the restore's id map.</summary>
    internal static IEnumerable<Guid> Ids(UniverseBackupPayload payload) =>
        (payload.StoryLevels ?? []).Select(level => level.Id).Concat((payload.StoryNodes ?? []).Select(node => node.Id));

    /// <summary>The stories' levels, then their nodes, parents before children, every id through the restore's map.</summary>
    internal static void Restore(
        LorEvolveDbContext db,
        IReadOnlyList<BackupStoryLevel>? levels,
        IReadOnlyList<BackupStoryNode>? nodes,
        RestoreIdentity ids)
    {
        foreach (var level in levels ?? [])
        {
            db.Set<ProjectLevel>().Add(new ProjectLevel
            {
                Id = ids.Map(level.Id),
                StoryId = ids.Map(level.StoryId),
                Key = level.Key,
                Label = level.Label,
                SortOrder = level.SortOrder,
                IsOptional = level.IsOptional,
                CreatedAt = level.CreatedAt,
                UpdatedAt = level.UpdatedAt,
            });
        }

        var nodesById = (nodes ?? []).ToDictionary(node => node.Id);

        int Depth(BackupStoryNode node) =>
            node.ParentId is { } parentId && nodesById.TryGetValue(parentId, out var parent) ? 1 + Depth(parent) : 0;

        foreach (var node in nodesById.Values.OrderBy(Depth))
        {
            db.ProjectNodes.Add(new ProjectNode
            {
                Id = ids.Map(node.Id),
                StoryId = ids.Map(node.StoryId),
                BeatId = ids.Map(node.BeatId),
                ParentId = node.ParentId is { } parentId ? ids.Map(parentId) : null,
                Level = node.Level,
                Title = node.Title,
                Summary = node.Summary,
                Body = node.Body,
                SortOrder = node.SortOrder,
                CreatedAt = node.CreatedAt,
                UpdatedAt = node.UpdatedAt,
                Version = 1,
                CanonStatus = node.CanonStatus,
            });
        }
    }
}
