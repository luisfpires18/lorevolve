using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Maps;
using LorEvolve.Api.Features.Media;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The map part of a backup's content checks: maps, calibration and map pictures.</summary>
internal static partial class BackupValidation
{
    private sealed partial class ContentChecks
    {
        /// <summary>
        /// Maps (issue #52, since version 34): each named once per universe within bounds, its picture at the place LorEvolve would
        /// have written it and of a kind it stores, and every pin titled, within bounds, on the map (finite fractions from 0 to
        /// 1), standing for an entry the file holds or for none, and no entry pinned twice on one map.
        /// </summary>
        private void CheckMaps(IReadOnlyList<BackupMap> maps)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);

            if (maps.Count > MapLimits.MaxMapsPerUniverse)
            {
                Add(BackupIssueCodes.InvalidValue, "The backup holds more maps than a universe keeps.");
            }

            foreach (var map in maps)
            {
                if (map is null)
                {
                    Missing("a map");
                    continue;
                }

                var what = $"The map {Quote(map.Name)}";
                Register(map.Id, what);

                if (Text(map.Name, MapLimits.NameMaxLength, $"{what}'s name", required: true) && !names.Add(map.Name.Trim()))
                {
                    Add(BackupIssueCodes.Duplicate, $"Two maps are both called {Quote(map.Name)}.");
                }

                Text(map.Description, MapLimits.DescriptionMaxLength, $"{what}'s description");

                if (map.Image is null)
                {
                    Missing($"the picture of {what}");
                }
                else
                {
                    CheckMapImage(map, what);
                }

                if (map.Calibration is { } calibration)
                {
                    CheckCalibration(map, calibration, what);
                }

                var pins = Required(map.Pins, $"{what}'s pins");
                if (pins.Count > MapLimits.MaxPinsPerMap)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has more pins than a map holds.");
                }

                var pinned = new HashSet<Guid>();
                foreach (var pin in pins)
                {
                    if (pin is null)
                    {
                        Missing($"a pin of {what}");
                        continue;
                    }

                    var label = $"The pin {Quote(pin.Title)} on {what}";
                    Register(pin.Id, label);
                    Text(pin.Title, MapLimits.NameMaxLength, $"{label}'s title", required: true);
                    Text(pin.Note, MapLimits.NoteMaxLength, $"{label}'s note");

                    if (!double.IsFinite(pin.X) || !double.IsFinite(pin.Y) || pin.X < 0 || pin.X > 1 || pin.Y < 0 || pin.Y > 1)
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{label} is not on the map.");
                    }

                    if (pin.EntityId is { } entityId)
                    {
                        Reference(_entities.ContainsKey(entityId), $"{label} stands for an entry the backup does not hold.");

                        if (!pinned.Add(entityId))
                        {
                            Add(BackupIssueCodes.Duplicate, $"{what} pins the same entry twice.");
                        }
                    }
                }
            }
        }

        /// <summary>A map's scale (since version 35): two points on the picture at least a pixel apart, a distance above zero, a named unit.</summary>
        private void CheckCalibration(BackupMap map, BackupMapCalibration calibration, string what)
        {
            var points = new[] { calibration.X1, calibration.Y1, calibration.X2, calibration.Y2 };
            if (points.Any(point => !double.IsFinite(point) || point < 0 || point > 1))
            {
                Add(BackupIssueCodes.InvalidValue, $"{what}'s scale names a point off the map.");
            }
            else if (map.Image is not null
                && MapGeography.PixelDistance(calibration.X1, calibration.Y1, calibration.X2, calibration.Y2, map.Image.Width, map.Image.Height) < MapCalibrationLimits.MinPointSeparationPixels)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what}'s scale names two points that are one point.");
            }

            if (!double.IsFinite(calibration.Distance) || calibration.Distance <= 0)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what}'s scale has no distance above zero.");
            }

            if (Text(calibration.Unit, MapCalibrationLimits.UnitMaxLength, $"{what}'s unit of distance", required: true)
                && calibration.Unit.Any(char.IsControl))
            {
                Add(BackupIssueCodes.InvalidValue, $"{what}'s unit of distance holds control characters.");
            }
        }

        private void CheckMapImage(BackupMap map, string what)
        {
            var image = map.Image;
            if (!ImageContentTypes.IsStoredOriginal(image.ContentType))
            {
                Add(BackupIssueCodes.InvalidImage, $"{what} has a picture of a kind LorEvolve does not store.");
                return;
            }

            var expected = BackupArchive.MapMediaPathFor(map.Id, image.ContentType);
            if (!string.Equals(image.MediaPath, expected, StringComparison.Ordinal))
            {
                Add(BackupIssueCodes.InvalidImage, $"{what} names a picture at a place LorEvolve would not have put it.");
                return;
            }

            _referencedMedia.Add(expected);

            if (opened.MediaLength(expected) is not { } length)
            {
                Add(BackupIssueCodes.MissingMedia, $"The picture of {what} is missing from the archive.");
                return;
            }

            if (length != image.ByteSize || image.ByteSize <= 0 || image.ByteSize > BackupRestoreLimits.MaxMediaBytes)
            {
                Add(BackupIssueCodes.InvalidImage, $"The picture of {what} is not the size the backup says it is.");
            }

            if (image.Width <= 0 || image.Height <= 0 || image.Width > ImagePreparation.MaxSide || image.Height > ImagePreparation.MaxSide)
            {
                Add(BackupIssueCodes.InvalidImage, $"The picture of {what} has dimensions LorEvolve does not accept.");
            }

            Text(image.FileName, StoredImageLimits.FileNameMaxLength, $"The file name of the picture of {what}");
        }

        // ---------- The archive ----------
    }
}
