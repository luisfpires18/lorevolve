using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Maps;
using LorEvolve.Api.Features.Media;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The picture checks of a backup: every stored picture decoded in full by the upload gate (map images, artwork, appearances, field images).</summary>
internal static partial class BackupValidation
{
    /// <summary>
    /// The universe's artwork, decoded in full and cut into its card by the same gate an upload goes through,
    /// with the 16:10 frame the backup recorded - so artwork that would fail the restore fails here.
    /// </summary>
    private static async Task<ValidatedImage?> CheckArtworkAsync(
        BackupUniverse universe,
        OpenedBackup opened,
        BackupIssueList issues,
        CancellationToken cancellationToken)
    {
        if (universe.Artwork is not { } artwork)
        {
            return null;
        }

        var bytes = await opened.ReadMediaAsync(artwork.MediaPath, cancellationToken);
        var crop = new ImageCrop(artwork.Crop.X, artwork.Crop.Y, artwork.Crop.Width, artwork.Crop.Height);

        using var stream = new MemoryStream(bytes, writable: false);
        PreparedImage? prepared;
        ImageRejection? rejection;

        try
        {
            (prepared, rejection) = await ImagePreparation.PrepareAsync(stream, bytes.Length, crop, ImageFrame.Card, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            (prepared, rejection) = (null, new ImageRejection(ImagePreparation.FileField, "That image could not be read."));
        }

        if (prepared is null)
        {
            issues.Add(BackupIssueCodes.InvalidImage, $"The universe's artwork could not be used: {rejection!.Message}");
            return null;
        }

        if (!string.Equals(prepared.ContentType, artwork.ContentType, StringComparison.Ordinal))
        {
            issues.Add(BackupIssueCodes.InvalidImage, "The universe's artwork is not the kind of image the backup says it is.");
            return null;
        }

        if (bytes.Length != artwork.ByteSize)
        {
            issues.Add(BackupIssueCodes.InvalidImage, "The universe's artwork is not the size the backup says it is.");
            return null;
        }

        return new ValidatedImage(
            universe.Id,
            artwork.MediaPath,
            prepared.ContentType,
            prepared.Extension,
            prepared.Width,
            prepared.Height,
            bytes.Length,
            prepared.Thumbnail);
    }

    // ---------- Pictures ----------

    private static async Task<Dictionary<Guid, ValidatedImage>> CheckImagesAsync(
        UniverseBackupPayload payload,
        OpenedBackup opened,
        BackupIssueList issues,
        CancellationToken cancellationToken)
    {
        // A project entry's profile picture (version 56, #286) goes through the same gate as a lore entry's.
        var withImages = payload.Entities.Select(entity => (entity.Id, Name: Entry(entity), entity.Image))
            .Concat((payload.ProjectEntities ?? []).Select(entry => (entry.Id, Name: $"the project entry {Quote(entry.Name)}", entry.Image)))
            .Where(owner => owner.Image is not null)
            .ToList();
        var results = new Dictionary<Guid, ValidatedImage>();
        using var gate = new SemaphoreSlim(BackupRestoreLimits.ImageConcurrency);

        await Task.WhenAll(withImages.Select(async entity =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                var image = entity.Image!;
                var bytes = await opened.ReadMediaAsync(image.MediaPath, cancellationToken);
                var crop = image.Crop is { } stored ? new ImageCrop(stored.X, stored.Y, stored.Width, stored.Height) : null;

                using var stream = new MemoryStream(bytes, writable: false);
                PreparedImage? prepared;
                ImageRejection? rejection;

                try
                {
                    (prepared, rejection) = await ImagePreparation.PrepareAsync(stream, bytes.Length, crop, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // The upload gate names the failures an author's own file produces; bytes built to break a decoder
                    // can fail in ways it does not, and those are a picture that cannot be used all the same.
                    (prepared, rejection) = (null, new ImageRejection(ImagePreparation.FileField, "That image could not be read."));
                }

                lock (results)
                {
                    if (prepared is null)
                    {
                        issues.Add(BackupIssueCodes.InvalidImage, $"The picture of {entity.Name} could not be used: {rejection!.Message}");
                    }
                    else if (!string.Equals(prepared.ContentType, image.ContentType, StringComparison.Ordinal))
                    {
                        issues.Add(BackupIssueCodes.InvalidImage, $"The picture of {entity.Name} is not the kind of image the backup says it is.");
                    }
                    else if (bytes.Length != image.ByteSize)
                    {
                        issues.Add(BackupIssueCodes.InvalidImage, $"The picture of {entity.Name} is not the size the backup says it is.");
                    }
                    else
                    {
                        results[entity.Id] = new ValidatedImage(
                            entity.Id,
                            image.MediaPath,
                            prepared.ContentType,
                            prepared.Extension,
                            prepared.Width,
                            prepared.Height,
                            bytes.Length,
                            prepared.Thumbnail);
                    }
                }
            }
            finally
            {
                gate.Release();
            }
        }));

        return results;
    }

