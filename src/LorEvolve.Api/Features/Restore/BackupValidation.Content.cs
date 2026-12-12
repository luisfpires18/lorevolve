using LorEvolve.Api.Features.Chronology;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Projects;
using LorEvolve.Api.Features.RuleValidation;

namespace LorEvolve.Api.Features.Restore;

internal static partial class BackupValidation
{
    /// <summary>One walk over a projected payload, adding every problem it finds to one list.</summary>
    private sealed partial class ContentChecks(UniverseBackupPayload payload, int version, BackupIssueList issues, OpenedBackup opened)
    {
        private readonly HashSet<Guid> _ids = [];
        private readonly HashSet<Guid> _projects = [];

        // Each project's structure rules (#290), null when its format has none, so its nodes can be checked.
        private readonly Dictionary<Guid, ProjectStructures.Rules?> _projectRules = [];

        /// <summary>The Film and Series projects of this file: the only ones a Cinema phase may hold (#289).</summary>
        private readonly HashSet<Guid> _cinemaProjects = [];

        /// <summary>The Comic projects of this file and every node's level by id, so a story arc entry can be checked (#296).</summary>
        private readonly HashSet<Guid> _comicProjects = [];
        private readonly Dictionary<Guid, BackupProjectNode> _nodes = [];

        /// <summary>Every rule definition this file holds, so a link and a dependency can be checked against it.</summary>
        private readonly HashSet<Guid> _systemRules = [];

        /// <summary>The Systems of this file, so a dismissed machine finding can name one (version 59).</summary>
        private readonly HashSet<Guid> _loreSystems = [];

        /// <summary>The project of each project-scoped rule definition, for the guard scope check a save makes (ADR 0073).</summary>
        private readonly Dictionary<Guid, Guid> _systemRuleProjects = [];
        private readonly Dictionary<Guid, BackupEntityType> _types = [];
        private readonly Dictionary<Guid, Guid> _fieldOwner = [];
        private readonly HashSet<Guid> _requiredFields = [];
        private readonly Dictionary<Guid, Guid> _eraOwner = [];
        private HashSet<Guid>? _momentIds;
        private UniverseChronology? _reckoning;
        private readonly Dictionary<Guid, (BackupFieldDefinition Field, string What)> _fieldTargets = [];
        private readonly Dictionary<Guid, HashSet<Guid>> _groupMembers = [];
        private Dictionary<Guid, Guid?>? _typeParents;
        private readonly HashSet<Guid> _options = [];
        private readonly HashSet<Guid> _tags = [];
        private readonly Dictionary<Guid, BackupEntity> _entities = [];
        private readonly HashSet<Guid> _eras = [];
        private readonly Dictionary<Guid, int> _monthDays = [];
        private bool _hasCalendar;
        private readonly HashSet<Guid> _relationshipTypes = [];
        private readonly HashSet<Guid> _stories = [];
        private readonly Dictionary<Guid, Guid> _sceneStory = [];
        private readonly HashSet<Guid> _arcs = [];
        private readonly HashSet<Guid> _ideas = [];
        private readonly Dictionary<Guid, ValidationTermKind> _terms = [];
        private readonly HashSet<string> _referencedMedia = new(StringComparer.Ordinal);
        private readonly Dictionary<Guid, FieldImageShape?> _imageFields = [];
        private readonly HashSet<Guid> _audioFields = [];

