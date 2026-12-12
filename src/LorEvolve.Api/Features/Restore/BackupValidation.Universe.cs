using LorEvolve.Api.Features.Chronology;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Media;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Publishing;
using LorEvolve.Api.Features.TypeTemplates;
using LorEvolve.Api.Features.Universes;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The universe-level part of a backup's content checks: type templates, the universe row, artwork, eras and calendar.</summary>
internal static partial class BackupValidation
{
    private sealed partial class ContentChecks
    {
        private void CheckTypeTemplates(IReadOnlyList<BackupTypeTemplate> templates)
        {
            if (templates.Count > TypeTemplateEndpoints.MaxTemplatesPerUniverse)
            {
                Add(BackupIssueCodes.InvalidValue, $"The backup has {templates.Count} type templates. LorEvolve keeps at most {TypeTemplateEndpoints.MaxTemplatesPerUniverse}.");
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var template in templates)
            {
                if (template is null)
                {
                    Missing("a type template");
                    continue;
                }

                var what = $"The type template \"{template.Name}\"";

                if (Text(template.Name, LoreLimits.NameMaxLength, "A type template's name", required: true)
                    && !names.Add(template.Name.Trim()))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} is named twice.");
                }

                Text(template.Description, LoreLimits.DescriptionMaxLength, $"{what}'s description");
                Text(template.Icon, LoreLimits.IconMaxLength, $"{what}'s icon");
                Accent(template.AccentColor, $"{what}'s colour");

                var fields = Required(template.Fields, $"{what}'s fields");

                if (fields.Count > ProjectEntityTypeEndpoints.MaxFieldsPerType)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has {fields.Count} fields. LorEvolve keeps at most {ProjectEntityTypeEndpoints.MaxFieldsPerType}.");
                }

