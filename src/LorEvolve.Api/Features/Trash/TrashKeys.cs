using System.Security.Claims;
using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Selection;
using LorEvolve.Api.Features.Universes;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Features.Trash;

/// <summary>One Trash row's identity: its kind and its id. Two kinds can share an id, so they are two rows.</summary>
public sealed record TrashKey(TrashItemKind Kind, Guid Id, string Name);

public sealed record TrashKeysResponse(IReadOnlyList<TrashKey> Items, int TotalCount);

/// <summary>
/// Every row of the universe's Trash as kind, id and name, with no page: what Select all reads. It asks the same question
/// the Trash list asks of each kind (what was itself thrown away, in this universe) but only for the columns a selection
/// needs, and in the list's order. Gated like the list, by Manage Trash. <c>TrashKeysTests</c> holds it to the list for
/// every kind, so the two cannot drift.
/// </summary>
internal static class TrashKeys
{
    internal static async Task<IResult> ListAsync(
        Guid universeId,
        ClaimsPrincipal principal,
        LorEvolveDbContext db,
        CancellationToken cancellationToken)
    {
        if (await UniverseAccess.DenyAsync(db, universeId, principal, UniverseCapability.ManageTrash, cancellationToken) is { } denied)
        {
            return denied;
        }

        var rows = new List<Row>();

        // Past the lore-only filter, scoped by universe: a project's entries go to the same Trash as the lore's (#551).
        rows.AddRange(await db.Entities.AsNoTracking().IgnoreQueryFilters()
            .Where(entity => entity.UniverseId == universeId && entity.DeletedAt != null)
            .Select(entity => new Row(TrashItemKind.Entry, entity.Id, entity.Name, entity.DeletedAt!.Value))
            .ToListAsync(cancellationToken));
        rows.AddRange(await db.Stories.AsNoTracking()
            .Where(story => story.UniverseId == universeId && story.DeletedAt != null)
            .Select(story => new Row(TrashItemKind.Story, story.Id, story.Title, story.DeletedAt!.Value))
            .ToListAsync(cancellationToken));
        rows.AddRange(await db.Chapters.AsNoTracking()
            .Where(chapter => chapter.Story!.UniverseId == universeId && chapter.DeletedAt != null)
            .Select(chapter => new Row(TrashItemKind.Chapter, chapter.Id, chapter.Title, chapter.DeletedAt!.Value))
            .ToListAsync(cancellationToken));
        rows.AddRange(await db.Scenes.AsNoTracking()
            .Where(scene => scene.Story!.UniverseId == universeId && scene.DeletedAt != null)
            .Select(scene => new Row(TrashItemKind.Scene, scene.Id, scene.Title, scene.DeletedAt!.Value))
            .ToListAsync(cancellationToken));
        rows.AddRange(await db.PlotArcs.AsNoTracking()
            .Where(arc => arc.Story!.UniverseId == universeId && arc.DeletedAt != null)
            .Select(arc => new Row(TrashItemKind.PlotArc, arc.Id, arc.Title, arc.DeletedAt!.Value))
            .ToListAsync(cancellationToken));
        rows.AddRange(await db.WorldRules.AsNoTracking()
            .Where(rule => rule.UniverseId == universeId && rule.DeletedAt != null)
            .Select(rule => new Row(TrashItemKind.WorldRule, rule.Id, rule.Title, rule.DeletedAt!.Value))
            .ToListAsync(cancellationToken));
        rows.AddRange(await db.Relationships.AsNoTracking()
            .Where(relationship => relationship.UniverseId == universeId && relationship.DeletedAt != null)
            .Select(relationship => new Row(
                TrashItemKind.Relationship,
                relationship.Id,
                relationship.SourceEntity!.Name + " " + relationship.RelationshipType!.Name + " " + relationship.TargetEntity!.Name,
                relationship.DeletedAt!.Value))
            .ToListAsync(cancellationToken));
        rows.AddRange(await db.TimelineEntries.AsNoTracking()
            .Where(entry => entry.UniverseId == universeId && entry.DeletedAt != null)
            .Select(entry => new Row(TrashItemKind.TimelineEvent, entry.Id, entry.Title, entry.DeletedAt!.Value))
            .ToListAsync(cancellationToken));

        var items = rows
            .OrderByDescending(row => row.TrashedAt.Ticks)
            .ThenBy(row => row.Kind)
            .ThenBy(row => row.Id.ToString(), StringComparer.Ordinal)
            .Select(row => new TrashKey(row.Kind, row.Id, row.Name))
            .ToList();

        return Results.Ok(new TrashKeysResponse(items, items.Count));
    }

    private sealed record Row(TrashItemKind Kind, Guid Id, string Name, DateTime TrashedAt);
}
