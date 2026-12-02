using LorEvolve.Api.Data;
using LorEvolve.Api.Features.ProjectEntities;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Reading;

/// <summary>The nodes of a story's custom levels for a story read (#617).</summary>
internal static class StoryNodeReader
{
    /// <summary>How many custom-level nodes a story read lists.</summary>
    public const int NodeLimit = 80;

    /// <summary>
    /// A story's live custom-level nodes in order, summaries cut, no body text. The built-in levels are already the arcs,
    /// chapters, scenes and beats of the story read, so they are not repeated; a node under a scene in the Trash is hidden.
    /// </summary>
    public static async Task<List<StoryNodeReading>> ReadAsync(LorEvolveDbContext db, Guid storyId, CancellationToken cancellationToken) =>
        (await db.ProjectNodes.AsNoTracking()
            .Where(node => node.StoryId == storyId && node.Beat!.Scene!.DeletedAt == null)
            .OrderBy(node => node.BeatId).ThenBy(node => node.ParentId).ThenBy(node => node.SortOrder)
            .Select(node => new StoryNodeReading(node.Id, node.ParentId, node.BeatId!.Value, node.Level, node.Title, node.Summary, node.SortOrder, node.CanonStatus))
            .ToListAsync(cancellationToken))
        .Where(node => !ProjectLevels.WritingKeys.Contains(node.Level))
        .Select(node => node with { Summary = ReadingText.Cut(node.Summary, UniverseReader.OutlineLength) })
        .ToList();
}
