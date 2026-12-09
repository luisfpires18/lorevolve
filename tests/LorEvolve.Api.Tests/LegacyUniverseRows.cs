using LorEvolve.Api.Data;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;

namespace LorEvolve.Api.Tests;

/// <summary>
/// What a backup's legacy rows and existing nodes must be once converted (#688), read from the file itself, so the
/// backfill (from an export taken before it ran) and the restore are held to the same list.
/// </summary>
internal static class LegacyUniverseRows
{
    /// <summary>One node to be. <paramref name="Id"/> and the other ids are the file's.</summary>
    public sealed record Row(
        Guid Id,
        Guid ProjectId,
        Guid? ParentId,
        string Level,
        int SortOrder,
        string? Title,
        string? Summary,
        string? Body,
        string? Dialogue,
        DateTime Created,
        DateTime Updated,
        Guid? Entry = null)
    {
        public string Label => Title ?? Body!;
    }

    public static List<Row> Of(UniverseBackupPayload payload)
    {
        var rows = (payload.ProjectNodes ?? [])
            .Select(node => new Row(
                node.Id, node.ProjectId, node.ParentId, node.Level, node.SortOrder, node.Title, node.Summary, node.Body,
                node.Dialogue, node.CreatedAt, node.UpdatedAt))
            .ToList();
        var kinds = payload.CreativeProjects!.ToDictionary(project => project.Id, project => project.Kind);
        var entries = payload.Entities.Select(entry => entry.Id).ToHashSet();

        foreach (var project in payload.ProjectSeasons!.GroupBy(season => season.ProjectId))
        {
            var kind = kinds[project.Key];
            var root = rows.Where(row => row.ProjectId == project.Key && row.ParentId == null)
                .Select(row => row.SortOrder + 1).DefaultIfEmpty(0).Max();

            foreach (var season in project.OrderBy(season => season.SortOrder))
            {
                // A Comic's season becomes a Volume, not a node.
                if (kind != ProjectKind.Comic)
                {
                    rows.Add(new(
                        season.Id, project.Key, null, kind == ProjectKind.Series ? "season" : "sequence", root++,
                        season.Name, season.Summary, null, null, season.CreatedAt, season.UpdatedAt));
                }

                foreach (var episode in season.Episodes.OrderBy(episode => episode.SortOrder))
                {
                    var (parent, level, order) = kind switch
                    {
                        ProjectKind.Comic => ((Guid?)null, "chapter", root++),
                        ProjectKind.Series => (season.Id, "episode", episode.SortOrder),
                        _ => (season.Id, "scene", episode.SortOrder),
                    };
                    rows.Add(new(
                        episode.Id, project.Key, parent, level, order, episode.Title, episode.Synopsis, episode.Script,
                        null, episode.CreatedAt, episode.UpdatedAt));

                    foreach (var page in episode.Pages ?? [])
                    {
                        rows.Add(new(
                            page.Id, project.Key, episode.Id, "page", page.SortOrder, page.Name, null, page.Notes, null,
                            page.CreatedAt, page.UpdatedAt));
                        rows.AddRange(page.Panels.Select(panel => new Row(
                            panel.Id, project.Key, page.Id, "panel", panel.SortOrder, null, null, panel.Description,
                            panel.Dialogue, panel.CreatedAt, panel.UpdatedAt,
                            panel.CanonEntityId is { } shown && entries.Contains(shown) ? shown : null)));
                    }
                }
            }
        }

        return rows;
    }

    /// <summary>The universe holds exactly these nodes and the file's Volume, each file id read through
    /// <paramref name="id"/>, and no legacy row.</summary>
    public static async Task AssertConverted(
        LorEvolveDbContext db, Guid universeId, UniverseBackupPayload payload, Func<Guid, Guid> id)
    {
        var projects = db.CreativeProjects.Where(project => project.UniverseId == universeId).Select(project => project.Id);
        var nodes = await db.ProjectNodes.AsNoTracking()
            .Where(node => projects.Contains(node.ProjectId!.Value)).ToDictionaryAsync(node => node.Id);
        var rows = Of(payload);

        Assert.Equal(rows.Count, nodes.Count);

        foreach (var row in rows)
        {
            var node = nodes[id(row.Id)];
            var expected = row with
            {
                Id = id(row.Id),
                ProjectId = id(row.ProjectId),
                ParentId = row.ParentId is { } parent ? id(parent) : null,
                Entry = row.Entry is { } entry ? id(entry) : null,
            };

            Assert.Equal(
                expected,
                new Row(
                    node.Id, node.ProjectId!.Value, node.ParentId, node.Level, node.SortOrder, node.Title, node.Summary, node.Body,
                    node.Dialogue, node.CreatedAt, node.UpdatedAt, node.CanonEntityId));
            Assert.Equal(CanonStatus.Draft, node.CanonStatus);
        }

        var comic = payload.CreativeProjects!.Single(project => project.Kind == ProjectKind.Comic).Id;
        var season = payload.ProjectSeasons!.Single(candidate => candidate.ProjectId == comic);
        var volume = await db.ComicCollections.AsNoTracking().Include(collection => collection.Entries)
            .SingleAsync(collection => collection.UniverseId == universeId);

        Assert.Equal(
            (id(season.Id), id(comic), season.Name, season.Summary, season.CreatedAt, season.UpdatedAt),
            (volume.Id, volume.ProjectId!.Value, volume.Name, volume.Summary, volume.CreatedAt, volume.UpdatedAt));
        Assert.Equal(
            season.Episodes.OrderBy(episode => episode.SortOrder).Select(episode => id(episode.Id)),
            volume.Entries.OrderBy(entry => entry.SortOrder).Select(entry => entry.NodeId));
        Assert.False(await db.ProjectSeasons.AnyAsync(candidate => projects.Contains(candidate.ProjectId)));
    }
}
