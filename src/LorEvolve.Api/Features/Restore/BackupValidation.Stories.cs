using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Media;
using LorEvolve.Api.Features.Publishing;
using LorEvolve.Api.Features.Stories;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The story part of a backup's content checks: stories, scenes, beats and manuscripts.</summary>
internal static partial class BackupValidation
{
    private sealed partial class ContentChecks
    {
        private void RegisterStories(IReadOnlyList<BackupStory> stories)
        {
            foreach (var story in stories)
            {
                if (story is null)
                {
                    Missing("a story");
                    continue;
                }

                Register(story.Id, $"The story {Quote(story.Title)}");
                _stories.Add(story.Id);

                foreach (var scene in story.Scenes ?? [])
                {
                    if (scene is not null)
                    {
                        Register(scene.Id, $"The scene {Quote(scene.Title)}");
                        _sceneStory[scene.Id] = story.Id;

                        foreach (var revision in scene.Manuscript?.Revisions ?? [])
                        {
                            if (revision is not null)
                            {
                                Register(revision.Id, $"A saved version of the manuscript of the scene {Quote(scene.Title)}");
                            }
                        }
                    }
                }

                foreach (var arc in story.PlotArcs ?? [])
                {
                    if (arc is not null)
                    {
                        Register(arc.Id, $"The arc {Quote(arc.Title)}");
                        _arcs.Add(arc.Id);
                    }
                }
            }
        }

        /// <summary>A story's or project's cover (version 58): its id is its subject's, and it is checked as any stored picture.</summary>
        private void CheckCover(BackupFieldImage? cover, Guid subjectId, Func<Guid, string, string> pathFor, ImageFrame frame, string what)
        {
            if (cover is null)
            {
                return;
            }

            if (cover.FieldDefinitionId != subjectId)
            {
                Add(BackupIssueCodes.InvalidValue, $"{what} holds a cover that names something else.");
                return;
            }

            CheckStoredPicture(cover, pathFor(subjectId, cover.ContentType), frame, what);
        }

        private void CheckStory(BackupStory story)
        {
            var what = $"The story {Quote(story.Title)}";
            CheckCover(story.Cover, story.Id, BackupArchive.StoryCoverMediaPathFor, Covers.CoverFrames.Story, what);
            Text(story.Title, StoryLimits.TitleMaxLength, $"{what}'s title", required: true);
            Text(story.Premise, StoryLimits.PremiseMaxLength, $"{what}'s premise");
            Text(story.PublicSummary, PublicationLimits.SummaryMaxLength, $"{what}'s public summary");
            Defined(story.Status, $"{what}'s status");

            var chapters = new HashSet<Guid>();
            var chapterPlaces = new HashSet<int>();

            // A chapter is told in an arc of its own story, never another's (ADR 0070).
            var storyArcs = (story.PlotArcs ?? []).OfType<BackupPlotArc>().Select(arc => arc.Id).ToHashSet();

            foreach (var chapter in Required(story.Chapters, $"{what}'s chapters", since: 6))
            {
                if (chapter is null)
                {
                    Missing($"a chapter of {what.ToLowerInvariant()}");
                    continue;
                }

                var chapterWhat = $"The chapter {Quote(chapter.Title)}";
                Register(chapter.Id, chapterWhat);
                chapters.Add(chapter.Id);
                Text(chapter.Title, StoryLimits.TitleMaxLength, $"{chapterWhat}'s title", required: true);
                Text(chapter.Summary, StoryLimits.ChapterSummaryMaxLength, $"{chapterWhat}'s summary");
                Text(chapter.Notes, StoryLimits.ChapterNotesMaxLength, $"{chapterWhat}'s notes");

                if (chapter.DeletedAt is null && !chapterPlaces.Add(chapter.SortOrder))
                {
                    Add(BackupIssueCodes.InvalidOrder, $"Two chapters of {Quote(story.Title)} claim the same place.");
                }

                if (chapter.PlotArcId is { } arcId)
                {
                    Reference(storyArcs.Contains(arcId), $"{chapterWhat} is in an arc its story does not hold.");
                }
            }

            var scenePlaces = new HashSet<(Guid?, int)>();

            foreach (var scene in Required(story.Scenes, $"{what}'s scenes"))
            {
                if (scene is null)
                {
                    Missing($"a scene of {what.ToLowerInvariant()}");
                    continue;
                }

                var sceneWhat = $"The scene {Quote(scene.Title)}";
                Text(scene.Title, StoryLimits.TitleMaxLength, $"{sceneWhat}'s title", required: true);
                Text(scene.Summary, StoryLimits.SceneSummaryMaxLength, $"{sceneWhat}'s summary");
                Text(scene.Notes, StoryLimits.SceneNotesMaxLength, $"{sceneWhat}'s notes");

                if (scene.ChapterId is { } chapterId)
                {
                    Reference(chapters.Contains(chapterId), $"{sceneWhat} is in a chapter its story does not hold.");
                }

                if (scene.DeletedAt is null && !scenePlaces.Add((scene.ChapterId, scene.SortOrder)))
                {
                    Add(BackupIssueCodes.InvalidOrder, $"Two scenes of {Quote(story.Title)} claim the same place.");
                }

                if (scene.PovEntityId is { } pov)
                {
                    Reference(_entities.ContainsKey(pov), $"{sceneWhat} is told from the point of view of an entry the backup does not hold.");
                }

                if (scene.Chronology is { } chronology)
                {
                    Point(chronology.EraId, chronology.Year, chronology.Month, chronology.MonthId, chronology.Day, $"{sceneWhat}'s date");
                }

                var linked = new HashSet<Guid>();
                foreach (var entityId in Required(scene.LinkedEntityIds, $"{sceneWhat}'s lore"))
                {
                    Reference(_entities.ContainsKey(entityId), $"{sceneWhat} links an entry the backup does not hold.");

                    if (!linked.Add(entityId))
                    {
                        Add(BackupIssueCodes.Duplicate, $"{sceneWhat} links the same entry twice.");
                    }
                }

                if (scene.Manuscript is { } manuscript)
                {
                    CheckManuscript(manuscript, sceneWhat);
                }

                CheckBeats(scene.Beats ?? [], sceneWhat);
            }

            var arcPlaces = new HashSet<int>();

            foreach (var arc in Required(story.PlotArcs, $"{what}'s arcs", since: 7))
            {
                if (arc is null)
                {
                    Missing($"an arc of {what.ToLowerInvariant()}");
                    continue;
                }

                var arcWhat = $"The arc {Quote(arc.Title)}";
                Text(arc.Title, StoryLimits.TitleMaxLength, $"{arcWhat}'s title", required: true);
                Text(arc.Description, StoryLimits.PlotDescriptionMaxLength, $"{arcWhat}'s description");
                Text(arc.Notes, StoryLimits.PlotNotesMaxLength, $"{arcWhat}'s notes");

                if (arc.DeletedAt is null && !arcPlaces.Add(arc.SortOrder))
                {
                    Add(BackupIssueCodes.InvalidOrder, $"Two arcs of {Quote(story.Title)} claim the same place.");
                }
            }
        }

