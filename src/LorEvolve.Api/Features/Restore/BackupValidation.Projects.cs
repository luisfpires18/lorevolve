using LorEvolve.Api.Features.CinemaSagas;
using LorEvolve.Api.Features.ComicCollections;
using LorEvolve.Api.Features.Export;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.ProjectEntities;
using LorEvolve.Api.Features.Projects;

namespace LorEvolve.Api.Features.Restore;

/// <summary>The project part of a backup's content checks: projects, Cinema sagas, Comic collections, seasons and project entries.</summary>
internal static partial class BackupValidation
{
    private sealed partial class ContentChecks
    {
        /// <summary>The universe's projects (version 39), so a project-scoped entry type can name one of them.</summary>
        private void RegisterProjects(IReadOnlyList<BackupCreativeProject> projects)
        {
            foreach (var project in projects)
            {
                if (project is null)
                {
                    Missing("a project");
                    continue;
                }

                var what = $"The project {Quote(project.Name)}";
                Register(project.Id, what);
                _projects.Add(project.Id);
                _projectRules[project.Id] = ProjectLevels.RulesFor(project.Kind, project.Format);

                if (CinemaSagaLimits.Holds(project.Kind))
                {
                    _cinemaProjects.Add(project.Id);
                }

                if (project.Kind == ProjectKind.Comic)
                {
                    _comicProjects.Add(project.Id);
                }

                // Two projects may share a name: nothing stops it on create or rename, and everything names a project by id.
                Text(project.Name, ProjectLimits.NameMaxLength, $"{what}'s name", required: true);

                Text(project.Subtype, ProjectLimits.SubtypeMaxLength, $"{what}'s subtype");
                Text(project.Summary, ProjectLimits.SummaryMaxLength, $"{what}'s summary");

                if (!Enum.IsDefined(project.Kind))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} is of a kind LorEvolve does not have.");
                }

