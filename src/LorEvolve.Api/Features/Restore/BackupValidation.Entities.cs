using LorEvolve.Api.Features.Chronology;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Media;
using LorEvolve.Api.Features.Progression;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The entry part of a backup's content checks: entries, progression, forms, appearances and revisions.</summary>
internal static partial class BackupValidation
{
    private sealed partial class ContentChecks
    {
        private void RegisterEntities(IReadOnlyList<BackupEntity> entities)
        {
            foreach (var entity in entities)
            {
                if (entity is null)
                {
                    Missing("an entry");
                    continue;
                }

                Register(entity.Id, $"The entry {Quote(entity.Name)}");
                _entities[entity.Id] = entity;

                foreach (var revision in entity.Revisions ?? [])
                {
                    if (revision is not null)
                    {
                        Register(revision.Id, $"A saved version of {Entry(entity)}");
                    }
                }

                foreach (var revision in entity.ArticleRevisions ?? [])
                {
                    if (revision is not null)
                    {
                        Register(revision.Id, $"A saved version of the article of {Entry(entity)}");
                    }
                }

                foreach (var era in entity.Progression?.Eras ?? [])
                {
                    if (era is not null)
                    {
                        Register(era.Id, $"The era {Quote(era.Name)} of {Entry(entity)}");
                        _eraOwner[era.Id] = entity.Id;
                    }
                }

                foreach (var revision in entity.Progression?.Revisions ?? [])
                {
                    if (revision is not null)
                    {
                        Register(revision.Id, $"A saved version of the eras of {Entry(entity)}");
                    }
                }

                foreach (var form in entity.Progression?.Forms ?? [])
                {
                    if (form is not null)
                    {
                        Register(form.Id, $"The form {Quote(form.Name)} of {Entry(entity)}");
                    }
                }

                foreach (var ability in entity.Progression?.Abilities ?? [])
                {
                    if (ability is not null)
                    {
                        Register(ability.Id, $"The ability {Quote(ability.Name)} of {Entry(entity)}");
                    }
                }

                foreach (var appearance in entity.Progression?.Appearances ?? [])
                {
                    if (appearance is not null)
                    {
                        Register(appearance.Id, $"The appearance {Quote(appearance.Label)} of {Entry(entity)}");

                        foreach (var image in appearance.Images ?? [])
                        {
                            if (image is not null)
                            {
                                Register(image.Id, $"A picture of the appearance {Quote(appearance.Label)} of {Entry(entity)}");
                            }
                        }
                    }
                }
            }
        }

        private void CheckEntity(BackupEntity entity)
        {
            var what = char.ToUpperInvariant(Entry(entity)[0]) + Entry(entity)[1..];

            Text(entity.Name, LoreLimits.NameMaxLength, $"{what}'s name", required: true);
            Text(entity.Summary, LoreLimits.SummaryMaxLength, $"{what}'s summary");
            Defined(entity.CanonStatus, $"{what}'s Canon status");
            Reference(_types.ContainsKey(entity.EntityTypeId), $"{what} is of an entry type the backup does not hold.");
            Article(entity.Content, $"{what}'s article");

            if (version >= 9 && entity.Content is not null && entity.ArticleUpdatedAt is null)
            {
                Add(BackupIssueCodes.MissingMember, $"{what} has an article but no record of when it was saved.");
            }

            if (version >= 32 && entity.PrivateNote is { } note)
            {
                if (note.Content is null)
                {
                    Missing($"the text of {Entry(entity)}'s private note");
                }
                else
                {
                    Text(note.Content, PrivateNoteLimits.ContentMaxLength, $"{what}'s private note");
                }
            }

            var aliases = new HashSet<string>(StringComparer.Ordinal);
            foreach (var alias in Required(entity.Aliases, $"{what}'s aliases"))
            {
                if (Text(alias, LoreLimits.NameMaxLength, $"An alias of {Entry(entity)}", required: true) && !aliases.Add(alias))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} lists the alias {Quote(alias)} twice.");
                }
            }