        public void Run()
        {
            if (payload.Universe is null)
            {
                Missing("the universe itself");
                return;
            }

            CheckUniverse(payload.Universe);

            var eras = Required(payload.ChronologyEras, "the list of date periods", since: 4);
            var types = Required(payload.EntityTypes, "the list of entry types");
            var tags = Required(payload.Tags, "the list of tags");
            var entities = Required(payload.Entities, "the list of entries");
            var relationshipTypes = Required(payload.RelationshipTypes, "the list of relation kinds");
            var relationships = Required(payload.Relationships, "the list of relationships");
            var timeline = Required(payload.TimelineEntries, "the timeline");
            var stories = Required(payload.Stories, "the list of stories", since: 5);
            var dismissed = Required(payload.DismissedConflicts, "the dismissed Canon conflicts");
            var ideas = Required(payload.Ideas, "the list of ideas", since: 11);
            var worldRules = Required(payload.WorldRules, "the list of world rules", since: 12);
            var terms = Required(payload.ValidationTerms, "the list of event kinds and methods", since: 13);
            var groups = Required(payload.EntityTypeGroups, "the list of type groups", since: 23);
            var knowledge = Required(payload.KnowledgeRecords, "the list of knowledge records", since: 33);
            var maps = Required(payload.Maps, "the list of maps", since: 34);
            var boards = Required(payload.IdeaBoards, "the list of idea boards", since: 36);
            var systems = Required(payload.LoreSystems, "the list of Systems", since: 44);
            var systemRules = Required(payload.SystemRules, "the list of rule definitions", since: 44);
            var dismissedFindings = Required(payload.DismissedFindings, "the dismissed World Logic findings", since: 46);
            var dismissedMachineFindings = Required(payload.DismissedMachineFindings, "the dismissed machine findings", since: 59);
            var typeTemplates = Required(payload.TypeTemplates, "the list of type templates", since: 50);

            // Everything that can be referenced is listed first, so a reference checked below can
            // point anywhere in the file regardless of order.
            RegisterEras(eras);
            RegisterCalendar(payload.ChronologyCalendar);
            RegisterProjects(Required(payload.CreativeProjects, "the list of projects", since: 39));
            RegisterTypes(types);
            CheckTypeHierarchy(types);
            RegisterGroups(groups);
            CheckFieldTargets();
            RegisterTags(tags);
            RegisterEntities(entities);
            RegisterProjectEntries(Required(payload.ProjectEntities, "the list of project entries", since: 40));
            RegisterTypeTombstones(Required(payload.EntityTypeTombstones, "the list of deleted types", since: 62), entities, payload.ProjectEntities);
            RegisterCinemaSagas(Required(payload.CinemaSagas, "the list of Cinema sagas", since: 52));
            RegisterProjectSeasons(Required(payload.ProjectSeasons, "the list of project seasons", since: 41));
            RegisterProjectLevels(Required(payload.ProjectLevels, "the list of project structure levels", since: 60));
            RegisterProjectNodes(Required(payload.ProjectNodes, "the list of project structure nodes", since: 51));
            RegisterComicCollections(Required(payload.ComicCollections, "the list of Comic story arcs and events", since: 53));
            RegisterRelationshipTypes(relationshipTypes);
            RegisterStoriesAndStructure(payload, stories);
            RegisterValidationTerms(terms);
            CheckKnowledge(knowledge, stories);
            CheckMaps(maps);

            foreach (var entity in entities)
            {
                if (entity is not null)
                {
                    CheckEntity(entity);
                }
            }

            foreach (var relationship in relationships)
            {
                CheckRelationship(relationship);
            }

            foreach (var entry in timeline)
            {
                CheckTimelineEntry(entry);
            }

            foreach (var story in stories)
            {
                if (story is not null)
                {
                    CheckStory(story);
                }
            }

            foreach (var idea in ideas)
            {
                CheckIdea(idea);
            }

            // After the ideas, so an idea card can tell an idea of this file from one outside it.
            CheckIdeaBoards(boards);

            foreach (var rule in worldRules)
            {
                CheckWorldRule(rule);
            }

            // The rule definitions before the Systems, so a System's link and a rule's dependency can both be
            // checked against ids this file really holds (ADR 0072).
            CheckSystemRules(systemRules);
            CheckLoreSystems(systems);

            foreach (var conflict in dismissed)
            {
                CheckDismissedConflict(conflict);
            }

            foreach (var finding in dismissedFindings)
            {
                CheckDismissedFinding(finding);
            }

            foreach (var finding in dismissedMachineFindings)
            {
                CheckDismissedMachineFinding(finding);
            }

            CheckTypeTemplates(typeTemplates);

            CheckArchiveHoldsOnlyPictures();
        }

        // ---------- Type templates (version 50, #281) ----------

        /// <summary>
        /// A LorEvolve archive is the document and the pictures the document names. Anything else was put there by
        /// something other than LorEvolve, and is refused rather than silently skipped.
        /// </summary>
        private void CheckArchiveHoldsOnlyPictures()
        {
            foreach (var path in opened.MediaPaths)
            {
                if (!_referencedMedia.Contains(path))
                {
                    Add(BackupIssueCodes.UnexpectedEntry, "The archive holds a file the backup does not name. LorEvolve writes only backup.json and the pictures it names.");
                    return;
                }
            }
        }

        // ---------- Shared checks ----------