    /// <summary>
    /// Every appearance picture (since version 30), decoded in full and cut into its centred square by the same gate an upload
    /// goes through. Keyed by the picture's id in the file.
    /// </summary>
    private static async Task<Dictionary<Guid, ValidatedImage>> CheckAppearanceImagesAsync(
        UniverseBackupPayload payload,
        OpenedBackup opened,
        BackupIssueList issues,
        CancellationToken cancellationToken)
    {
        var pictures = payload.Entities
            .SelectMany(entity => (entity.Progression?.Appearances ?? [])
                .SelectMany(appearance => appearance.Images.Select(image => (Entity: entity, Appearance: appearance, Image: image))))
            .ToList();
        var results = new Dictionary<Guid, ValidatedImage>();
        using var gate = new SemaphoreSlim(BackupRestoreLimits.ImageConcurrency);

        await Task.WhenAll(pictures.Select(async picture =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                var bytes = await opened.ReadMediaAsync(picture.Image.MediaPath, cancellationToken);
                using var stream = new MemoryStream(bytes, writable: false);
                PreparedImage? prepared;
                ImageRejection? rejection;

                try
                {
                    (prepared, rejection) = await ImagePreparation.PrepareAsync(stream, bytes.Length, null, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    (prepared, rejection) = (null, new ImageRejection(ImagePreparation.FileField, "That image could not be read."));
                }

                var what = $"A picture of the appearance {Quote(picture.Appearance.Label)} of {Entry(picture.Entity)}";
                lock (results)
                {
                    if (prepared is null)
                    {
                        issues.Add(BackupIssueCodes.InvalidImage, $"{what} could not be used: {rejection!.Message}");
                    }
                    else if (!string.Equals(prepared.ContentType, picture.Image.ContentType, StringComparison.Ordinal))
                    {
                        issues.Add(BackupIssueCodes.InvalidImage, $"{what} is not the kind of image the backup says it is.");
                    }
                    else if (bytes.Length != picture.Image.ByteSize)
                    {
                        issues.Add(BackupIssueCodes.InvalidImage, $"{what} is not the size the backup says it is.");
                    }
                    else
                    {
                        results[picture.Image.Id] = new ValidatedImage(
                            picture.Entity.Id,
                            picture.Image.MediaPath,
                            prepared.ContentType,
                            prepared.Extension,
                            prepared.Width,
                            prepared.Height,
                            bytes.Length,
                            prepared.Thumbnail);
                    }
                }
            }
            finally
            {
                gate.Release();
            }
        }));

