using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The Writing story part of a backup's content checks (version 61, #616): saved story levels and nodes.</summary>
internal static partial class BackupValidation
{
    /// <summary>The story structure records a file holds, toward its record count.</summary>
    private static int StoryStructureCount(UniverseBackupPayload payload) =>
        (payload.StoryLevels ?? []).Count + (payload.StoryNodes ?? []).Count;

    private sealed partial class ContentChecks
    {
        /// <summary>The stories, then their saved levels and custom nodes (version 61), which name their beats.</summary>
        private void RegisterStoriesAndStructure(UniverseBackupPayload payload, IReadOnlyList<BackupStory> stories)
        {
            RegisterStories(stories);
            CheckStoryStructure(
                Required(payload.StoryLevels, "the list of story structure levels", since: 61),
                Required(payload.StoryNodes, "the list of story structure nodes", since: 61),
                stories);
        }

        /// <summary>
        /// Each story's saved levels, then its custom nodes. A story's levels must pass the Writing rules (built-ins in
        /// order, Arc the only one left out, custom levels after Beat with a name) and may leave Arc out only while the
        /// story holds no arc. A story whose levels pass takes the rules they derive; any other keeps the Writing
        /// defaults, under which a node never fits. A node sits on a beat of its own story, under a node of the same
        /// story and beat, never inside itself, and at a level the story's rules allow there.
        /// </summary>
        private void CheckStoryStructure(
            IReadOnlyList<BackupStoryLevel> levels,
            IReadOnlyList<BackupStoryNode> nodes,
            IReadOnlyList<BackupStory> stories)
        {
            var beatStory = new Dictionary<Guid, Guid>();
            var arcs = new Dictionary<Guid, int>();

            foreach (var story in stories)
            {
                if (story is null)
                {
                    continue;
                }

                arcs[story.Id] = story.PlotArcs?.Count ?? 0;

                foreach (var beat in (story.Scenes ?? []).Where(scene => scene is not null).SelectMany(scene => scene.Beats ?? []))
                {
                    if (beat is not null)
                    {
                        beatStory.TryAdd(beat.Id, story.Id);
                    }
                }
            }

            var rules = StoryLevelRules(levels, arcs);
            var byId = new Dictionary<Guid, BackupStoryNode>();

            foreach (var node in nodes)
            {
                if (node is null)
                {
                    Missing("a story structure node");
                    continue;
                }

                var what = $"The {Quote(node.Level)} {Quote(node.Title ?? node.Id.ToString())}";
                Register(node.Id, what);
                byId.TryAdd(node.Id, node);

                if (!_stories.Contains(node.StoryId))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} belongs to a story this file does not hold.");
                }
                else if (!beatStory.TryGetValue(node.BeatId, out var beatOwner) || beatOwner != node.StoryId)
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} sits under a beat its story does not hold.");
                }

                Text(node.Level, StructureLimits.LevelMaxLength, $"{what}'s level", required: true);
                Text(node.Title, SeriesLimits.NameMaxLength, $"{what}'s title");
                Text(node.Summary, SeriesLimits.SummaryMaxLength, $"{what}'s summary");
                Text(node.Body, SeriesLimits.ScriptMaxLength, $"{what}'s text");
                Defined(node.CanonStatus, $"{what}'s Canon status");
            }

            foreach (var node in byId.Values)
            {
                var what = $"The {Quote(node.Level)} {Quote(node.Title ?? node.Id.ToString())}";
                BackupStoryNode? parent = null;

                if (node.ParentId is { } parentId
                    && (!byId.TryGetValue(parentId, out parent) || parent.StoryId != node.StoryId || parent.BeatId != node.BeatId))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} sits under a node its story and beat do not hold.");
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

                var storyRules = rules.TryGetValue(node.StoryId, out var saved)
                    ? saved
                    : ProjectLevels.RulesOf(ProjectLevels.WritingDefaults(node.StoryId));

                if (node.Level is not null
                    && _stories.Contains(node.StoryId)
                    && !ProjectStructures.Allows(storyRules, parent?.Level ?? StructureOwner.StoryRootParent, node.Level))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} is at a place its story's levels do not allow.");
                }
            }
        }

        /// <summary>The rules of each story whose saved levels pass; every issue on the way is added.</summary>
        private Dictionary<Guid, ProjectStructures.Rules> StoryLevelRules(
            IReadOnlyList<BackupStoryLevel> levels,
            Dictionary<Guid, int> arcs)
        {
            var byStory = new Dictionary<Guid, List<BackupStoryLevel>>();
            var failed = new HashSet<Guid>();

            foreach (var level in levels)
            {
                if (level is null)
                {
                    Missing("a story structure level");
                    continue;
                }

                var what = $"The story level {Quote(level.Key ?? level.Id.ToString())}";
                var issuesBefore = issues.Count;
                Register(level.Id, what);

                if (!_stories.Contains(level.StoryId))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} belongs to a story this file does not hold.");
                    continue;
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
                    failed.Add(level.StoryId);
                }

                if (!byStory.TryGetValue(level.StoryId, out var list))
                {
                    byStory[level.StoryId] = list = [];
                }

                list.Add(level);
            }

            var rules = new Dictionary<Guid, ProjectStructures.Rules>();
            var builtIns = ProjectLevels.WritingDefaults(Guid.Empty).Select(level => level.Key).ToHashSet(StringComparer.Ordinal);

            foreach (var (storyId, list) in byStory)
            {
                var issuesBefore = issues.Count;
                var what = $"The structure levels of the story {storyId}";
                var ordered = list.OrderBy(level => level.SortOrder)
                    .Select(level => new ProjectLevels.ResolvedLevel(level.Id, level.Key ?? "", level.Label, level.IsOptional))
                    .ToList();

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

                if (ProjectLevelValidation.Writing(ordered) is not null
                    || ordered.Any(level => !builtIns.Contains(level.Key) && level.Label is null))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} do not keep the story's built-in levels in order, each custom level named and after Beat.");
                }

                if (ordered.All(level => level.Key != "arc") && arcs.GetValueOrDefault(storyId) > 0)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} leave out Arc while the story holds arcs.");
                }

                if (issues.Count == issuesBefore && !failed.Contains(storyId))
                {
                    rules[storyId] = ProjectLevels.RulesOf(ordered);
                }
            }

            return rules;
        }
    }
}