                if (!Enum.IsDefined(project.Lifecycle))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} is at a stage LorEvolve does not have.");
                }
                if (project.Format is { } format && !ProjectFormats.Allows(project.Kind, format))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} has a format that is not one for its kind.");
                }

                CheckCover(project.Cover, project.Id, BackupArchive.ProjectCoverMediaPathFor, Covers.CoverFrames.Project, what);
            }
        }

        private void RegisterCinemaSagas(IReadOnlyList<BackupCinemaSaga> sagas)
        {
            var members = new HashSet<Guid>();

            foreach (var saga in sagas)
            {
                if (saga is null)
                {
                    Missing("a Cinema saga");
                    continue;
                }

                var what = $"The saga {Quote(saga.Name)}";
                Register(saga.Id, what);
                Text(saga.Name, CinemaSagaLimits.NameMaxLength, $"{what}'s name", required: true);
                Text(saga.Summary, CinemaSagaLimits.SummaryMaxLength, $"{what}'s summary");

                foreach (var phase in saga.Phases ?? [])
                {
                    if (phase is null)
                    {
                        Missing($"a phase of {what}");
                        continue;
                    }

                    var which = $"The phase {Quote(phase.Name)} of {Quote(saga.Name)}";
                    Register(phase.Id, which);
                    Text(phase.Name, CinemaSagaLimits.NameMaxLength, $"{which}'s name", required: true);
                    Text(phase.Summary, CinemaSagaLimits.SummaryMaxLength, $"{which}'s summary");

                    foreach (var projectId in phase.ProjectIds ?? [])
                    {
                        if (!_projects.Contains(projectId))
                        {
                            Add(BackupIssueCodes.MissingReference, $"{which} holds a project this file does not hold.");
                        }
                        else if (!_cinemaProjects.Contains(projectId))
                        {
                            Add(BackupIssueCodes.InvalidValue, $"{which} holds a project that is not a film or a series.");
                        }

                        if (!members.Add(projectId))
                        {
                            Add(BackupIssueCodes.Duplicate, $"{which} holds a project that is already in a phase.");
                        }
                    }
                }
            }
        }

        /// <summary>
        /// A project's seasons and their episodes (version 41, #145). Each season belongs to a project this file holds,
        /// and one project's season names are unique among themselves, which is what the database says too.
        /// </summary>
        /// <summary>
        /// A project's structure nodes (version 51, #290): each in a project this file holds, its parent in the same
        /// project, no cycle, and every level where the project format's rules allow it. A project whose format has no
        /// rules holds no nodes.
        /// </summary>
        private void RegisterComicCollections(IReadOnlyList<BackupComicCollection> collections)
        {
            foreach (var collection in collections)
            {
                if (collection is null)
                {
                    Missing("a Comic story arc or event");
                    continue;
                }

                var what = $"The story arc or event {Quote(collection.Name)}";
                Register(collection.Id, what);
                Text(collection.Name, ComicCollectionLimits.NameMaxLength, $"{what}'s name", required: true);
                Text(collection.Summary, ComicCollectionLimits.SummaryMaxLength, $"{what}'s summary");

                if (collection.Kind is null || !ComicCollectionKinds.Levels.ContainsKey(collection.Kind))
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} is neither a story arc, an event nor a volume.");
                    continue;
                }

                // A volume (version 55, #297) belongs to one Comic project of this file; arcs and events to none.
                if (collection.Kind == ComicCollectionKinds.Volume
                    ? collection.ProjectId is not { } volumeProject || !_comicProjects.Contains(volumeProject)
                    : collection.ProjectId is not null)
                {
                    Add(BackupIssueCodes.InvalidValue, $"{what} must belong to one comic of this file only if it is a volume.");
                }

                var held = new HashSet<Guid>();

                foreach (var nodeId in collection.NodeIds ?? [])
                {
                    if (!_nodes.TryGetValue(nodeId, out var node))
                    {
                        Add(BackupIssueCodes.MissingReference, $"{what} references a part this file does not hold.");
                    }
                    else if (!_comicProjects.Contains(node.ProjectId) || !ComicCollectionKinds.Allows(collection.Kind, node.Level))
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{what} references a part that is not an issue or a chapter of a comic.");
                    }
                    else if (collection.ProjectId is { } owner && node.ProjectId != owner)
                    {
                        Add(BackupIssueCodes.InvalidValue, $"{what} references a part of another comic.");
                    }

                    if (!held.Add(nodeId))
                    {
                        Add(BackupIssueCodes.Duplicate, $"{what} references the same part twice.");
                    }
                }
            }
        }

        private void RegisterProjectSeasons(IReadOnlyList<BackupProjectSeason> seasons)
        {
            var namesByProject = new Dictionary<Guid, HashSet<string>>();

            foreach (var season in seasons)
            {
                if (season is null)
                {
                    Missing("a project season");
                    continue;
                }

                var what = $"The season {Quote(season.Name)}";
                Register(season.Id, what);

                if (!_projects.Contains(season.ProjectId))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} belongs to a project this file does not hold.");
                }

                var names = namesByProject.TryGetValue(season.ProjectId, out var held)
                    ? held
                    : namesByProject[season.ProjectId] = new HashSet<string>(StringComparer.Ordinal);

                if (Text(season.Name, SeriesLimits.NameMaxLength, $"{what}'s name", required: true) && !names.Add(season.Name))
                {
                    Add(BackupIssueCodes.Duplicate, $"Two seasons of one project are both called {Quote(season.Name)}.");
                }

                Text(season.Summary, SeriesLimits.SummaryMaxLength, $"{what}'s summary");

                foreach (var episode in season.Episodes ?? [])
                {
                    if (episode is null)
                    {
                        Missing($"an episode of {what}");
                        continue;
                    }

                    var which = $"The episode {Quote(episode.Title)} of {Quote(season.Name)}";
                    Register(episode.Id, which);
                    Text(episode.Title, SeriesLimits.NameMaxLength, $"{which}'s title", required: true);
                    Text(episode.Synopsis, SeriesLimits.SummaryMaxLength, $"{which}'s synopsis");
                    Text(episode.Script, SeriesLimits.ScriptMaxLength, $"{which}'s script");

                    // A comic chapter's pages and panels (version 43, #147).
                    foreach (var page in episode.Pages ?? [])
                    {
                        if (page is null)
                        {
                            Missing($"a page of {which}");
                            continue;
                        }

                        Register(page.Id, $"A page of {which}");
                        Text(page.Name, ComicLimits.NameMaxLength, $"a page's name of {which}");
                        Text(page.Notes, ComicLimits.TextMaxLength, $"a page's notes of {which}");

                        foreach (var panel in page.Panels ?? [])
                        {
                            if (panel is null)
                            {
                                Missing($"a panel of a page of {which}");
                                continue;
                            }

                            Register(panel.Id, $"A panel of a page of {which}");
                            Text(panel.Description, ComicLimits.TextMaxLength, $"a panel's description of {which}");
                            Text(panel.Dialogue, ComicLimits.TextMaxLength, $"a panel's dialogue of {which}");

                            // The link is optional, and a value must name a lore entry this file holds: a panel
                            // pointing at a project's entry would show one project's work inside another's.
                            if (panel.CanonEntityId is { } shown && !_entities.ContainsKey(shown))
                            {
                                Add(
                                    BackupIssueCodes.MissingReference,
                                    $"A panel of {which} shows a lore entry this file does not hold.");
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// A project's entries (version 40, #144): each must belong to a project this file holds and to a type of that
        /// same project, and its optional canon link must point at a lore entry of this file. A project's entry is
        /// checked against its project's schema, never the lore's, which is the file-level half of the isolation the
        /// database enforces (#143).
        /// </summary>
        private void RegisterProjectEntries(IReadOnlyList<BackupProjectEntity> entries)
        {
            foreach (var entry in entries)
            {
                if (entry is null)
                {
                    Missing("a project entry");
                    continue;
                }

                var what = $"The project entry {Quote(entry.Name)}";
                Register(entry.Id, what);

                Text(entry.Name, LoreLimits.NameMaxLength, $"{what}'s name", required: true);
                Text(entry.Summary, LoreLimits.SummaryMaxLength, $"{what}'s summary");

                if (!_projects.Contains(entry.ProjectId))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} belongs to a project this file does not hold.");
                }
                else if (!_types.TryGetValue(entry.EntityTypeId, out var type))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} is of a type this file does not hold.");
                }
                else if (type.ProjectId != entry.ProjectId)
                {
                    Add(
                        BackupIssueCodes.MissingReference,
                        $"{what} is of a type that belongs to another scope, so it would come back in the wrong one.");
                }

                // The link is optional. A value has to name a lore entry of this file: a link to a project's entry
                // would make one project's work stand for another's.
                if (entry.CanonEntityId is { } canonId && !_entities.ContainsKey(canonId))
                {
                    Add(BackupIssueCodes.MissingReference, $"{what} stands for a lore entry this file does not hold.");
                }

                foreach (var value in entry.FieldValues ?? [])
                {
                    if (value is null)
                    {
                        Missing($"a field value of {what}");
                    }
                }

                CheckFieldImages(entry.Id, entry.EntityTypeId, entry.FieldImages, what);
                CheckFieldAudios(entry.Id, entry.EntityTypeId, entry.FieldAudios, what);

                if (entry.Image is { } image)
                {
                    CheckImage(entry.Id, $"the project entry {Quote(entry.Name)}", image, what);
                }

                // The entry's saved versions (version 42, #146). Each id is registered, as a lore entry's versions are,
                // so a reference to one inside the file resolves and a duplicate is caught.
                foreach (var revision in entry.Revisions ?? [])
                {
                    if (revision is null)
                    {
                        Missing($"a saved version of {what}");
                        continue;
                    }

                    Register(revision.Id, $"A saved version of {what}");
                }
            }
        }
    }
}