        private void Register(Guid id, string what)
        {
            if (id == Guid.Empty)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} has no id.");
            }
            else if (!_ids.Add(id))
            {
                Add(BackupIssueCodes.DuplicateId, $"{what} has the same id as something else in the backup.");
            }
        }

        private IReadOnlyList<T> Required<T>(IReadOnlyList<T>? list, string what, int since = 1)
        {
            if (list is null)
            {
                if (version >= since)
                {
                    Missing(what);
                }

                return [];
            }

            return list;
        }

        private void Missing(string what) =>
            Add(BackupIssueCodes.MissingMember, $"The backup is incomplete: {what} is missing.");

        /// <summary>Text within its column's bound; when <paramref name="required"/>, present and not blank. True when it passed.</summary>
        private bool Text(string? value, int max, string what, bool required = false)
        {
            if (value is null || (required && string.IsNullOrWhiteSpace(value)))
            {
                if (required)
                {
                    Add(BackupIssueCodes.MissingMember, $"{what} is missing.");
                    return false;
                }

                return true;
            }

            if (value.Length > max)
            {
                Add(BackupIssueCodes.TooLong, $"{what} is longer than LorEvolve keeps ({max:N0} characters).");
                return false;
            }

            return true;
        }

        private void Article(string? content, string what)
        {
            if (!LoreContent.TryValidate(content, out var error))
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} cannot be restored: {error}");
            }
        }

        private void Accent(string? color, string what)
        {
            if (color is not null && !AccentColorPattern().IsMatch(color))
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} is not a colour like #4f6bd6.");
            }
        }

        private bool Defined<TEnum>(TEnum value, string what)
            where TEnum : struct, Enum
        {
            if (Enum.IsDefined(value))
            {
                return true;
            }

            Add(BackupIssueCodes.InvalidValue, $"{what} is not a value LorEvolve knows.");
            return false;
        }

        private void Flags(EntityRevisionChange changes, string what)
        {
            var known = Enum.GetValues<EntityRevisionChange>().Aggregate(EntityRevisionChange.None, (all, flag) => all | flag);

            if ((changes & ~known) != 0)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} is not a value LorEvolve knows.");
            }
        }

        /// <summary>A stored date's shape: an era the file names, a year from 1 inside one, a month and a day in range.</summary>
        private void Point(Guid? eraId, int? year, int? month, Guid? monthId, int? day, string what)
        {
            if (eraId is { } era)
            {
                Reference(_eras.Contains(era), $"{what} is counted in a date period the backup does not have.");

                if (year is { } value && !ChronologyPoint.IsEraYear(value))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} is a year inside a date period that is not counted from 1.");
                }
            }

            if (monthId is { } custom)
            {
                // Before version 22 there is no calendar, so any month id names one the backup does not have.
                if (!_monthDays.TryGetValue(custom, out var length))
                {
                    Reference(false, $"{what} is in a month the backup's calendar does not have.");
                }
                else if (day is < 1 || day > length)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has a day past the end of its month.");
                }

                if (month is not null)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} names its month twice, by number and from the calendar.");
                }
            }
            else
            {
                if (month is not null && _hasCalendar)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has a numeric month, but the universe uses a custom calendar.");
                }

                if (month is < 1 or > ChronologyLimits.SimpleMonths || day is < 1 or > ChronologyLimits.SimpleDays)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has a month or a day out of range.");
                }
            }
        }

        private static ChronologyValue Value(BackupChronologyValue point) =>
            new(point.EraId, point.Year, point.Month, point.Day, point.MonthId);

        /// <summary>The file's own reckoning - its date periods and calendar - built once, the first time a span needs it.</summary>
        private UniverseChronology Reckoning() =>
            _reckoning ??= UniverseChronology.Of(
                (payload.ChronologyEras ?? []).OfType<BackupChronologyEra>().Select(era => new ChronologyEra
                {
                    Id = era.Id,
                    Name = era.Name ?? string.Empty,
                    SortOrder = era.SortOrder,
                    Direction = era.Direction,
                    LabelPosition = era.LabelPosition,
                }),
                payload.ChronologyCalendar?.Months?.OfType<BackupChronologyCalendarMonth>().Select(month => new ChronologyCalendarMonth
                {
                    Id = month.Id,
                    Name = month.Name ?? string.Empty,
                    SortOrder = month.SortOrder,
                    DayCount = month.DayCount,
                }));

        private void Reference(bool resolves, string message)
        {
            if (!resolves)
            {
                Add(BackupIssueCodes.MissingReference, message);
            }
        }

        /// <summary>
        /// Whether a limited field in the file refuses an entry of <paramref name="typeId"/>, by the app's own rule: its type or
        /// one nested beneath it in the file's tree (Issue #61), or a type in its group. A group the file does not hold is
        /// reported once, where the field is.
        /// </summary>
        private bool Refuses(BackupFieldDefinition field, Guid typeId)
        {
            if (field.TargetGroupId is { } group)
            {
                return _groupMembers.TryGetValue(group, out var members) && !members.Contains(typeId);
            }

            _typeParents ??= _types.ToDictionary(type => type.Key, type => type.Value.ParentId);
            return !EntityTypeHierarchy.IsWithin(_typeParents, typeId, field.TargetEntityTypeId!.Value);
        }

        private void Add(string code, string message) => issues.Add(code, message);
    }
}
