using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Knowledge;
using LorEvolve.Api.Features.Lore;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The entry-type part of a backup's content checks: hierarchy, groups, fields, types and tags.</summary>
internal static partial class BackupValidation
{
    private sealed partial class ContentChecks
    {
        /// <summary>
        /// Every parent is a type of this file and not the type itself, and following parents always ends at a root: the
        /// types are a forest, or nothing is written. Places among siblings are restored as stored - ties are ordered by
        /// name, as the app orders them - so a valid file is never rearranged.
        /// </summary>
        private void CheckTypeHierarchy(IReadOnlyList<BackupEntityType> types)
        {
            var parentOf = new Dictionary<Guid, Guid?>();
            var sound = true;

            foreach (var type in types)
            {
                if (type is null || !parentOf.TryAdd(type.Id, type.ParentId) || type.ParentId is not { } parent)
                {
                    continue;
                }

                var what = $"The entry type {Quote(type.Name)}";
                if (parent == type.Id)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} is nested inside itself.");
                    sound = false;
                }
                else if (!_types.ContainsKey(parent))
                {
                    Reference(false, $"{what} is nested inside an entry type the backup does not hold.");
                    sound = false;
                }
            }

            if (sound && !EntityTypeHierarchy.IsForest(parentOf))
            {
                Add(BackupIssueCodes.InvalidValue, "The entry types are nested in a loop: a type ends up inside itself.");
            }
        }

        /// <summary>
        /// The semantic groups (version 23), once every type is known: each with its own id, a unique name, and members that
        /// are types of this file, each once. Membership is carried as written and never inferred from a name.
        /// </summary>
        /// <summary>
        /// Knowledge records (ADR 0057): each names a knower the file holds, a subject it holds or none, a statement, and a
        /// scene the file holds or known from the start - never both, never neither.
        /// </summary>
        private void CheckKnowledge(IReadOnlyList<BackupKnowledgeRecord> records, IReadOnlyList<BackupStory> stories)
        {
            if (version < 33)
            {
                return;
            }

            var scenes = new HashSet<Guid>(stories
                .Where(story => story is not null)
                .SelectMany(story => story.Scenes ?? [])
                .Where(scene => scene is not null)
                .Select(scene => scene.Id));

            foreach (var record in records)
            {
                if (record is null)
                {
                    Missing("a knowledge record");
                    continue;
                }

                var what = $"The knowledge record {Quote(record.Statement ?? string.Empty)}";
                Register(record.Id, what);
                Text(record.Statement, KnowledgeLimits.StatementMaxLength, $"{what}'s statement", required: true);
                Reference(_entities.ContainsKey(record.KnowerEntityId), $"{what} names a knower the backup does not hold.");

                if (record.SubjectEntityId is { } subject)
                {
                    Reference(_entities.ContainsKey(subject), $"{what} is about an entry the backup does not hold.");
                    if (subject == record.KnowerEntityId)
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{what} has its knower as its own subject.");
                    }
                }

                if (record.KnownFromStart == (record.SceneId is not null))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} must name the scene it is learnt in or be known from the start, not both or neither.");
                }
                else if (record.SceneId is { } scene)
                {
                    Reference(scenes.Contains(scene), $"{what} names a scene the backup does not hold.");
                }
            }
        }

        private void RegisterGroups(IReadOnlyList<BackupEntityTypeGroup> groups)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);

            foreach (var group in groups)
            {
                if (group is null)
                {
                    Missing("a type group");
                    continue;
                }

                var what = $"The type group {Quote(group.Name)}";
                Register(group.Id, what);

                if (Text(group.Name, LoreLimits.NameMaxLength, $"{what}'s name", required: true) && !names.Add(group.Name))
                {
                    Add(BackupIssueCodes.Duplicate, $"Two type groups are both called {Quote(group.Name)}.");
                }

                var members = new HashSet<Guid>();
                foreach (var typeId in Required(group.TypeIds, $"{what}'s types"))
                {
                    Reference(_types.ContainsKey(typeId), $"{what} holds an entry type the backup does not hold.");
                    if (!members.Add(typeId))
                    {
                        Add(BackupIssueCodes.Duplicate, $"{what} lists the same entry type twice.");
                    }
                }

                _groupMembers[group.Id] = members;
            }
        }

        /// <summary>
        /// A link field's type limit (version 20) or group limit (version 23), once every type and group is known: one of this
        /// file, on a link field, never both, in a file new enough to say it. The restore maps it to the new id, so anything
        /// else would name nothing - and a group target is never read as open to any type.
        /// </summary>
        private void CheckFieldTargets()
        {
            foreach (var (field, what) in _fieldTargets.Values)
            {
                if (field.TargetGroupId is { } group)
                {
                    if (version < 23)
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{what} is limited to a type group, which a backup this old cannot say. It was not written by LorEvolve.");
                    }
                    else if (field.Kind != EntityFieldKind.EntityReference)
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{what} is limited to a type group but does not link to an entry.");
                    }
                    else if (field.TargetEntityTypeId is not null)
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{what} is limited to both one type and a type group.");
                    }
                    else
                    {
                        Reference(_groupMembers.ContainsKey(group), $"{what} is limited to a type group the backup does not hold.");
                    }

                    continue;
                }

                if (version < 20)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} is limited to one type, which a backup this old cannot say. It was not written by LorEvolve.");
                }
                else if (field.Kind != EntityFieldKind.EntityReference)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} is limited to one type but does not link to an entry.");
                }
                else
                {
                    Reference(_types.ContainsKey(field.TargetEntityTypeId!.Value), $"{what} is limited to an entry type the backup does not hold.");
                }
            }
        }

        private void RegisterTypes(IReadOnlyList<BackupEntityType> types)
        {
            // One name set per scope: the lore's types among themselves, and each project's among themselves (#143).
            // The database says the same with two partial unique indexes, so a single set across the file would
            // refuse a backup the database had just produced.
            var loreNames = new HashSet<string>(StringComparer.Ordinal);
            var namesByProject = new Dictionary<Guid, HashSet<string>>();

            foreach (var type in types)
            {
                if (type is null)
                {
                    Missing("an entry type");
                    continue;
                }

                var what = $"The entry type {Quote(type.Name)}";
                Register(type.Id, what);
                _types[type.Id] = type;

                if (type.ProjectId is { } scope && !_projects.Contains(scope))
                {
                    Reference(false, $"{what} belongs to a project the backup does not hold.");
                }

                var scopeNames = type.ProjectId is { } projectId
                    ? namesByProject.TryGetValue(projectId, out var held)
                        ? held
                        : namesByProject[projectId] = new HashSet<string>(StringComparer.Ordinal)
                    : loreNames;

                if (Text(type.Name, LoreLimits.NameMaxLength, $"{what}'s name", required: true) && !scopeNames.Add(type.Name))
                {
                    Add(
                        BackupIssueCodes.Duplicate,
                        type.ProjectId is null
                            ? $"Two of the universe's entry types are both called {Quote(type.Name)}."
                            : $"Two entry types of one project are both called {Quote(type.Name)}.");
                }

                Text(type.Description, LoreLimits.DescriptionMaxLength, $"{what}'s description");
                Accent(type.AccentColor, $"{what}'s colour");

                // Before version 4 an icon is brought inside the set by normalization, as the migration did.
                if (version >= 4 && type.Icon is not null && !EntityTypeIcons.IsKnown(type.Icon))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has an icon LorEvolve does not have.");
                }

                // Its fields' sections (version 31): ids of this file, names unique within the type as the API keeps them.
                var sections = Required(type.FieldSections, $"{what}'s field sections", since: 31);
                var sectionIds = new HashSet<Guid>();
                var sectionNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                if (sections.Count > LoreLimits.MaxFieldSections)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has {sections.Count} field sections. A type can have at most {LoreLimits.MaxFieldSections}.");
                }

                foreach (var section in sections)
                {
                    if (section is null)
                    {
                        Missing($"a field section of {what.ToLowerInvariant()}");
                        continue;
                    }

                    var sectionWhat = $"The field section {Quote(section.Name)} of {Quote(type.Name)}";
                    Register(section.Id, sectionWhat);
                    sectionIds.Add(section.Id);

                    if (Text(section.Name, LoreLimits.NameMaxLength, $"{sectionWhat}'s name", required: true) && !sectionNames.Add(section.Name))
                    {
                        Add(BackupIssueCodes.Duplicate, $"The entry type {Quote(type.Name)} has two field sections called {Quote(section.Name)}.");
                    }
                }

                var fields = Required(type.Fields, $"{what}'s fields");
                var fieldNames = new HashSet<string>(StringComparer.Ordinal);
                var semantics = new HashSet<EntityFieldSemantic>();

                foreach (var field in fields)
                {
                    if (field is null)
                    {
                        Missing($"a field of {what.ToLowerInvariant()}");
                        continue;
                    }

                    var fieldWhat = $"The field {Quote(field.Name)} of {Quote(type.Name)}";
                    Register(field.Id, fieldWhat);
                    _fieldOwner[field.Id] = type.Id;

                    if (field.IsRequired)
                    {
                        _requiredFields.Add(field.Id);
                    }

                    if (Text(field.Name, LoreLimits.NameMaxLength, $"{fieldWhat}'s name", required: true) && !fieldNames.Add(field.Name))
                    {
                        Add(BackupIssueCodes.Duplicate, $"The entry type {Quote(type.Name)} has two fields called {Quote(field.Name)}.");
                    }

                    Defined(field.Kind, $"{fieldWhat}'s kind");
                    Text(field.DefaultValue, LoreLimits.TextValueMaxLength, $"{fieldWhat}'s default value");
                    CheckImageField(field, fieldWhat);

                    // A section of its own type only: the restore maps it to that section's new id.
                    if (field.SectionId is { } sectionId)
                    {
                        Reference(sectionIds.Contains(sectionId), $"{fieldWhat} is in a field section its type does not hold.");
                    }

                    if (field.TargetEntityTypeId is not null || field.TargetGroupId is not null)
                    {
                        _fieldTargets[field.Id] = (field, fieldWhat);
                    }

                    if (field.Semantic is { } semantic)
                    {
                        if (!Enum.IsDefined(semantic))
                        {
                            Add(BackupIssueCodes.InvalidValue, $"{fieldWhat} declares a meaning LorEvolve does not know.");
                        }
                        else if (!LoreValidation.IsSemanticCompatible(semantic, field.Kind))
                        {
                            Add(BackupIssueCodes.InvalidValue, $"{fieldWhat} means {LoreValidation.SemanticWord(semantic)} but is not a Number field.");
                        }
                        else if (!semantics.Add(semantic))
                        {
                            Add(BackupIssueCodes.Duplicate, $"The entry type {Quote(type.Name)} has two fields that mean {LoreValidation.SemanticWord(semantic)}.");
                        }
                    }

                    var optionValues = new HashSet<string>(StringComparer.Ordinal);

                    foreach (var option in Required(field.Options, $"{fieldWhat}'s options"))
                    {
                        if (option is null)
                        {
                            Missing($"an option of {fieldWhat.ToLowerInvariant()}");
                            continue;
                        }

                        Register(option.Id, $"An option of {fieldWhat.ToLowerInvariant()}");
                        _options.Add(option.Id);

                        if (Text(option.Value, LoreLimits.OptionMaxLength, $"An option of {fieldWhat.ToLowerInvariant()}", required: true)
                            && !optionValues.Add(option.Value))
                        {
                            Add(BackupIssueCodes.Duplicate, $"{fieldWhat} lists the option {Quote(option.Value)} twice.");
                        }
                    }
                }
            }
        }

        private void RegisterTags(IReadOnlyList<BackupTag> tags)
        {
            var slugs = new HashSet<string>(StringComparer.Ordinal);

            foreach (var tag in tags)
            {
                if (tag is null)
                {
                    Missing("a tag");
                    continue;
                }

                Register(tag.Id, $"The tag {Quote(tag.Name)}");
                _tags.Add(tag.Id);

                // A tag is found by its lower-cased name, and that is unique per universe.
                if (Text(tag.Name, LoreLimits.TagMaxLength, $"The tag {Quote(tag.Name)}", required: true)
                    && !slugs.Add(tag.Name.ToLowerInvariant()))
                {
                    Add(BackupIssueCodes.Duplicate, $"Two tags are both called {Quote(tag.Name)}, apart from capital letters.");
                }
            }
        }

        // ---------- Entries ----------
    }
}
