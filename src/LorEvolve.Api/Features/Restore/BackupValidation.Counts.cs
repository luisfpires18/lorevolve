using LorEvolve.Api.Features.Export;

namespace LorEvolve.Api.Features.Restore;

/// <summary>How many rows a restore of a file would write.</summary>
internal static partial class BackupValidation
{
    /// <summary>
    /// How many rows a restore of this file would write, for the limit above. Internal so a test can hold it to
    /// counting a project's rows, which it did not until #146.
    /// </summary>
    internal static int CountRecords(UniverseBackupPayload payload)
    {
        long count = 1 + payload.ChronologyEras!.Count + (payload.ChronologyCalendar is { } calendar ? 1 + calendar.Months.Count : 0) + payload.Tags.Count + payload.RelationshipTypes.Count
            + payload.DismissedConflicts.Count + (payload.KnowledgeRecords?.Count ?? 0)
            + (payload.Maps ?? []).Sum(map => map is null ? 0L : 1L + (map.Pins?.Count ?? 0))
            + (payload.IdeaBoards ?? []).Sum(board => board is null ? 0L : 1L + (board.Cards?.Count ?? 0) + (board.Connections?.Count ?? 0));

        foreach (var type in payload.EntityTypes)
        {
            count += 1 + (type.FieldSections?.Count ?? 0) + type.Fields.Count + type.Fields.Sum(field => (long)field.Options.Count);
        }

        foreach (var entity in payload.Entities)
        {
            count += 2 + entity.Aliases.Count + entity.TagIds.Count + entity.FieldValues.Count + (entity.Image is null ? 0 : 1)
                + entity.ArticleRevisions!.Count + (entity.FieldImages?.Count ?? 0) + (entity.FieldAudios?.Count ?? 0);

            if (entity.Progression is { } progression)
            {
                count += (progression.Appearances ?? []).Sum(appearance => appearance is null ? 0L
                    : 1L + (appearance.EraIds?.Count ?? 0) + (appearance.FormIds?.Count ?? 0) + (appearance.SceneIds?.Count ?? 0) + (appearance.Images?.Count ?? 0));
                count += (progression.Forms ?? []).Sum(form => form is null ? 0L : 1L + (form.EraIds?.Count ?? 0) + (form.SceneIds?.Count ?? 0))
                    + (progression.Abilities ?? []).Sum(ability => ability is null ? 0L
                        : 1L + (ability.EraIds?.Count ?? 0) + (ability.SceneIds?.Count ?? 0) + (ability.FormIds?.Count ?? 0));
                count += 1 + (progression.Revisions?.Count ?? 0)
                    + (progression.Eras ?? []).Sum(era => era is null ? 0L
                        : 1L + (era.StoryIds?.Count ?? 0) + (era.SceneIds?.Count ?? 0) + (era.FieldValues?.Count ?? 0));
            }

            foreach (var revision in entity.Revisions)
            {
                count += 1 + revision.Aliases.Count + revision.Tags.Count + revision.FieldValues.Count;
            }
        }

        count += payload.Relationships.Sum(relationship => 1L + (relationship?.Periods?.Count ?? 0));
        count += payload.TimelineEntries.Sum(entry => 1L + entry.ParticipantEntityIds.Count + (entry.StoryIds?.Count ?? 0));

        foreach (var story in payload.Stories!)
        {
            count += 1 + story.Chapters!.Count;
            count += story.Scenes.Sum(scene => 1L + scene.LinkedEntityIds.Count
                + (scene.Manuscript is null ? 0 : 1 + scene.Manuscript.Revisions!.Count));
            count += story.PlotArcs!.Count + story.Scenes.Sum(scene => (long)(scene.Beats?.Count ?? 0));
        }

        // A project's own rows, which were counted as nothing until now: the projects (version 39), their entries with
        // every field value and saved version under them (40 and 42), and their seasons with their episodes (41). The
        // limit exists so a crafted archive cannot ask the restore to write an unbounded number of rows, and rows it
        // does not count are rows it does not bound. Found by the third review round of #146.
        count += payload.CreativeProjects?.Count ?? 0;

        foreach (var entry in payload.ProjectEntities ?? [])
        {
            if (entry is null)
            {
                continue;
            }

            count += 1 + (entry.FieldValues?.Count ?? 0) + (entry.FieldImages?.Count ?? 0) + (entry.FieldAudios?.Count ?? 0) + (entry.Image is null ? 0 : 1);

            foreach (var revision in entry.Revisions ?? [])
            {
                if (revision is not null)
                {
                    count += 1 + revision.Aliases.Count + revision.Tags.Count + revision.FieldValues.Count;
                }
            }
        }

        foreach (var season in payload.ProjectSeasons ?? [])
        {
            if (season is null)
            {
                continue;
            }

            count += 1;

            foreach (var episode in season.Episodes ?? [])
            {
                if (episode is null)
                {
                    continue;
                }

                // The episode, its pages and their panels (version 43, #147): rows the restore writes are rows the
                // limit has to bound, which is what the third review round of #146 established.
                count += 1 + (episode.Pages?.Count ?? 0)
                    + (episode.Pages ?? []).Sum(page => page is null ? 0L : (long)(page.Panels?.Count ?? 0));
            }
        }

        count += payload.Ideas!.Sum(idea => 1L + idea.References.Count);
        count += payload.WorldRules!.Sum(rule => rule.Validation is null ? 1L : 2L);
        count += payload.ValidationTerms!.Count;
        count += payload.TimelineEntries.Count(entry => entry.Validation is not null);

        // World Logic (version 44): a System, its revisions and its links; a rule definition, its revisions and its
        // declared dependencies. Every one of them is a row the restore writes, so the limit has to bound it.
        count += (payload.LoreSystems ?? []).Sum(system => system is null
            ? 0L
            : 1L + system.RuleIds.Count + system.Revisions.Count
                // Its machine (version 57): the machine row, its states and its transitions.
                + (system.Machine is null
                    ? 0L
                    : 1L + (system.Machine.States?.Count ?? 0) + (system.Machine.Transitions?.Count ?? 0)));
        count += (payload.SystemRules ?? []).Sum(rule => rule is null
            ? 0L
            : 1L + rule.DependsOn.Count + rule.Revisions.Count);

        // World Logic dismissals (version 46): the finding, its evidence and the one history entry the restore
        // writes to say the dismissal was re-applied.
        count += (payload.DismissedFindings ?? []).Sum(finding => finding is null
            ? 0L
            : 2L + finding.Evidence.Count);

        // Machine dismissals (version 59): the same, plus the machine link.
        count += (payload.DismissedMachineFindings ?? []).Sum(finding => finding is null
            ? 0L
            : 3L + (finding.Evidence?.Count ?? 0));

        // Type templates (version 50): each template, its fields and their choices.
        count += (payload.TypeTemplates ?? []).Sum(template => template is null
            ? 0L
            : 1L + (template.Fields ?? []).Sum(field => field is null ? 0L : 1L + (field.Options?.Count ?? 0)));
        count += (payload.ProjectNodes ?? []).Sum(node => node?.Image is null ? 1L : 2L);
        count += (payload.ProjectLevels ?? []).Count + StoryStructureCount(payload);

        // Covers (version 58): one row each.
        count += (payload.Stories ?? []).Count(story => story?.Cover is not null);
        count += (payload.CreativeProjects ?? []).Count(project => project?.Cover is not null);

        // Cinema sagas (version 52): a saga, its phases and one membership row per project a phase holds.
        count += (payload.CinemaSagas ?? []).Sum(saga => saga is null
            ? 0L
            : 1L + (saga.Phases ?? []).Sum(phase => phase is null ? 0L : 1L + (phase.ProjectIds ?? []).Count));

        // Comic collections (version 53): a collection and one entry row per node it references.
        count += (payload.ComicCollections ?? []).Sum(collection => collection is null ? 0L : 1L + (collection.NodeIds ?? []).Count);

        return (int)Math.Min(count, int.MaxValue);
    }
}
