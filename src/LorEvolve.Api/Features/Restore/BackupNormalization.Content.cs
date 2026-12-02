using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Stories;

namespace LorEvolve.Api.Features.Restore;

/// <summary>Per-entry and per-story normalization of an older file into the current shape.</summary>
internal static partial class BackupNormalization
{
    private static BackupEntity NormalizeEntity(BackupEntity entity, int version)
    {
        if (version >= 9)
        {
            return entity with { ArticleRevisions = entity.ArticleRevisions ?? [] };
        }

        // Before version 9 the article lived on the entry. A blank one was never an article: the migration moved only
        // text that was not blank, and made what it moved version 1 of the article's own history, dated as the entry was.
        if (string.IsNullOrWhiteSpace(entity.Content))
        {
            return entity with { Content = null, ArticleUpdatedAt = null, ArticleRevisions = [] };
        }

        return entity with
        {
            ArticleUpdatedAt = entity.UpdatedAt,
            ArticleRevisions =
            [
                new BackupArticleRevision(Guid.NewGuid(), 1, EntityRevisionKind.Created, null, entity.UpdatedAt, entity.Content),
            ],
        };
    }

    private static BackupStory NormalizeStory(BackupStory story, int version)
    {
        var chapters = Renumber(
            story.Chapters ?? [],
            chapter => chapter.DeletedAt is null,
            chapter => chapter.SortOrder,
            (chapter, order) => chapter with { SortOrder = order });

        // Scene order is per container: each chapter, and Unchaptered, numbers its live scenes on its own.
        var scenes = story.Scenes
            .Select(scene => version >= 10 || scene.Manuscript is null
                ? scene
                : scene with
                {
                    Manuscript = scene.Manuscript with
                    {
                        Revisions =
                        [
                            new BackupManuscriptRevision(
                                Guid.NewGuid(),
                                1,
                                SceneManuscriptRevisionKind.Created,
                                null,
                                scene.Manuscript.UpdatedAt,
                                scene.Manuscript.Content),
                        ],
                    },
                })
            .ToList();

        foreach (var container in scenes.Where(scene => scene.DeletedAt is null).Select(scene => scene.ChapterId).Distinct().ToList())
        {
            scenes = [.. Renumber(
                scenes,
                scene => scene.DeletedAt is null && scene.ChapterId == container,
                scene => scene.SortOrder,
                (scene, order) => scene with { SortOrder = order })];
        }

        // A scene's beats are numbered inside the scene, in the order their numbers put them.
        scenes = [.. scenes.Select(scene => scene with
        {
            Beats = Renumber(scene.Beats ?? [], _ => true, beat => beat.SortOrder, (beat, order) => beat with { SortOrder = order }),
        })];

        var arcs = Renumber(
            story.PlotArcs ?? [],
            arc => arc.DeletedAt is null,
            arc => arc.SortOrder,
            (arc, order) => arc with { SortOrder = order });

        return story with
        {
            Chapters = chapters,
            Scenes = scenes,
            PlotArcs = arcs,
        };
    }
}