        /// <summary>A scene's beats (ADR 0070): each registered, titled, within its bounds, and in a place of its own.</summary>
        private void CheckBeats(IReadOnlyList<BackupSceneBeat> beats, string sceneWhat)
        {
            if (beats.Count > StoryLimits.MaxBeatsPerScene)
            {
                Add(BackupIssueCodes.InvalidValue, $"{sceneWhat} has more than {StoryLimits.MaxBeatsPerScene} beats.");
            }

            var places = new HashSet<int>();
            foreach (var beat in beats)
            {
                if (beat is null)
                {
                    Missing($"a beat of {sceneWhat.ToLowerInvariant()}");
                    continue;
                }

                var beatWhat = $"The beat {Quote(beat.Title)}";
                Register(beat.Id, beatWhat);
                Text(beat.Title, StoryLimits.TitleMaxLength, $"{beatWhat}'s title", required: true);
                Text(beat.Note, StoryLimits.BeatNoteMaxLength, $"{beatWhat}'s note");

                if (!places.Add(beat.SortOrder))
                {
                    Add(BackupIssueCodes.InvalidOrder, $"Two beats of {sceneWhat.ToLowerInvariant()} claim the same place.");
                }
            }
        }

        private void CheckManuscript(BackupSceneManuscript manuscript, string sceneWhat)
        {
            if (manuscript.Content is null)
            {
                Missing($"the text of the manuscript of {sceneWhat.ToLowerInvariant()}");
            }
            else
            {
                Text(manuscript.Content, StoryLimits.ManuscriptMaxLength, $"The manuscript of {sceneWhat.ToLowerInvariant()}");
            }

            var numbers = new HashSet<int>();

            foreach (var revision in Required(manuscript.Revisions, $"the saved versions of the manuscript of {sceneWhat.ToLowerInvariant()}", since: 10))
            {
                if (revision is null)
                {
                    Missing($"a saved version of the manuscript of {sceneWhat.ToLowerInvariant()}");
                    continue;
                }

                var revisionWhat = $"Version {revision.Number} of the manuscript of {sceneWhat.ToLowerInvariant()}";

                if (!numbers.Add(revision.Number))
                {
                    Add(BackupIssueCodes.Duplicate, $"The manuscript of {sceneWhat.ToLowerInvariant()} has two saved versions numbered {revision.Number}.");
                }

                Defined(revision.Kind, $"{revisionWhat}'s kind");

                if (revision.Content is null)
                {
                    Missing($"the text of {revisionWhat.ToLowerInvariant()}");
                }
                else
                {
                    Text(revision.Content, StoryLimits.ManuscriptMaxLength, revisionWhat);
                }
            }
        }

        // ---------- Ideas ----------
    }
}
