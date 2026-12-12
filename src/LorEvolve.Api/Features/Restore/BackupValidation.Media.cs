using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Media;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The entry picture and audio part of a backup's content checks.</summary>
internal static partial class BackupValidation
{
    private sealed partial class ContentChecks
    {
        /// <summary>An image field's shape (version 48): on an Image field only, one LorEvolve knows; no Image field before 48.</summary>
        private void CheckImageField(BackupFieldDefinition field, string fieldWhat)
        {
            if (field.Kind == EntityFieldKind.Image)
            {
                if (version < 48)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{fieldWhat} is an image field, which a backup of this version cannot hold.");
                }

                _imageFields[field.Id] = field.ImageShape;
            }

            if (field.Kind == EntityFieldKind.Audio)
            {
                if (version < 65)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{fieldWhat} is an audio field, which a backup of this version cannot hold.");
                }

                _audioFields.Add(field.Id);
            }

            if (field.ImageShape is { } shape && (field.Kind != EntityFieldKind.Image || !Enum.IsDefined(shape)))
            {
                Add(BackupIssueCodes.InvalidValue, $"{fieldWhat} has a crop shape LorEvolve cannot use.");
            }
        }

        /// <summary>
        /// An entry's pictures in its image fields (version 48, Issue #238): each in an Image field of the entry's own type or a
        /// type above it, one per field, at the path LorEvolve would have built, the size the backup says, with a frame that
        /// fits the field's shape. The pixels are checked by <see cref="CheckFieldImagesAsync"/>.
        /// </summary>
        private void CheckFieldImages(Guid entityId, Guid typeId, IReadOnlyList<BackupFieldImage>? images, string what)
        {
            var seen = new HashSet<Guid>();

            foreach (var image in images ?? [])
            {
                if (image is null)
                {
                    Missing($"a field picture of {what}");
                    continue;
                }

                _typeParents ??= _types.ToDictionary(type => type.Key, type => type.Value.ParentId);
                if (!_imageFields.TryGetValue(image.FieldDefinitionId, out var shape)
                    || !_fieldOwner.TryGetValue(image.FieldDefinitionId, out var owner)
                    || !EntityTypeHierarchy.IsWithin(_typeParents, typeId, owner))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} has a picture for a field that is not an image field of its type.");
                    continue;
                }

                if (!seen.Add(image.FieldDefinitionId))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} has two pictures for the same field.");
                    continue;
                }

                CheckStoredPicture(
                    image,
                    BackupArchive.FieldImageMediaPathFor(entityId, image.FieldDefinitionId, image.ContentType),
                    EntityFieldImageEndpoints.FrameFor(shape),
                    what);
            }
        }

        /// <summary>
        /// An entry's tracks in its audio fields (version 65): each in an Audio field of the entry's own type or a type above
        /// it, one per field, at the path LorEvolve would have built, in the archive at the size the backup says. The bytes
        /// are checked to be an MP3 by <see cref="CheckFieldAudiosAsync"/>.
        /// </summary>
        private void CheckFieldAudios(Guid entityId, Guid typeId, IReadOnlyList<BackupFieldAudio>? tracks, string what)
        {
            var seen = new HashSet<Guid>();

            foreach (var track in tracks ?? [])
            {
                if (track is null)
                {
                    Missing($"an audio track of {what}");
                    continue;
                }

                _typeParents ??= _types.ToDictionary(type => type.Key, type => type.Value.ParentId);
                if (!_audioFields.Contains(track.FieldDefinitionId)
                    || !_fieldOwner.TryGetValue(track.FieldDefinitionId, out var owner)
                    || !EntityTypeHierarchy.IsWithin(_typeParents, typeId, owner))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} has a track for a field that is not an audio field of its type.");
                    continue;
                }

                if (!seen.Add(track.FieldDefinitionId))
                {
                    Add(BackupIssueCodes.Duplicate, $"{what} has two tracks for the same field.");
                    continue;
                }

                var expected = BackupArchive.FieldAudioMediaPathFor(entityId, track.FieldDefinitionId);
                if (!string.Equals(track.MediaPath, expected, StringComparison.Ordinal))
                {
                    Add(BackupIssueCodes.InvalidImage, $"{what} names an audio track at a place LorEvolve would not have put it.");
                    continue;
                }

                _referencedMedia.Add(expected);

                if (opened.MediaLength(expected) is not { } length)
                {
                    Add(BackupIssueCodes.MissingMedia, $"An audio track of {what} is missing from the archive.");
                    continue;
                }

                if (length != track.ByteSize || track.ByteSize <= 0 || track.ByteSize > EntityFieldAudioEndpoints.MaxUploadBytes)
                {
                    Add(BackupIssueCodes.InvalidImage, $"An audio track of {what} is not the size the backup says it is.");
                }

                Text(track.FileName, StoredImageLimits.FileNameMaxLength, $"The file name of an audio track of {what}");
            }
        }

        /// <summary>
        /// One stored picture of the field image shape (an image field's, Issue #238, or a comic node's, #295): a kind LorEvolve
        /// stores, at <paramref name="expected"/>, in the archive at the size the backup says, with sane dimensions and a frame
        /// that fits <paramref name="frame"/>.
        /// </summary>
        private void CheckStoredPicture(BackupFieldImage image, string expected, ImageFrame frame, string what)
        {
            if (!ImageContentTypes.IsStoredOriginal(image.ContentType))
            {
                Add(BackupIssueCodes.InvalidImage, $"{what} has a field picture of a kind LorEvolve does not store.");
                return;
            }

            if (!string.Equals(image.MediaPath, expected, StringComparison.Ordinal))
            {
                Add(BackupIssueCodes.InvalidImage, $"{what} names a field picture at a place LorEvolve would not have put it.");
                return;
            }

            _referencedMedia.Add(expected);

            if (opened.MediaLength(expected) is not { } length)
            {
                Add(BackupIssueCodes.MissingMedia, $"A field picture of {what} is missing from the archive.");
                return;
            }

            if (length != image.ByteSize || image.ByteSize <= 0 || image.ByteSize > BackupRestoreLimits.MaxMediaBytes)
            {
                Add(BackupIssueCodes.InvalidImage, $"A field picture of {what} is not the size the backup says it is.");
            }

            if (image.Width <= 0 || image.Height <= 0 || image.Width > ImagePreparation.MaxSide || image.Height > ImagePreparation.MaxSide)
            {
                Add(BackupIssueCodes.InvalidImage, $"A field picture of {what} has dimensions LorEvolve does not accept.");
            }

            Text(image.FileName, StoredImageLimits.FileNameMaxLength, $"The file name of a field picture of {what}");

            if (image.Crop is not { } crop)
            {
                Missing($"the crop of a field picture of {what}");
            }
            else if (ImagePreparation.CheckCrop(new ImageCrop(crop.X, crop.Y, crop.Width, crop.Height), frame) is { } badCrop)
            {
                Add(BackupIssueCodes.InvalidImage, $"The crop of a field picture of {what} cannot be used: {badCrop}");
            }
        }

        private void CheckImage(Guid entityId, string name, BackupEntityImage image, string what)
        {
            if (!ImageContentTypes.IsStoredOriginal(image.ContentType))
            {
                Add(BackupIssueCodes.InvalidImage, $"{what} has a picture of a kind LorEvolve does not store.");
                return;
            }

            // The path is not trusted as written: it has to be exactly the one LorEvolve would have built from the
            // entry's own id and the picture's kind, which also keeps every read inside the archive's media folder.
            var expected = BackupArchive.MediaPathFor(entityId, image.ContentType);

            if (!string.Equals(image.MediaPath, expected, StringComparison.Ordinal))
            {
                Add(BackupIssueCodes.InvalidImage, $"{what} names its picture at a place LorEvolve would not have put it.");
                return;
            }

            _referencedMedia.Add(expected);

            if (opened.MediaLength(expected) is not { } length)
            {
                Add(BackupIssueCodes.MissingMedia, $"The picture of {name} is missing from the archive.");
                return;
            }

            if (length != image.ByteSize || image.ByteSize <= 0 || image.ByteSize > BackupRestoreLimits.MaxMediaBytes)
            {
                Add(BackupIssueCodes.InvalidImage, $"The picture of {name} is not the size the backup says it is.");
            }

            if (image.Width <= 0 || image.Height <= 0 || image.Width > ImagePreparation.MaxSide || image.Height > ImagePreparation.MaxSide)
            {
                Add(BackupIssueCodes.InvalidImage, $"The picture of {name} has dimensions LorEvolve does not accept.");
            }

            Text(image.FileName, StoredImageLimits.FileNameMaxLength, $"The file name of the picture of {name}");

            if (image.Crop is { } crop && ImagePreparation.CheckCrop(new ImageCrop(crop.X, crop.Y, crop.Width, crop.Height)) is { } badCrop)
            {
                Add(BackupIssueCodes.InvalidImage, $"The thumbnail framing of {name} cannot be used: {badCrop}");
            }
        }
    }
}
