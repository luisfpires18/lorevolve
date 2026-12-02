using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Media;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The project structure part of a backup's content checks: saved levels (#614) and nodes (#290).</summary>
internal static partial class BackupValidation
{
    private sealed partial class ContentChecks
    {
        /// <summary>
        /// Each project's saved structure levels (version 60, #614), checked in order: every level's id, project, key and
        /// label; then per project unique keys, places exactly 0..n-1 and at most <see cref="StructureLimits.MaxLevels"/>.
        /// A project whose levels pass takes the rules they derive, so its nodes are checked against them; one whose
        /// levels fail keeps its format's defaults, and the issues already make the backup invalid.
        /// </summary>
        private void RegisterProjectLevels(IReadOnlyList<BackupProjectLevel> levels)
        {
            var byProject = new Dictionary<Guid, List<BackupProjectLevel>>();
            var failed = new HashSet<Guid>();

            foreach (var level in levels)
            {
                if (level is null)
                {
                    Missing("a project structure level");
                    continue;
                }

                var what = $"The structure level {Quote(level.Key ?? level.Id.ToString())}";
                var issuesBefore = issues.Count;
                Register(level.Id, what);

                if (!_projects.Contains(level.ProjectId))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} belongs to a project this file does not hold.");
                    continue;
                }

                if (!_projectRules.TryGetValue(level.ProjectId, out var rules) || rules is null)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} belongs to a project whose format has no structure.");
                }

                if (Text(level.Key, StructureLimits.LevelMaxLength, $"{what}'s key", required: true)
                    && !ProjectLevels.IsValidKey(level.Key))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what}'s key holds something other than lowercase letters, digits and hyphens.");
                }

                if (level.Label is not null && string.IsNullOrWhiteSpace(level.Label))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what}'s label is blank.");
                }
                else
                {
                    Text(level.Label, StructureLimits.LevelLabelMaxLength, $"{what}'s label");
                }

                if (issues.Count != issuesBefore)
                {
                    failed.Add(level.ProjectId);
                }

                if (!byProject.TryGetValue(level.ProjectId, out var list))
                {
                    byProject[level.ProjectId] = list = [];
                }

                list.Add(level);
            }

            foreach (var (projectId, list) in byProject)
            {
                var issuesBefore = issues.Count;
                var what = $"The structure levels of the project {projectId}";

                if (list.Count > StructureLimits.MaxLevels)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} are more than LorEvolve keeps ({StructureLimits.MaxLevels}).");
                }

                if (list.Where(level => level.Key is not null).GroupBy(level => level.Key, StringComparer.Ordinal).Any(group => group.Count() > 1))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} hold the same key twice.");
                }

                if (!list.Select(level => level.SortOrder).Order().SequenceEqual(Enumerable.Range(0, list.Count)))
                {
                    Add(BackupIssueCodes.InvalidOrder, $"{what} do not take the places 0 to {list.Count - 1} once each.");
                }

                if (issues.Count == issuesBefore && !failed.Contains(projectId))
                {
                    _projectRules[projectId] = ProjectStructures.Derive(
                        [.. list.OrderBy(level => level.SortOrder).Select(level => new ProjectStructures.Level(level.Key, level.IsOptional))]);
                }
            }
        }

        private void RegisterProjectNodes(IReadOnlyList<BackupProjectNode> nodes)
        {
            var byId = new Dictionary<Guid, BackupProjectNode>();

            foreach (var node in nodes)
            {
                if (node is null)
                {
                    Missing("a project structure node");
                    continue;
                }

                var what = $"The {Quote(node.Level)} {Quote(node.Title ?? node.Id.ToString())}";
                Register(node.Id, what);
                byId.TryAdd(node.Id, node);
                _nodes.TryAdd(node.Id, node);

                if (!_projects.Contains(node.ProjectId))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} belongs to a project this file does not hold.");
                }

                Text(node.Level, StructureLimits.LevelMaxLength, $"{what}'s level", required: true);
                Text(node.Title, SeriesLimits.NameMaxLength, $"{what}'s title");
                Text(node.Summary, SeriesLimits.SummaryMaxLength, $"{what}'s summary");
                Text(node.Body, SeriesLimits.ScriptMaxLength, $"{what}'s text");
                Defined(node.CanonStatus, $"{what}'s Canon status");
                Text(node.Dialogue, StructureLimits.ScriptFieldMaxLength, $"{what}'s dialogue");
                Text(node.Caption, StructureLimits.ScriptFieldMaxLength, $"{what}'s caption");
                Text(node.Sfx, StructureLimits.ScriptFieldMaxLength, $"{what}'s sound effects");
                Text(node.Notes, StructureLimits.ScriptFieldMaxLength, $"{what}'s notes");

                // As a legacy panel's (#665): a link must name a lore entry this file holds.
                if (node.CanonEntityId is { } shown && !_entities.ContainsKey(shown))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} shows a lore entry this file does not hold.");
                }

                if (node.Level != "panel" && (node.Dialogue ?? node.Caption ?? node.Sfx ?? node.Notes) is not null)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} holds script text, which only a panel holds.");
                }

                if (node.Image is { } image)
                {
                    if (!StructureLimits.ArtLevels.Contains(node.Level) || image.FieldDefinitionId != node.Id)
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{what} holds a picture, which only a page or a panel holds.");
                    }
                    else
                    {
                        CheckStoredPicture(image, BackupArchive.NodeImageMediaPathFor(node.Id, image.ContentType), ImageFrame.FieldFree, what);
                    }
                }
            }

            foreach (var node in byId.Values)
            {
                var what = $"The {Quote(node.Level)} {Quote(node.Title ?? node.Id.ToString())}";
                BackupProjectNode? parent = null;

                if (node.ParentId is { } parentId
                    && (!byId.TryGetValue(parentId, out parent) || parent.ProjectId != node.ProjectId))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} sits under a node its project does not hold.");
                    continue;
                }

                // Walk up; more steps than there are nodes means the parents loop.
                var steps = 0;
                for (var at = parent; at is not null && steps <= byId.Count; steps++)
                {
                    at = at.ParentId is { } up && byId.TryGetValue(up, out var next) ? next : null;
                }

                if (steps > byId.Count)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} sits inside itself.");
                    continue;
                }

                if (_projects.Contains(node.ProjectId)
                    && (!_projectRules.TryGetValue(node.ProjectId, out var rules)
                        || rules is null
                        || !ProjectStructures.Allows(rules, parent?.Level, node.Level)))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} is at a place its project's format does not allow.");
                }
            }
        }
    }
}