                var fieldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var field in fields)
                {
                    if (field is null)
                    {
                        Missing($"a field of {what}");
                        continue;
                    }

                    if (Text(field.Name, LoreLimits.NameMaxLength, $"A field of {what}", required: true)
                        && !fieldNames.Add(field.Name.Trim()))
                    {
                        Add(BackupIssueCodes.Duplicate, $"{what} has two fields named \"{field.Name}\".");
                    }

                    if (!Enum.IsDefined(field.Kind) || field.Kind == EntityFieldKind.EntityReference)
                    {
                        Add(BackupIssueCodes.InvalidValue, $"A field of {what} is of a kind a template cannot hold.");
                    }

                    if (field.ImageShape is { } shape && (field.Kind != EntityFieldKind.Image || !Enum.IsDefined(shape)))
                    {
                        Add(BackupIssueCodes.InvalidValue, $"A field of {what} has a picture shape it cannot hold.");
                    }

                    var options = Required(field.Options, $"the choices of a field of {what}");

                    if (options.Count > ProjectEntityTypeEndpoints.MaxOptionsPerField)
                    {
                        Add(BackupIssueCodes.InvalidValue, $"A field of {what} has {options.Count} choices. LorEvolve keeps at most {ProjectEntityTypeEndpoints.MaxOptionsPerField}.");
                    }

                    foreach (var option in options)
                    {
                        if (option is null)
                        {
                            Missing($"a choice of a field of {what}");
                            continue;
                        }

                        Text(option.Value, LoreLimits.OptionMaxLength, $"A choice of a field of {what}", required: true);
                    }
                }
            }
        }

        // ---------- Universe ----------

        private void CheckUniverse(BackupUniverse universe)
        {
            // The universe's own id is never used - a restore is a new universe - so it is not registered.
            Text(universe.Name, UniverseConfiguration.NameMaxLength, "The universe's name", required: true);
            Text(universe.Description, UniverseConfiguration.DescriptionMaxLength, "The universe's description");
            Accent(universe.AccentColor, "The universe's colour");

            // Its public details (version 15). Only their shape: nothing here decides anything is public.
            Text(universe.PublicSummary, PublicationLimits.SummaryMaxLength, "The universe's public summary");

            // Its attribution (version 17): a work is only ever named beside the creator it is by.
            Text(universe.OriginalCreator, PublicationLimits.OriginalCreatorMaxLength, "The universe's original creator");
            Text(universe.OriginalWork, PublicationLimits.OriginalWorkMaxLength, "The universe's original work");
            if (string.IsNullOrWhiteSpace(universe.OriginalCreator) && !string.IsNullOrWhiteSpace(universe.OriginalWork))
            {
                Add(BackupIssueCodes.InvalidValue, "The universe names an original work without its original creator.");
            }

            if (universe.Category is { } category)
            {
                Defined(category, "The universe's category");
            }

            if (universe.Genres is { } genres)
            {
                if (genres.Any(genre => !PublicationRules.IsOneGenre(genre)))
                {
                    Add(BackupIssueCodes.InvalidValue, "The universe's genres include one LorEvolve does not know.");
                }
                else if (genres.Distinct().Count() != genres.Count)
                {
                    Add(BackupIssueCodes.InvalidValue, "The universe names one genre twice.");
                }
                else if (genres.Count > PublicationLimits.MaxGenres)
                {
                    Add(BackupIssueCodes.InvalidValue, $"The universe names {genres.Count} genres. A universe can have at most {PublicationLimits.MaxGenres}.");
                }
            }

            if (universe.Artwork is { } artwork)
            {
                CheckArtwork(artwork);
            }
        }

        private void CheckArtwork(BackupUniverseArtwork artwork)
        {
            if (!ImageContentTypes.IsStoredOriginal(artwork.ContentType))
            {
                Add(BackupIssueCodes.InvalidImage, "The universe's artwork is a picture of a kind LorEvolve does not store.");
                return;
            }

            // As for an entry's picture: the path must be exactly the one LorEvolve would have built.
            var expected = BackupArchive.ArtworkPathFor(artwork.ContentType);

            if (!string.Equals(artwork.MediaPath, expected, StringComparison.Ordinal))
            {
                Add(BackupIssueCodes.InvalidImage, "The universe's artwork is named at a place LorEvolve would not have put it.");
                return;
            }

            _referencedMedia.Add(expected);

            if (opened.MediaLength(expected) is not { } length)
            {
                Add(BackupIssueCodes.MissingMedia, "The universe's artwork is missing from the archive.");
                return;
            }

            if (length != artwork.ByteSize || artwork.ByteSize <= 0 || artwork.ByteSize > BackupRestoreLimits.MaxMediaBytes)
            {
                Add(BackupIssueCodes.InvalidImage, "The universe's artwork is not the size the backup says it is.");
            }

            if (artwork.Width <= 0 || artwork.Height <= 0 || artwork.Width > ImagePreparation.MaxSide || artwork.Height > ImagePreparation.MaxSide)
            {
                Add(BackupIssueCodes.InvalidImage, "The universe's artwork has dimensions LorEvolve does not accept.");
            }

            Text(artwork.FileName, StoredImageLimits.FileNameMaxLength, "The file name of the universe's artwork");

            if (artwork.Crop is null)
            {
                Missing("the framing of the universe's artwork");
            }
            else if (ImagePreparation.CheckCrop(new ImageCrop(artwork.Crop.X, artwork.Crop.Y, artwork.Crop.Width, artwork.Crop.Height), ImageFrame.Card) is { } badCrop)
            {
                Add(BackupIssueCodes.InvalidImage, $"The card framing of the universe's artwork cannot be used: {badCrop}");
            }
        }

        // ---------- Eras ----------

        private void RegisterEras(IReadOnlyList<BackupChronologyEra> eras)
        {
            if (eras.Count > ChronologyLimits.MaxEras)
            {
                Add(BackupIssueCodes.InvalidValue, $"The backup has {eras.Count} date periods. A universe can have at most {ChronologyLimits.MaxEras}.");
            }

            var places = new HashSet<int>();

            foreach (var era in eras)
            {
                if (era is null)
                {
                    Missing("a date period");
                    continue;
                }

                var what = $"The date period {Quote(era.Name)}";
                Register(era.Id, what);
                _eras.Add(era.Id);
                Text(era.Name, ChronologyLimits.NameMaxLength, $"{what}'s name", required: true);
                Text(era.Abbreviation, ChronologyLimits.AbbreviationMaxLength, $"{what}'s short label");
                Defined(era.Direction, $"{what}'s direction");
                Defined(era.LabelPosition, $"{what}'s label position");

                if (!places.Add(era.SortOrder))
                {
                    Add(BackupIssueCodes.InvalidOrder, $"{what} claims the same place in the order as another date period.");
                }
            }
        }

        // ---------- Calendar ----------

        /// <summary>
        /// The custom calendar (version 22): at least one month, each with its own id, a unique name ignoring case, a length
        /// within the bound and its own place. Its months are what custom dates are checked against.
        /// </summary>
        private void RegisterCalendar(BackupChronologyCalendar? calendar)
        {
            if (calendar is null)
            {
                return;
            }

            _hasCalendar = true;
            Register(calendar.Id, "The calendar");

            var months = Required(calendar.Months, "the calendar's months");
            if (months.Count is 0 or > ChronologyLimits.MaxMonths)
            {
                Add(BackupIssueCodes.InvalidValue, $"The calendar has {months.Count} months. A calendar has from 1 to {ChronologyLimits.MaxMonths}.");
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var places = new HashSet<int>();

            foreach (var month in months)
            {
                if (month is null)
                {
                    Missing("a month of the calendar");
                    continue;
                }

                var what = $"The month {Quote(month.Name)}";
                Register(month.Id, what);
                _monthDays[month.Id] = month.DayCount;

                if (Text(month.Name, ChronologyLimits.NameMaxLength, $"{what}'s name", required: true) && !names.Add(month.Name.Trim()))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} has the same name as another month.");
                }

                Text(month.Abbreviation, ChronologyLimits.AbbreviationMaxLength, $"{what}'s short name");

                if (month.DayCount < 1 || month.DayCount > ChronologyLimits.MaxDaysInMonth)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has {month.DayCount} days. A month has from 1 to {ChronologyLimits.MaxDaysInMonth}.");
                }

                if (!places.Add(month.SortOrder))
                {
                    Add(BackupIssueCodes.InvalidOrder, $"{what} claims the same place in the year as another month.");
                }
            }
        }

        // ---------- Types and fields ----------
    }
}
