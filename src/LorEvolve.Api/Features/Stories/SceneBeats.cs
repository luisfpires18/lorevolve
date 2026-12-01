using LorEvolve.Api.Common;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.ProjectEntities;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Stories;

/// <summary>
/// A scene save's beats (ADR 0070, #616). Without ids, beats match by place as they always have. With ids, a kept beat
/// keeps its row wherever it moves, so the custom-level nodes anchored to it move with it. A save that would remove a
/// beat holding such nodes is refused with counts, and nothing changes.
/// </summary>
internal static class SceneBeats
{
    /// <summary>
    /// Makes the scene's beats exactly <paramref name="wanted"/>, in that order, and says whether anything changed. Null
    /// leaves them as they are. The scene's beats must be loaded. Refused: an unknown id, or a removed beat with nodes.
    /// </summary>
    public static async Task<(bool Changed, IResult? Refused)> ApplyAsync(
        LorEvolveDbContext db,
        Scene scene,
        IReadOnlyList<SceneBeatInput>? wanted,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (wanted is null)
        {
            return (false, null);
        }

        var current = scene.Beats.OrderBy(beat => beat.SortOrder).ToList();
        var byId = wanted.Any(beat => beat.Id is not null);
        var byIdRows = current.ToDictionary(beat => beat.Id);

        for (var index = 0; index < wanted.Count; index++)
        {
            if (wanted[index].Id is { } id && !byIdRows.ContainsKey(id))
            {
                return (false, Problems.Field($"beats[{index}].id", "This beat is not part of this scene."));
            }
        }

        var listed = wanted.Where(beat => beat.Id is not null).Select(beat => beat.Id!.Value).ToHashSet();
        var removed = byId
            ? [.. current.Where(beat => !listed.Contains(beat.Id))]
            : current.Skip(wanted.Count).ToList();

        if (removed.Count > 0 && await HeldAsync(db, [.. removed.Select(beat => beat.Id)], cancellationToken) is { Count: > 0 } held)
        {
            return (false, ProjectLevels.StructureConflict(held));
        }

        return (byId ? await ById(db, scene, current, wanted, removed, now, cancellationToken) : ByPlace(scene, current, wanted, now), null);
    }

    /// <summary>Per custom level, how many nodes sit on these beats.</summary>
    private static async Task<IReadOnlyDictionary<string, int>> HeldAsync(
        LorEvolveDbContext db,
        List<Guid> beatIds,
        CancellationToken cancellationToken) =>
        await db.ProjectNodes
            .Where(node => node.BeatId != null && beatIds.Contains(node.BeatId.Value))
            .GroupBy(node => node.Level)
            .ToDictionaryAsync(group => group.Key, group => group.Count(), StringComparer.Ordinal, cancellationToken);

    /// <summary>The first keeps its row and takes the first title, and so on; extras are added at the end or removed
    /// from it, so no two rows ever reach for the same place in one save.</summary>
    private static bool ByPlace(Scene scene, List<SceneBeat> current, IReadOnlyList<SceneBeatInput> wanted, DateTime now)
    {
        var changed = current.Count != wanted.Count;

        for (var index = 0; index < wanted.Count; index++)
        {
            var (title, note) = (StoryValidation.Normalize(wanted[index].Title)!, StoryValidation.Normalize(wanted[index].Note));

            if (index < current.Count)
            {
                changed |= Edit(current[index], title, note, now);
            }
            else
            {
                Add(scene, title, note, index, now);
            }
        }

        foreach (var extra in current.Skip(wanted.Count))
        {
            scene.Beats.Remove(extra);
        }

        return changed;
    }

    /// <summary>
    /// Rows match by id; id-less entries are new and unlisted rows go. A reorder first moves every row of the scene to
    /// a negative place in one statement, so the unique (SceneId, SortOrder) index never sees two rows on one place and
    /// EF never sees a cycle among the updates.
    /// </summary>
    private static async Task<bool> ById(
        LorEvolveDbContext db,
        Scene scene,
        List<SceneBeat> current,
        IReadOnlyList<SceneBeatInput> wanted,
        List<SceneBeat> removed,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var rows = current.ToDictionary(beat => beat.Id);
        var moves = wanted.Select((beat, index) => (beat, index))
            .Any(pair => pair.beat.Id is { } id && rows[id].SortOrder != pair.index);
        var added = wanted.Any(beat => beat.Id is null);
        var changed = removed.Count > 0 || moves || added;

        // A new row may take the place a removed one leaves, so that shifts too.
        moves |= removed.Count > 0 && added;

        if (moves)
        {
            await db.SceneBeats
                .Where(beat => beat.SceneId == scene.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(beat => beat.SortOrder, beat => -1 - beat.SortOrder), cancellationToken);

            // EF orders its writes by the unique index from the values it last read: tell it where the rows are now.
            foreach (var beat in current)
            {
                db.Entry(beat).Property(row => row.SortOrder).OriginalValue = -1 - beat.SortOrder;
            }
        }

        for (var index = 0; index < wanted.Count; index++)
        {
            var (title, note) = (StoryValidation.Normalize(wanted[index].Title)!, StoryValidation.Normalize(wanted[index].Note));

            if (wanted[index].Id is not { } id)
            {
                Add(scene, title, note, index, now);
                continue;
            }

            var beat = rows[id];
            changed |= Edit(beat, title, note, now);
            beat.SortOrder = index;
        }

        foreach (var gone in removed)
        {
            scene.Beats.Remove(gone);
        }

        return changed;
    }

    private static bool Edit(SceneBeat beat, string title, string? note, DateTime now)
    {
        if (beat.Title == title && beat.Note == note)
        {
            return false;
        }

        (beat.Title, beat.Note, beat.UpdatedAt) = (title, note, now);
        return true;
    }

    // No id here: a new row added through a tracked scene is only inserted when its key is left to EF.
    private static void Add(Scene scene, string title, string? note, int index, DateTime now) =>
        scene.Beats.Add(new SceneBeat
        {
            SceneId = scene.Id,
            Title = title,
            Note = note,
            SortOrder = index,
            CreatedAt = now,
            UpdatedAt = now,
        });
}