        return results;
    }

    /// <summary>Every audio field's track (since version 65) read in full and checked to start as an MP3, as an upload is.</summary>
    private static async Task CheckFieldAudiosAsync(
        UniverseBackupPayload payload,
        OpenedBackup opened,
        BackupIssueList issues,
        CancellationToken cancellationToken)
    {
        var tracks = payload.Entities.Select(entity => (Name: Entry(entity), entity.FieldAudios))
            .Concat((payload.ProjectEntities ?? []).Select(entry => (Name: $"the project entry {Quote(entry.Name)}", entry.FieldAudios)))
            .SelectMany(owner => (owner.FieldAudios ?? []).Select(track => (owner.Name, Track: track)));

        foreach (var (name, track) in tracks)
        {
            var bytes = await opened.ReadMediaAsync(track.MediaPath, cancellationToken);
            if (!EntityFieldAudioEndpoints.LooksLikeMp3(bytes))
            {
                issues.Add(BackupIssueCodes.InvalidImage, $"An audio track of {name} is not an MP3.");
            }
        }
    }

    /// <summary>
    /// Every image field's picture (since version 48, Issue #238), decoded in full and cut to its field's shape with the crop
    /// the backup recorded, by the same gate an upload goes through. Keyed by (entry, field) in the file.
    /// </summary>
    private static async Task<Dictionary<(Guid EntityId, Guid FieldId), ValidatedImage>> CheckFieldImagesAsync(
        UniverseBackupPayload payload,
        OpenedBackup opened,
        BackupIssueList issues,
        CancellationToken cancellationToken)
    {
        var shapes = payload.EntityTypes
            .SelectMany(type => type.Fields)
            .Where(field => field.Kind == EntityFieldKind.Image)
            .ToDictionary(field => field.Id, field => field.ImageShape);
        var pictures = payload.Entities.Select(entity => (entity.Id, Name: Entry(entity), entity.FieldImages))
            .Concat((payload.ProjectEntities ?? []).Select(entry => (entry.Id, Name: $"the project entry {Quote(entry.Name)}", entry.FieldImages)))
            .SelectMany(owner => (owner.FieldImages ?? []).Select(image => (EntityId: owner.Id, owner.Name, Image: image)))
            // A comic page's or panel's picture (#295): keyed by (node, node), its frame free.
            .Concat((payload.ProjectNodes ?? [])
                .Where(node => node?.Image is not null && node.Image.FieldDefinitionId == node.Id)
                .Select(node => (EntityId: node.Id, Name: $"the {Quote(node.Level)} {Quote(node.Title ?? node.Id.ToString())}", Image: node.Image!)))
            // A story's or project's cover (version 58): keyed by (subject, subject), cut to the subject's frame.
            .Concat((payload.Stories ?? [])
                .Where(story => story?.Cover is not null && story.Cover.FieldDefinitionId == story.Id)
                .Select(story => (EntityId: story.Id, Name: $"the story {Quote(story.Title)}", Image: story.Cover!)))
            .Concat((payload.CreativeProjects ?? [])
                .Where(project => project?.Cover is not null && project.Cover.FieldDefinitionId == project.Id)
                .Select(project => (EntityId: project.Id, Name: $"the project {Quote(project.Name)}", Image: project.Cover!)))
            .ToList();
        var coverFrames = (payload.Stories ?? []).Where(story => story?.Cover is not null).Select(story => (story.Id, Frame: Covers.CoverFrames.Story))
            .Concat((payload.CreativeProjects ?? []).Where(project => project?.Cover is not null).Select(project => (project.Id, Frame: Covers.CoverFrames.Project)))
            .ToDictionary(cover => cover.Id, cover => cover.Frame);
        var results = new Dictionary<(Guid EntityId, Guid FieldId), ValidatedImage>();
        using var gate = new SemaphoreSlim(BackupRestoreLimits.ImageConcurrency);

        await Task.WhenAll(pictures.Select(async picture =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                var image = picture.Image;
                var bytes = await opened.ReadMediaAsync(image.MediaPath, cancellationToken);
                var crop = new ImageCrop(image.Crop.X, image.Crop.Y, image.Crop.Width, image.Crop.Height);
                var frame = coverFrames.TryGetValue(picture.EntityId, out var coverFrame)
                    ? coverFrame
                    : EntityFieldImageEndpoints.FrameFor(shapes.GetValueOrDefault(image.FieldDefinitionId));

                using var stream = new MemoryStream(bytes, writable: false);
                PreparedImage? prepared;
                ImageRejection? rejection;

                try
                {
                    (prepared, rejection) = await ImagePreparation.PrepareAsync(stream, bytes.Length, crop, frame, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    (prepared, rejection) = (null, new ImageRejection(ImagePreparation.FileField, "That image could not be read."));
                }

                lock (results)
                {
                    if (prepared is null)
                    {
                        issues.Add(BackupIssueCodes.InvalidImage, $"A field picture of {picture.Name} could not be used: {rejection!.Message}");
                    }
                    else if (!string.Equals(prepared.ContentType, image.ContentType, StringComparison.Ordinal))
                    {
                        issues.Add(BackupIssueCodes.InvalidImage, $"A field picture of {picture.Name} is not the kind of image the backup says it is.");
                    }
                    else if (bytes.Length != image.ByteSize)
                    {
                        issues.Add(BackupIssueCodes.InvalidImage, $"A field picture of {picture.Name} is not the size the backup says it is.");
                    }
                    else
                    {
                        results[(picture.EntityId, image.FieldDefinitionId)] = new ValidatedImage(
                            picture.EntityId,
                            image.MediaPath,
                            prepared.ContentType,
                            prepared.Extension,
                            prepared.Width,
                            prepared.Height,
                            bytes.Length,
                            prepared.Thumbnail);
                    }
                }
            }
            finally
            {
                gate.Release();
            }
        }));

        return results;
    }

    /// <summary>
    /// Every map's picture (since version 34), decoded in full and fitted into its display copy by the same gate an upload
    /// goes through - so a picture that would fail the restore fails here. Keyed by the map's id in the file.
    /// </summary>
    private static async Task<Dictionary<Guid, ValidatedMapImage>> CheckMapImagesAsync(
        UniverseBackupPayload payload,
        OpenedBackup opened,
        BackupIssueList issues,
        CancellationToken cancellationToken)
    {
        var results = new Dictionary<Guid, ValidatedMapImage>();
        using var gate = new SemaphoreSlim(BackupRestoreLimits.ImageConcurrency);

        await Task.WhenAll((payload.Maps ?? []).Select(async map =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                var bytes = await opened.ReadMediaAsync(map.Image.MediaPath, cancellationToken);
                using var stream = new MemoryStream(bytes, writable: false);
                PreparedFit? prepared;
                ImageRejection? rejection;

                try
                {
                    (prepared, rejection) = await ImagePreparation.FitAsync(stream, bytes.Length, MapLimits.DisplaySide, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    (prepared, rejection) = (null, new ImageRejection(ImagePreparation.FileField, "That image could not be read."));
                }

                var what = $"The picture of the map {Quote(map.Name)}";
                lock (results)
                {
                    if (prepared is null)
                    {
                        issues.Add(BackupIssueCodes.InvalidImage, $"{what} could not be used: {rejection!.Message}");
                    }
                    else if (!string.Equals(prepared.ContentType, map.Image.ContentType, StringComparison.Ordinal))
                    {
                        issues.Add(BackupIssueCodes.InvalidImage, $"{what} is not the kind of image the backup says it is.");
                    }
                    else if (bytes.Length != map.Image.ByteSize)
                    {
                        issues.Add(BackupIssueCodes.InvalidImage, $"{what} is not the size the backup says it is.");
                    }
                    else if (prepared.Width != map.Image.Width || prepared.Height != map.Image.Height)
                    {
                        // The pins' fractions were measured against the size the file states; a picture of another size would
                        // put every pin somewhere else.
                        issues.Add(BackupIssueCodes.InvalidImage, $"{what} is not the size in pixels the backup says it is.");
                    }
                    else
                    {
                        results[map.Id] = new ValidatedMapImage(
                            map.Id,
                            map.Image.MediaPath,
                            prepared.ContentType,
                            prepared.Extension,
                            prepared.Width,
                            prepared.Height,
                            bytes.Length,
                            prepared.Display.Bytes);
                    }
                }
            }
            finally
            {
                gate.Release();
            }
        }));

        return results;
    }
}
