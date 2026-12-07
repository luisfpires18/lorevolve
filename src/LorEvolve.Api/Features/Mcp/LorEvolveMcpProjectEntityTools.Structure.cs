using System.ComponentModel;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static LorEvolve.Api.Features.Mcp.McpResults;

namespace LorEvolve.Api.Features.Mcp;

/// <summary>The structure and script reads of <see cref="LorEvolveMcpProjectEntityTools"/>: how a project is laid out, and one unit's script.</summary>
public sealed partial class LorEvolveMcpProjectEntityTools
{
    [McpServerTool(Name = StructureTool, Title = "Read a project's structure", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("How a project is laid out, in the author's order: a series' seasons and episodes, or a film's sequences and "
        + "scenes. A comic is nodes: chapters (or issues or episodes), pages and panels; its volumes are Volumes. Says whether an episode or scene "
        + "has a script and how long it is, rather than sending the whole script: read one with get_project_script. A project "
        + "of a kind with no such structure, a novel or a game, says so and lists nothing. A film or series, with or without a "
        + "format, also lists its nodes (a film's sequences, scenes and beats, or a series' seasons, episodes, acts, scenes and "
        + "beats), each naming its parent; read a node's text with get_project_script. levels lists the "
        + "project's configured levels in order (id, key, label, isOptional, order); a node's level is a level key and a missing label "
        + "means the built-in word. levels is empty for a kind with no node structure.")]
    public async Task<CallToolResult> GetProjectStructureAsync(
        [Description("The project's id, from list_projects.")] string projectId,
        CancellationToken cancellationToken)
    {
        if (Guard() is { } refused)
        {
            return refused;
        }

        if (await ProjectAsync(projectId, cancellationToken) is not { } project)
        {
            return NotFound(NoSuchId);
        }

        var bands = await db.ProjectSeasons.AsNoTracking()
            .Where(season => season.ProjectId == project.Id)
            .OrderBy(season => season.SortOrder)
            .Select(season => new
            {
                season.Id,
                season.Name,
                season.Summary,
                Units = season.Episodes
                    .OrderBy(episode => episode.SortOrder)
                    .Select(episode => new
                    {
                        episode.Id,
                        episode.Title,
                        episode.Synopsis,
                        hasScript = episode.Script != null,
                        scriptLength = episode.Script != null ? episode.Script.Length : 0,
                        Pages = db.ProjectPages.AsNoTracking()
                            .Where(page => page.EpisodeId == episode.Id)
                            .OrderBy(page => page.SortOrder)
                            .Select(page => new
                            {
                                page.Id,
                                page.Name,
                                Panels = page.Panels
                                    .OrderBy(panel => panel.SortOrder)
                                    .Select(panel => new
                                    {
                                        panel.Id,
                                        panel.Description,
                                        panel.Dialogue,
                                        showsEntryId = panel.CanonEntityId,
                                    })
                                    .ToList(),
                            })
                            .ToList(),
                    })
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        // The rule-shaped structure (#290), flat in the author's order; bodies are sized, not sent.
        var nodes = await db.ProjectNodes.AsNoTracking()
            .Where(node => node.ProjectId == project.Id)
            .OrderBy(node => node.ParentId)
            .ThenBy(node => node.SortOrder)
            .Select(node => new
            {
                node.Id,
                node.ParentId,
                node.Level,
                node.Title,
                node.Summary,
                bodyLength = node.Body != null ? node.Body.Length : 0,
                order = node.SortOrder,
                node.CanonStatus,
                node.CanonEntityId,
            })
            .ToListAsync(cancellationToken);

        var levels = await ProjectLevels.ResolveAsync(db, project, cancellationToken);

        // The words a client should use back, so it describes the project the way the author's screen does.
        var (band, unit) = project.Kind switch
        {
            ProjectKind.Film => ("sequence", "scene"),
            ProjectKind.Comic => ("volume", "chapter"),
            _ => ("season", "episode"),
        };

        return Result(new
        {
            projectId = project.Id,
            project = project.Name,
            kind = project.Kind,
            bandName = band,
            unitName = unit,
            hasStructure = bands.Count > 0 || nodes.Count > 0,
            bands,
            nodes,
            levels = levels is null ? [] : ProjectLevels.Summaries(levels.Levels),
        });
    }

    [McpServerTool(Name = ScriptTool, Title = "Read a script", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("One episode's, scene's, chapter's or structure node's script, whole, as the author wrote it. The structure tool says which of "
        + "them have one and how long each is; this reads one. A unit with no script yet answers with none rather than an error.")]
    public async Task<CallToolResult> GetProjectScriptAsync(
        [Description("The project's id, from list_projects.")] string projectId,
        [Description("The episode's, scene's or chapter's id, from get_project_structure.")] string unitId,
        CancellationToken cancellationToken)
    {
        if (Guard() is { } refused)
        {
            return refused;
        }

        if (await ProjectAsync(projectId, cancellationToken) is not { } project
            || !OptionalId(unitId, out var wanted)
            || wanted is not { } id)
        {
            return NotFound(NoSuchId);
        }

        // Scoped through the season to the project in one read, so a unit of another project is not found.
        var unit = await db.ProjectEpisodes.AsNoTracking()
            .Where(episode => episode.Id == id && episode.Season!.ProjectId == project.Id)
            .Select(episode => new
            {
                episode.Id,
                episode.Title,
                episode.Synopsis,
                episode.Script,
                Band = episode.Season!.Name,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (unit is null)
        {
            // A structure node (#290), tried after the legacy lookup misses.
            var node = await db.ProjectNodes.AsNoTracking()
                .Where(candidate => candidate.Id == id && candidate.ProjectId == project.Id)
                .Select(candidate => new { candidate.Id, candidate.Level, candidate.Title, candidate.Summary, candidate.Body })
                .FirstOrDefaultAsync(cancellationToken);

            return node is null
                ? NotFound(NoSuchId)
                : Result(new
                {
                    projectId = project.Id,
                    kind = project.Kind,
                    unitId = node.Id,
                    level = node.Level,
                    title = node.Title,
                    synopsis = node.Summary,
                    hasScript = node.Body is not null,
                    script = node.Body,
                });
        }

        return Result(new
        {
            projectId = project.Id,
            kind = project.Kind,
            unitId = unit.Id,
            title = unit.Title,
            unit.Synopsis,
            band = unit.Band,
            hasScript = unit.Script is not null,
            script = unit.Script,
        });
    }

    // ---------- Reading ----------
}
