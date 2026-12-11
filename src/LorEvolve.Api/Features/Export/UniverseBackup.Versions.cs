using LorEvolve.Api.Features.CanonIntegrity;
using LorEvolve.Api.Features.Chronology;
using LorEvolve.Api.Features.Ideas;
using LorEvolve.Api.Features.Lore;
using LorEvolve.Api.Features.Progression;
using LorEvolve.Api.Features.Publishing;
using LorEvolve.Api.Features.Relationships;
using LorEvolve.Api.Features.Restore;
using LorEvolve.Api.Features.RuleValidation;
using LorEvolve.Api.Features.Stories;
using LorEvolve.Api.Features.Timeline;
using LorEvolve.Api.Features.Systems;

using LorEvolve.Api.Features.Projects;


namespace LorEvolve.Api.Features.Export;

// The format's version history, apart from the record shapes in UniverseBackup.cs.
public sealed partial record UniverseBackup
{
    /// <summary>
    /// Bumped whenever the payload's shape or meaning changes in a way a reader must notice.
    /// Adding a nullable member that an older reader can ignore does not count; removing,
    /// renaming or re-meaning one does.
    ///
    /// Versions 2 to 31 are described in UniverseBackup.VersionsEarly.cs.
    ///
    /// 32 - An entry may carry the owner's private note (issue 23, ADR 0056). <see cref="BackupEntity.PrivateNote"/> carries
    /// it - the text exactly as written and when it was last saved - or null for an entry with none. Not ignorable: it is
    /// authored text a version 31 reader would restore silently gone. Only the owner exports, and a restore makes the
    /// restoring account the owner, so the note's one reader is unchanged by the trip. A file at version 31 or earlier
    /// restores every entry without a note, even when it carries the member.
    ///
    /// 33 - Knowledge records (issue 15, ADR 0057). <see cref="UniverseBackupPayload.KnowledgeRecords"/> carries every
    /// record of the universe: who knows, what, about whom, since which scene or from the start, by id. Not ignorable: a
    /// version 32 reader would restore a world with every continuity note silently gone. A file at version 32 or earlier has
    /// none, and restores with none, even when it carries the member.
    ///
    /// 34 - A universe may hold maps (issue #52, ADR 0060). <see cref="UniverseBackupPayload.Maps"/> carries every map by
    /// name - its details, its picture's facts and where the original sits in the archive
    /// (<c>media/maps/{mapId}/original.{ext}</c>), and every pin: title, note, position as fractions of the displayed picture,
    /// the entry it stands for by id, and whether it was placed on the picture the map shows. Not ignorable: the pins and the
    /// map's own words are authored, and a version 33 reader would restore a world with every map silently gone. The fitted
    /// display picture is derived and is not carried. A file at version 33 or earlier has none, and restores with none, even
    /// when it carries the member.
    ///
    /// 35 - A map may carry its creator's scale (issue #53, ADR 0061). <see cref="BackupMap.Calibration"/> carries the two points
    /// as fractions, the distance between them and the unit's name exactly as written, or null. Not ignorable: the numbers and the
    /// unit are the creator's, and a version 34 reader would restore every map unable to measure. A file at version 34 or earlier
    /// restores every map without a scale, even when it carries the member.
    ///
    /// 36 - An account may keep idea boards, and a board may belong to a universe (ADR 0066).
    /// <see cref="UniverseBackupPayload.IdeaBoards"/> carries every board that belongs to this universe - title, deleted
    /// marker, its cards in draw order and the lines between them. An idea card names an idea in this file, or one that is not
    /// (an unassigned idea, which no universe backup holds) together with that idea's title, so a restore that cannot link it
    /// keeps the words as a note. Not ignorable: notes and lines are authored, and a version 35 reader would restore the
    /// universe with every board about it silently gone. A file at version 35 or earlier has none, even when it carries the
    /// member. Boards that belong to no universe are never here.
    ///
    /// 37 - Arcs are story structure (ADR 0070): <see cref="BackupChapter.PlotArcId"/> names the arc a chapter is told in,
    /// and <see cref="BackupScene.Beats"/> carries a scene's beats in order. Plot beats are retired: <see cref="BackupPlotArc"/>
    /// carries no beats, and an idea names no beat. Not ignorable: a version 36 reader would restore every chapter out of its
    /// arc and every scene without its beats. A file at version 36 or earlier restores with no arc and no beat at all - its
    /// plot arcs and beats, and an idea's references to them, are left out, as the owner chose when plot was retired.
    ///
    /// 38 - The author's orders: <see cref="BackupStory.SortOrder"/> is a story's place in its universe's list, and
    /// <see cref="BackupScene.LinkedEntityIds"/> is in the order the author picked the lore, no longer sorted by id. Not
    /// ignorable: a version 37 reader would list stories by title and a scene's lore by name. A file at version 37 or earlier
    /// restores its stories in title order and each scene's lore by the entry's name, as it read then.
    ///
    /// 44 - World Logic (ADR 0072). <see cref="UniverseBackupPayload.LoreSystems"/> carries every System of the universe -
    /// its scope, the project it belongs to by id, its words, its saved states and the rule definitions it references in
    /// its own order - and <see cref="UniverseBackupPayload.SystemRules"/> every rule definition: its words, its condition
    /// tree exactly as stored with the schema version it was written against, its declared dependencies and its saved
    /// states. Every id inside a condition goes through the restore's map like any other reference, so a restored rule
    /// names the restored universe's rows; an id the file does not hold is left as it was, and evaluation reports it.
    /// Not ignorable: a System and its conditions are authored, and a version 43 reader would restore a world with its
    /// whole logic silently gone. A file at version 43 or earlier has neither, and restores with neither, even when it
    /// carries the member. World rules (ADR 0033) are unchanged and still carried as they were.
    ///
    /// 45 - A rule definition may carry explicit exceptions (ADR 0072, section 5.1).
    /// <see cref="BackupSystemRule.Exceptions"/> and <see cref="BackupWorldLogicRevision.Exceptions"/> carry them as
    /// stored text, byte for byte, with the ids inside them translated on restore like a condition's. Not
    /// ignorable: an exception is the author's own statement that a violation is allowed, and a version 44 reader
    /// would restore the rule without it and report a violation the author had excused. A file at version 44 or
    /// earlier has none, and every restored rule has none.
    ///
    /// 46 - A universe carries the World Logic findings its author chose to live with (#153, ADR 0072).
    /// <see cref="UniverseBackupPayload.DismissedFindings"/> holds one record per dismissed finding: the rule and
    /// the scope it was found in, the outcome, the error code, the versions it was produced at, the trace and the
    /// evidence ids the outcome depended on, with those ids translated on restore like a condition's. Nothing
    /// pending or resolved is carried, because a finding is derived and the next sweep produces it again - exactly
    /// as <see cref="UniverseBackupPayload.DismissedConflicts"/> carries only a Canon dismissal. Not ignorable: a
    /// dismissal is the author's own decision that a finding needs no action, and a version 45 reader would restore
    /// the universe and report it again. A file at version 45 or earlier has none, and restores with none.
    ///
    /// 47 - An idea may be a note for one of the universe's projects (#197). <see cref="BackupIdea.ProjectId"/> names
    /// a project of the same file, translated on restore like every other id. Not ignorable: a version 46 reader would
    /// restore the idea on no project, and the project's Ideas view would come back empty. A file at version 46 or
    /// earlier has none, and every restored idea is on no project.
    ///
    /// 48 - A field may be an image field (Issue #238). <see cref="BackupFieldDefinition.ImageShape"/> carries its crop shape,
    /// and <see cref="BackupEntity.FieldImages"/> and <see cref="BackupProjectEntity.FieldImages"/> each entry's pictures in
    /// those fields, each original in the archive with the crop the author chose. Not ignorable: a version 47 reader would
    /// restore an image field with no shape and its entries with no pictures. A file at version 47 or earlier has none.
    ///
    /// 49 - A project may have a production format (#288). <see cref="BackupCreativeProject.Format"/> carries its identifier.
    /// Not ignorable: a version 48 reader would restore the project with no format. A file at version 48 or earlier has
    /// none, and every restored project has none.
    ///
    /// 50 - A universe keeps reusable type templates (#281). <see cref="UniverseBackupPayload.TypeTemplates"/> holds
    /// each template with its fields and their choices, in order. Nothing refers to a template, so every id is new on
    /// restore. Not ignorable: a version 49 reader would restore the universe without its templates. A file at version
    /// 49 or earlier has none, and restores with none.
    ///
    /// 51 - A project with a rule-backed format holds a structure of nodes (#290): acts, sequences, scenes, beats.
    /// <see cref="UniverseBackupPayload.ProjectNodes"/> carries them flat, each naming its parent. Not ignorable: a
    /// version 50 reader would restore a feature film with no acts or scenes. A file at version 50 or earlier has none.
    ///
    /// 52 - Cinema Sagas and Phases (#289). <see cref="UniverseBackupPayload.CinemaSagas"/> carries each saga with its
    /// phases and the projects each phase holds, in order. Not ignorable: a version 51 reader would restore the universe
    /// with no sagas. A file at version 51 or earlier has none.
    ///
    /// 53 - Comic Story Arcs and Events (#296). <see cref="UniverseBackupPayload.ComicCollections"/> carries each
    /// collection with the nodes it references, in reading order. Not ignorable: a version 52 reader would restore the
    /// universe with no arcs or events. A file at version 52 or earlier has none.
    /// 54 - A comic panel carries its script and a page or panel its artwork (#295). <see cref="BackupProjectNode.Dialogue"/>,
    /// <c>Caption</c>, <c>Sfx</c> and <c>Notes</c> hold the panel's text, and <see cref="BackupProjectNode.Image"/> the picture,
    /// its original in the archive. Not ignorable: a version 53 reader would restore panels without their script or art. A
    /// file at version 53 or earlier has none.
    ///
    /// 55 - Comic Volumes (#297). <see cref="BackupComicCollection.ProjectId"/> names the one Comic project a collection
    /// of kind <c>volume</c> belongs to. Not ignorable: a version 54 reader would drop the project and refuse the volume.
    /// A file at version 54 or earlier has no volume and no collection project.
    ///
    /// 56 - Project entry profile pictures (#286). <see cref="BackupProjectEntity.Image"/> carries a project entry's
    /// picture exactly as <see cref="BackupEntity.Image"/>, its original in the archive. Not ignorable: a version 55
    /// reader would restore the entry without its picture. A file at version 55 or earlier has none.
    ///
    /// 57 - A System's state machine (#357, ADR 0073). <see cref="BackupLoreSystem.Machine"/> carries its binding, states
    /// with their canvas positions and transitions with their guards. Not ignorable: a version 56 reader would restore the
    /// System without its machine. A file at version 56 or earlier has none.
    /// 58 - Story and project covers, and the projects' order. <see cref="BackupStory.Cover"/> and
    /// <see cref="BackupCreativeProject.Cover"/> carry a cover as <see cref="BackupFieldImage"/> (its id the story's or
    /// project's own), its original in the archive; <see cref="BackupCreativeProject.SortOrder"/> is the project's place
    /// among the universe's projects. Not ignorable: a version 57 reader would restore no cover and lose the order. A file
    /// at version 57 or earlier has no cover, and its projects take the order they were listed in then, newest first.
    ///
    /// 59 - A universe carries the machine findings its author chose to live with (#360, ADR 0073).
    /// <see cref="UniverseBackupPayload.DismissedMachineFindings"/> holds one record per dismissed machine finding: the
    /// System, the scope, the check, the state, the subject and the value its fingerprint was taken over, with the
    /// outcome, the versions, the trace and the evidence, ids translated on restore. Not ignorable, for the reason
    /// version 46 is not: a version 58 reader would restore the universe and report each one again. A file at version
    /// 58 or earlier has none, and restores with none.
    ///
    /// 60 - A project carries the structure levels its author saved (#614, ADR 0074).
    /// <see cref="UniverseBackupPayload.ProjectLevels"/> holds one record per saved level, and a node may sit at a level
    /// only those allow. Not ignorable: a version 59 reader would restore nodes its format's defaults refuse. A file at
    /// version 59 or earlier has none, and every project restores with its format's defaults.
    ///
    /// 61 - A Writing story carries its own structure levels and the custom-level nodes under its beats (#616, ADR
    /// 0074). <see cref="UniverseBackupPayload.StoryLevels"/> holds one record per saved story level and
    /// <see cref="UniverseBackupPayload.StoryNodes"/> one per node, each naming its story and beat. Not ignorable: a
    /// version 60 reader would restore the story and drop its nodes. A file at version 60 or earlier has neither, and
    /// every story restores with the Writing defaults.
    ///
    /// 62 - A deleted type that trashed entries still use travels with them (#610): <see cref="UniverseBackupPayload.EntityTypeTombstones"/>
    /// marks it, so it comes back hidden and its entries recoverable. A file at version 61 or earlier has none.
    ///
    /// 63 - Every project structure node carries its own Idea / Draft / Canon status (#598, ADR 0074):
    /// <see cref="BackupProjectNode.CanonStatus"/> and <see cref="BackupStoryNode.CanonStatus"/>. Not ignorable: a
    /// version 62 reader would drop the status. A file at version 62 or earlier restores every node as Draft.
    ///
    /// 64 - A project structure node may name a lore entry of its universe (#665, ADR 0074):
    /// <see cref="BackupProjectNode.CanonEntityId"/>, written only when that entry is in the file. Not ignorable: a
    /// version 63 reader would drop the link. A file at version 63 or earlier restores every node with none.
    ///
    /// 65 - An entry may hold an MP3 in an audio field (<see cref="EntityFieldKind.Audio"/>):
    /// <see cref="BackupEntity.FieldAudios"/> and <see cref="BackupProjectEntity.FieldAudios"/>, each track in the archive at
    /// <see cref="BackupArchive.FieldAudioMediaPathFor"/>. Not ignorable: a version 64 reader would drop the tracks and know no
    /// Audio kind. A file at version 64 or earlier has none.
    /// </summary>
    public const int CurrentVersion = 65;
}