            var tags = new HashSet<Guid>();
            foreach (var tagId in Required(entity.TagIds, $"{what}'s tags"))
            {
                Reference(_tags.Contains(tagId), $"{what} is tagged with a tag the backup does not hold.");

                if (!tags.Add(tagId))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} lists the same tag twice.");
                }
            }

            foreach (var value in Required(entity.FieldValues, $"{what}'s field values"))
            {
                if (value is null)
                {
                    Missing($"a field value of {Entry(entity)}");
                    continue;
                }

                Reference(_fieldOwner.ContainsKey(value.FieldDefinitionId), $"{what} has a value for a field the backup does not hold.");
                Text(value.TextValue, LoreLimits.TextValueMaxLength, $"A value of {Entry(entity)}");

                if (value.OptionId is { } option)
                {
                    Reference(_options.Contains(option), $"{what} has a value naming an option the backup does not hold.");
                }

                if (value.ReferencedEntityId is { } referenced)
                {
                    Reference(_entities.ContainsKey(referenced), $"{what} has a value pointing at an entry the backup does not hold.");

                    // The limit holds in the file as it does in the app: a restore would otherwise write a link the field refuses.
                    if (_fieldTargets.TryGetValue(value.FieldDefinitionId, out var limited)
                        && _entities.TryGetValue(referenced, out var linked)
                        && Refuses(limited.Field, linked.EntityTypeId))
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{what} links its field {Quote(limited.Field.Name)} to an entry of a type that field does not allow.");
                    }
                }

                if (value.EraId is { } era)
                {
                    Reference(_eras.Contains(era), $"{what} has a year counted in a date period the backup does not have.");
                }
            }

            if (entity.Image is { } image)
            {
                CheckImage(entity.Id, Entry(entity), image, what);
            }

            CheckFieldImages(entity.Id, entity.EntityTypeId, entity.FieldImages, what);
            CheckFieldAudios(entity.Id, entity.EntityTypeId, entity.FieldAudios, what);

            CheckRevisions(entity, what);
            CheckArticleRevisions(entity, what);
            CheckProgression(entity, what);
        }

        /// <summary>
        /// An entry's eras (since version 27) held to what a save allows: named, each name once, their places distinct, dates on
        /// the file's chronology, stories and scenes of this file, and overrides of this entry's own type's fields only - with
        /// options, links and years the file holds, a link within its field's limit, and nothing set beside "left empty".
        /// </summary>
        private void CheckProgression(BackupEntity entity, string what)
        {
            if (entity.Progression is not { } progression)
            {
                return;
            }

            var eras = Required(progression.Eras, $"{what}'s eras");

            if (eras.Count > ProgressionLimits.MaxEras)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} has more eras than LorEvolve keeps ({ProgressionLimits.MaxEras}).");
            }

            var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            var places = new HashSet<int>();

            foreach (var era in eras)
            {
                if (era is null)
                {
                    Missing($"an era of {Entry(entity)}");
                    continue;
                }

                var label = $"The era {Quote(era.Name)} of {Entry(entity)}";

                if (Text(era.Name, ProgressionLimits.NameMaxLength, $"{label}'s name", required: true) && !names.Add(era.Name.Trim()))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} has two eras named {Quote(era.Name)}.");
                }

                Text(era.Description, ProgressionLimits.DescriptionMaxLength, $"{label}'s description");

                if (era.SortOrder < 0 || !places.Add(era.SortOrder))
                {
                    Add(BackupIssueCodes.InvalidOrder, $"{label} has a place another era of the entry also has.");
                }

                if (era.Start is { } start)
                {
                    Point(start.EraId, start.Year, start.Month, start.MonthId, start.Day, $"{label}'s start");
                }

                if (era.End is { } end)
                {
                    Point(end.EraId, end.Year, end.Month, end.MonthId, end.Day, $"{label}'s end");
                }

                // The span is read on the file's own chronology, as a save reads it on the universe's: one that ends before
                // it starts would refuse every later save of the entry's eras.
                if (era.Start is { } from && era.End is { } to
                    && ChronologySpans.Lower(Value(from), Reckoning()) is { } lower
                    && ChronologySpans.Upper(Value(to), Reckoning()) is { } upper
                    && upper < lower)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{label} ends before it starts.");
                }

                var stories = Required(era.StoryIds, $"{label}'s stories");
                var scenes = Required(era.SceneIds, $"{label}'s scenes");

                if (stories.Count > ProgressionLimits.MaxStoriesPerEra || scenes.Count > ProgressionLimits.MaxScenesPerEra)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{label} covers more stories or scenes than LorEvolve keeps.");
                }

                foreach (var story in stories)
                {
                    Reference(_stories.Contains(story), $"{label} covers a story the backup does not hold.");
                }

                foreach (var scene in scenes)
                {
                    Reference(_sceneStory.ContainsKey(scene), $"{label} covers a scene the backup does not hold.");
                }

                if (stories.Distinct().Count() != stories.Count || scenes.Distinct().Count() != scenes.Count)
                {
                    Add(BackupIssueCodes.Duplicate, $"{label} lists the same story or scene twice.");
                }

                foreach (var value in Required(era.FieldValues, $"{label}'s fields"))
                {
                    if (value is null)
                    {
                        Missing($"a field of {label.ToLowerInvariant()}");
                        continue;
                    }

                    // Its type's own field, or one inherited from a type above it.
                    _typeParents ??= _types.ToDictionary(type => type.Key, type => type.Value.ParentId);
                    Reference(
                        _fieldOwner.TryGetValue(value.FieldDefinitionId, out var owner) && EntityTypeHierarchy.IsWithin(_typeParents, entity.EntityTypeId, owner),
                        $"{label} sets a field its entry's type does not have.");
                    Text(value.TextValue, LoreLimits.TextValueMaxLength, $"A value of {label.ToLowerInvariant()}");

                    var holdsValue = value.TextValue is not null || value.NumberValue is not null || value.BooleanValue is not null
                        || value.DateValue is not null || value.OptionId is not null || value.ReferencedEntityId is not null;

                    if (value.IsCleared && (holdsValue || value.EraId is not null))
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{label} both leaves a field empty and sets it.");
                    }
                    else if (value.IsCleared && _requiredFields.Contains(value.FieldDefinitionId))
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{label} leaves a required field empty.");
                    }
                    else if (!value.IsCleared && !holdsValue)
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{label} sets a field to nothing.");
                    }

                    if (value.OptionId is { } option)
                    {
                        Reference(_options.Contains(option), $"{label} names an option the backup does not hold.");
                    }

                    if (value.ReferencedEntityId is { } referenced)
                    {
                        Reference(_entities.ContainsKey(referenced), $"{label} links to an entry the backup does not hold.");

                        if (_fieldTargets.TryGetValue(value.FieldDefinitionId, out var limited)
                            && _entities.TryGetValue(referenced, out var linked)
                            && Refuses(limited.Field, linked.EntityTypeId))
                        {
                            Add(BackupIssueCodes.InvalidValue, $"{label} links its field {Quote(limited.Field.Name)} to an entry of a type that field does not allow.");
                        }
                    }

                    if (value.EraId is { } year)
                    {
                        Reference(_eras.Contains(year), $"{label} has a year counted in a date period the backup does not have.");
                    }
                }
            }

            CheckForms(entity, progression, what);
            CheckAppearances(entity, progression, what);

            var numbers = new HashSet<int>();
            foreach (var revision in Required(progression.Revisions, $"{what}'s saved versions of its eras"))
            {
                if (revision is null)
                {
                    Missing($"a saved version of the eras of {Entry(entity)}");
                    continue;
                }

                if (!numbers.Add(revision.Number))
                {
                    Add(BackupIssueCodes.Duplicate, $"The eras of {Entry(entity)} have two saved versions numbered {revision.Number}.");
                }

                Defined(revision.Kind, $"Version {revision.Number} of the eras of {Entry(entity)}");

                if (revision.Snapshot?.Eras is null)
                {
                    Missing($"what version {revision.Number} of the eras of {Entry(entity)} held");
                }
            }
        }

        private void CheckRevisions(BackupEntity entity, string what)
        {
            var numbers = new HashSet<int>();

            foreach (var revision in Required(entity.Revisions, $"{what}'s saved versions"))
            {
                if (revision is null)
                {
                    Missing($"a saved version of {Entry(entity)}");
                    continue;
                }

                var label = $"Version {revision.Number} of {Entry(entity)}";

                if (!numbers.Add(revision.Number))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} has two saved versions numbered {revision.Number}.");
                }

                Defined(revision.Kind, $"{label}'s kind");
                Flags(revision.Changes, $"{label}'s changes");
                Defined(revision.CanonStatus, $"{label}'s Canon status");
                Text(revision.EntityTypeName, LoreLimits.NameMaxLength, $"{label}'s type name", required: true);
                Text(revision.Name, LoreLimits.NameMaxLength, $"{label}'s name", required: true);
                Text(revision.Summary, LoreLimits.SummaryMaxLength, $"{label}'s summary");

                // A version from before articles had their own history holds the article as it read then, and it is
                // still shown - so it has to be a document the editor may render, like any article.
                Article(revision.Content, $"{label}'s copy of the article");

                foreach (var alias in Required(revision.Aliases, $"{label}'s aliases"))
                {
                    Text(alias, LoreLimits.NameMaxLength, $"An alias in {label.ToLowerInvariant()}", required: true);
                }

                foreach (var tag in Required(revision.Tags, $"{label}'s tags"))
                {
                    Text(tag, LoreLimits.TagMaxLength, $"A tag in {label.ToLowerInvariant()}", required: true);
                }

                foreach (var value in Required(revision.FieldValues, $"{label}'s field values"))
                {
                    if (value is null)
                    {
                        Missing($"a field value in {label.ToLowerInvariant()}");
                        continue;
                    }

                    Text(value.FieldName, LoreLimits.NameMaxLength, $"A field name in {label.ToLowerInvariant()}", required: true);
                    Defined(value.Kind, $"A field kind in {label.ToLowerInvariant()}");
                    Text(value.TextValue, LoreLimits.TextValueMaxLength, $"A value in {label.ToLowerInvariant()}");
                    Text(value.OptionValue, LoreLimits.OptionMaxLength, $"An option in {label.ToLowerInvariant()}");
                    Text(value.ReferencedEntityName, LoreLimits.NameMaxLength, $"An entry name in {label.ToLowerInvariant()}");
                    Text(value.EraLabel, ChronologyLimits.NameMaxLength, $"A date period label in {label.ToLowerInvariant()}");
                }
            }
        }

        private void CheckArticleRevisions(BackupEntity entity, string what)
        {
            if (version < 9)
            {
                return;
            }

            var numbers = new HashSet<int>();

            foreach (var revision in Required(entity.ArticleRevisions, $"{what}'s saved article versions", since: 9))
            {
                if (revision is null)
                {
                    Missing($"a saved version of the article of {Entry(entity)}");
                    continue;
                }

                if (!numbers.Add(revision.Number))
                {
                    Add(BackupIssueCodes.Duplicate, $"The article of {Entry(entity)} has two saved versions numbered {revision.Number}.");
                }

                Defined(revision.Kind, $"Version {revision.Number} of the article of {Entry(entity)}");

                if (revision.Content is null)
                {
                    Missing($"the text of version {revision.Number} of the article of {Entry(entity)}");
                }
                else
                {
                    Article(revision.Content, $"Version {revision.Number} of the article of {Entry(entity)}");
                }
            }
        }

        // ---------- Relationships ----------

        /// <summary>
        /// An entry's forms and abilities (since version 29) held to what a save allows: named, each name once in its list,
        /// places distinct, and every era, scene, moment and form they name one of this file's - eras and forms of this entry.
        /// </summary>
        private void CheckForms(BackupEntity entity, BackupProgression progression, string what)
        {
            var eras = (progression.Eras ?? []).OfType<BackupEntityEra>().Select(era => era.Id).ToHashSet();
            var forms = (progression.Forms ?? []).OfType<BackupForm>().Select(form => form.Id).ToHashSet();
            _momentIds ??= [.. (payload.TimelineEntries ?? []).OfType<BackupTimelineEntry>().Select(moment => moment.Id)];

            void Common(string label, string? name, string? description, Guid? unlockEra, Guid? unlockScene, Guid? unlockMoment,
                IReadOnlyList<Guid>? eraIds, IReadOnlyList<Guid>? sceneIds, HashSet<string> names)
            {
                if (Text(name, ProgressionLimits.NameMaxLength, $"{label}'s name", required: true) && !names.Add(name!.Trim()))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} has two of these named {Quote(name)}.");
                }

                Text(description, ProgressionLimits.DescriptionMaxLength, $"{label}'s description");

                if (unlockEra is { } era)
                {
                    Reference(eras.Contains(era), $"{label} was first unlocked in an era its entry does not have.");
                }

                if (unlockScene is { } scene)
                {
                    Reference(_sceneStory.ContainsKey(scene), $"{label} was first unlocked in a scene the backup does not hold.");
                }

                if (unlockMoment is { } moment)
                {
                    Reference(_momentIds.Contains(moment), $"{label} was first unlocked at a moment the backup does not hold.");
                }

                foreach (var available in Required(eraIds, $"{label}'s eras"))
                {
                    Reference(eras.Contains(available), $"{label} is available in an era its entry does not have.");
                }

                foreach (var used in Required(sceneIds, $"{label}'s scenes"))
                {
                    Reference(_sceneStory.ContainsKey(used), $"{label} is used in a scene the backup does not hold.");
                }
            }

            var formNames = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            var formPlaces = new HashSet<int>();
            foreach (var form in progression.Forms ?? [])
            {
                if (form is null)
                {
                    Missing($"a form of {Entry(entity)}");
                    continue;
                }

                if (form.SortOrder < 0 || !formPlaces.Add(form.SortOrder))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} has two forms in one place, or one in no place.");
                }

                Common($"The form {Quote(form.Name)} of {Entry(entity)}", form.Name, form.Description, form.UnlockEraId, form.UnlockSceneId,
                    form.UnlockMomentId, form.EraIds, form.SceneIds, formNames);
            }

            var abilityNames = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            var abilityPlaces = new HashSet<int>();
            foreach (var ability in progression.Abilities ?? [])
            {
                if (ability is null)
                {
                    Missing($"an ability of {Entry(entity)}");
                    continue;
                }

                if (ability.SortOrder < 0 || !abilityPlaces.Add(ability.SortOrder))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} has two abilities in one place, or one in no place.");
                }

                var label = $"The ability {Quote(ability.Name)} of {Entry(entity)}";
                Common(label, ability.Name, ability.Description, ability.UnlockEraId, ability.UnlockSceneId, ability.UnlockMomentId,
                    ability.EraIds, ability.SceneIds, abilityNames);

                foreach (var form in Required(ability.FormIds, $"{label}'s forms"))
                {
                    Reference(forms.Contains(form), $"{label} belongs to a form its entry does not have.");
                }
            }

            if ((progression.Forms?.Count ?? 0) > ProgressionLimits.MaxForms || (progression.Abilities?.Count ?? 0) > ProgressionLimits.MaxAbilities)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} has more forms or abilities than LorEvolve keeps.");
            }
        }

        /// <summary>
        /// An entry's appearances (since version 30) held to what a save allows - labelled, each label once, eras and forms of
        /// this entry, scenes of this file - and each picture to what an upload allows, at exactly the path LorEvolve would write.
        /// </summary>
        private void CheckAppearances(BackupEntity entity, BackupProgression progression, string what)
        {
            var eras = (progression.Eras ?? []).OfType<BackupEntityEra>().Select(era => era.Id).ToHashSet();
            var forms = (progression.Forms ?? []).OfType<BackupForm>().Select(form => form.Id).ToHashSet();
            var labels = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);

            foreach (var appearance in progression.Appearances ?? [])
            {
                if (appearance is null)
                {
                    Missing($"an appearance of {Entry(entity)}");
                    continue;
                }

                var label = $"The appearance {Quote(appearance.Label)} of {Entry(entity)}";
                if (Text(appearance.Label, ProgressionLimits.NameMaxLength, $"{label}'s label", required: true) && !labels.Add(appearance.Label!.Trim()))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} has two appearances labelled {Quote(appearance.Label)}.");
                }

                Text(appearance.Notes, ProgressionLimits.DescriptionMaxLength, $"{label}'s notes");

                foreach (var era in Required(appearance.EraIds, $"{label}'s eras"))
                {
                    Reference(eras.Contains(era), $"{label} belongs to an era its entry does not have.");
                }

                foreach (var form in Required(appearance.FormIds, $"{label}'s forms"))
                {
                    Reference(forms.Contains(form), $"{label} is a look of a form its entry does not have.");
                }

                foreach (var scene in Required(appearance.SceneIds, $"{label}'s scenes"))
                {
                    Reference(_sceneStory.ContainsKey(scene), $"{label} is seen in a scene the backup does not hold.");
                }

                var images = Required(appearance.Images, $"{label}'s pictures").ToList();
                if (images.Count > ProgressionLimits.MaxImagesPerAppearance)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{label} holds more pictures than LorEvolve keeps.");
                }

                foreach (var image in images)
                {
                    if (image is null)
                    {
                        Missing($"a picture of {label}");
                        continue;
                    }

                    CheckAppearanceImage(entity, image, label);
                }
            }

            if ((progression.Appearances?.Count ?? 0) > ProgressionLimits.MaxAppearances)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} has more appearances than LorEvolve keeps.");
            }
        }

        private void CheckAppearanceImage(BackupEntity entity, BackupAppearanceImage image, string label)
        {
            if (!ImageContentTypes.IsStoredOriginal(image.ContentType))
            {
                Add(BackupIssueCodes.InvalidImage, $"{label} has a picture of a kind LorEvolve does not store.");
                return;
            }

            var expected = BackupArchive.AppearanceMediaPathFor(entity.Id, image.Id, image.ContentType);
            if (!string.Equals(image.MediaPath, expected, StringComparison.Ordinal))
            {
                Add(BackupIssueCodes.InvalidImage, $"{label} names a picture at a place LorEvolve would not have put it.");
                return;
            }

            _referencedMedia.Add(expected);

            if (opened.MediaLength(expected) is not { } length)
            {
                Add(BackupIssueCodes.MissingMedia, $"A picture of {label} is missing from the archive.");
                return;
            }

            if (length != image.ByteSize || image.ByteSize <= 0 || image.ByteSize > BackupRestoreLimits.MaxMediaBytes)
            {
                Add(BackupIssueCodes.InvalidImage, $"A picture of {label} is not the size the backup says it is.");
            }

            if (image.Width <= 0 || image.Height <= 0 || image.Width > ImagePreparation.MaxSide || image.Height > ImagePreparation.MaxSide)
            {
                Add(BackupIssueCodes.InvalidImage, $"A picture of {label} has dimensions LorEvolve does not accept.");
            }

            Text(image.FileName, StoredImageLimits.FileNameMaxLength, $"The file name of a picture of {label}");
        }
    }
}
