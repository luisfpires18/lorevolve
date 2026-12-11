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

/// <summary>
/// The whole export format, as records. This file *is* the contract: the restore
/// (<c>Features/Restore</c>, ADR 0032) reads these shapes and nothing else, so a change here is a format
/// change and owes a <see cref="UniverseBackup.FormatVersion"/> bump - and the importer must be taught it.
///
/// Since version 3 a backup is an archive rather than one file, and these records describe
/// the <c>backup.json</c> inside it. The media beside it is addressed by
/// <see cref="BackupEntityImage.MediaPath"/>, which is a path within the same archive and
/// never a URL, a bucket or an object key.
///
/// See <c>docs/architecture/decisions/0014-universe-backup-format.md</c> for what is in a
/// backup, what is deliberately left out, and why.
/// </summary>
public sealed partial record UniverseBackup(
    string Format,
    int FormatVersion,
    DateTime GeneratedAt,
    UniverseBackupPayload Payload)
{
    /// <summary>Discriminator, so a reader can refuse a file that is merely JSON.</summary>
    public const string FormatName = "lorevolve.universe.backup";

    /// <summary>The discriminator before the rename to LorEvolve (ADR 0067). Backups taken earlier still import.</summary>
    public const string LegacyFormatName = "lorex.universe.backup";

    public static bool IsKnownFormat(string? format) => format is FormatName or LegacyFormatName;

    public static UniverseBackup Of(UniverseBackupPayload payload, DateTime generatedAt) =>
        new(FormatName, CurrentVersion, generatedAt, payload);
}

/// <summary>
/// Everything authored inside one universe, and nothing else.
///
/// This object is the deterministic half of the file: two exports of unchanged lore
/// serialise it byte for byte. Only the envelope around it carries anything volatile.
///
/// <paramref name="ChronologyEras"/> is the universe's reckoning, earliest era first. Empty means
/// plain signed years; absent - null, in any file before version 4 - means the same thing.
///
/// <paramref name="Stories"/> is every story told in the universe, by title. Empty means none;
/// absent - null, in any file before version 5 - means the same thing.
///
/// <paramref name="Ideas"/> is every idea that belongs to the universe, live ones first (since version 11). Empty means
/// none; absent - null, in any earlier file - means the same thing. Ideas that belong to no universe are never here.
///
/// <paramref name="WorldRules"/> is every world rule of the universe, live ones first (since version 12). Empty means none;
/// absent - null, in any earlier file - means the same thing.
///
/// <paramref name="ValidationTerms"/> is the universe's event kinds and methods, event kinds first, each by name (since version
/// 13). Empty means none; absent - null, in any earlier file - means the same thing.
///
/// <paramref name="ChronologyCalendar"/> is the universe's custom calendar (since version 22), or null for simple dates.
///
/// <paramref name="EntityTypeGroups"/> is the universe's semantic groups by name (since version 23). Empty means none;
/// absent - null, in any earlier file - means the same thing.
///
/// <paramref name="IdeaBoards"/> is every idea board that belongs to the universe, live ones first (since version 36).
///
/// <paramref name="LoreSystems"/> and <paramref name="SystemRules"/> are the universe's World Logic (since version
/// 44, ADR 0072): its Systems by name, and its rule definitions by title, with each one's saved states. A rule
/// definition is carried whether or not a System references it, because it is a definition in its own right. Empty
/// means none; absent means the same thing.
///
/// <paramref name="DismissedFindings"/> is every World Logic finding the author dismissed (since version 46). Empty
/// means none; absent means the same thing.
///
/// <paramref name="DismissedMachineFindings"/> is every machine finding the author dismissed (since version 59). Empty
/// means none; absent means the same thing.
///
/// <paramref name="CreativeProjects"/> is every project of the universe (since version 39). A universe owns its
/// projects and deletes them with it (#171), so a backup that left them out would lose them, and the project-scoped
/// entry types that name them could not come back in their own scope.
/// Empty means none; absent means the same thing. Boards that belong to no universe are never here.
/// </summary>
public sealed record UniverseBackupPayload(
    BackupUniverse Universe,
    IReadOnlyList<BackupChronologyEra>? ChronologyEras,
    IReadOnlyList<BackupEntityType> EntityTypes,
    IReadOnlyList<BackupTag> Tags,
    IReadOnlyList<BackupEntity> Entities,
    IReadOnlyList<BackupRelationshipType> RelationshipTypes,
    IReadOnlyList<BackupRelationship> Relationships,
    IReadOnlyList<BackupTimelineEntry> TimelineEntries,
    IReadOnlyList<BackupStory>? Stories,
    IReadOnlyList<BackupDismissedConflict> DismissedConflicts,
    IReadOnlyList<BackupIdea>? Ideas,
    IReadOnlyList<BackupWorldRule>? WorldRules,
    IReadOnlyList<BackupValidationTerm>? ValidationTerms = null,
    BackupChronologyCalendar? ChronologyCalendar = null,
    IReadOnlyList<BackupEntityTypeGroup>? EntityTypeGroups = null,
    IReadOnlyList<BackupKnowledgeRecord>? KnowledgeRecords = null,
    IReadOnlyList<BackupMap>? Maps = null,
    IReadOnlyList<BackupIdeaBoard>? IdeaBoards = null,
    IReadOnlyList<BackupCreativeProject>? CreativeProjects = null,
    IReadOnlyList<BackupProjectEntity>? ProjectEntities = null,
    IReadOnlyList<BackupProjectSeason>? ProjectSeasons = null,
    IReadOnlyList<BackupLoreSystem>? LoreSystems = null,
    IReadOnlyList<BackupSystemRule>? SystemRules = null,
    IReadOnlyList<BackupDismissedFinding>? DismissedFindings = null,
    IReadOnlyList<BackupTypeTemplate>? TypeTemplates = null,
    IReadOnlyList<BackupProjectNode>? ProjectNodes = null,
    IReadOnlyList<BackupCinemaSaga>? CinemaSagas = null,
    IReadOnlyList<BackupComicCollection>? ComicCollections = null,
    IReadOnlyList<BackupDismissedMachineFinding>? DismissedMachineFindings = null,
    IReadOnlyList<BackupProjectLevel>? ProjectLevels = null,
    IReadOnlyList<BackupStoryLevel>? StoryLevels = null,
    IReadOnlyList<BackupStoryNode>? StoryNodes = null,
    IReadOnlyList<BackupEntityTypeTombstone>? EntityTypeTombstones = null);

/// <summary>
/// One Comic Story Arc, Event or Volume of this universe (since version 53, #296; volumes since 55, #297). It lists the nodes it references by this
/// file's node ids, in reading order: references only, so the nodes themselves travel as project nodes.
/// </summary>
public sealed record BackupComicCollection(
    Guid Id,
    string Kind,
    string Name,
    string? Summary,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<Guid> NodeIds,
    Guid? ProjectId = null);

/// <summary>
/// One Cinema saga of this universe with its phases in order (since version 52, #289). A phase lists the projects it
/// holds by this file's project ids, in release order: membership only, so the projects themselves travel as projects.
/// </summary>
public sealed record BackupCinemaSaga(
    Guid Id,
    string Name,
    string? Summary,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<BackupCinemaPhase> Phases);

public sealed record BackupCinemaPhase(
    Guid Id,
    string Name,
    string? Summary,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<Guid> ProjectIds);

/// <summary>
/// One idea board that belongs to this universe (since version 36, ADR 0066): a canvas of possibilities, never lore. Its
/// cards are in draw order and keep their ids, which are unique only within the board; a restore gives the board a new id.
/// </summary>
public sealed record BackupIdeaBoard(
    Guid Id,
    string Title,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? DeletedAt,
    IReadOnlyList<BackupIdeaBoardCard> Cards,
    IReadOnlyList<BackupIdeaBoardConnection> Connections);

/// <summary>
/// One card: a note's <paramref name="Text"/>, an entry of this file by <paramref name="EntityId"/>, or an idea by
/// <paramref name="IdeaId"/>. An idea this file does not hold - the account's unassigned idea, or one since moved to another
/// universe - also carries its <paramref name="OutsideIdeaTitle"/>: a restore links the card back when the restoring account
/// still has that idea, and otherwise keeps the title as a note rather than losing the card.
/// </summary>
public sealed record BackupIdeaBoardCard(
    Guid Id,
    IdeaBoardCardKind Kind,
    double X,
    double Y,
    double Width,
    double Height,
    string? Text,
    Guid? IdeaId,
    Guid? EntityId,
    string? OutsideIdeaTitle);

/// <summary>A line between two cards of the same board, by their ids.</summary>
public sealed record BackupIdeaBoardConnection(Guid Id, Guid FromCardId, Guid ToCardId, string? Label);

/// <summary>
/// One map of the universe (since version 34, ADR 0060): its details, its picture and its pins in title order. Ids are
/// preserved because pins name their map and the entry they stand for, and a restore gives each a new one.
/// </summary>
public sealed record BackupMap(
    Guid Id,
    string Name,
    string? Description,
    BackupMapImage Image,
    IReadOnlyList<BackupMapPin> Pins,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    BackupMapCalibration? Calibration = null);

/// <summary>
/// A map's scale (since version 35): two points as fractions of the picture the map carries here, the fictional distance
/// between them and the unit's name as the creator wrote it. A restore writes it against the restored picture; the picture
/// is the same bytes at the same size, so the points still mean what they meant.
/// </summary>
public sealed record BackupMapCalibration(double X1, double Y1, double X2, double Y2, double Distance, string Unit, DateTime UpdatedAt);

/// <summary>
/// A map's picture, as <see cref="BackupEntityImage"/> describes an entry's: the original's identity and facts and where
/// it sits in the archive. The fitted display copy is derived and is not carried; an importer fits it again. No object key,
/// no URL. <paramref name="Width"/> and <paramref name="Height"/> are the picture as displayed - what every pin's fractions
/// are measured against.
/// </summary>
public sealed record BackupMapImage(
    Guid AssetId,
    string? FileName,
    string ContentType,
    int Width,
    int Height,
    long ByteSize,
    string MediaPath);

/// <summary>
/// One pin: its title and note as written, its position as fractions of the displayed picture, the entry of this file it
/// stands for or null, and whether its position was placed or confirmed on the picture the map carries here. A pin that was
/// still waiting for review stays so after a restore.
/// </summary>
public sealed record BackupMapPin(
    Guid Id,
    string Title,
    string? Note,
    double X,
    double Y,
    Guid? EntityId,
    bool PlacedOnCurrentImage,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>
/// One knowledge record (since version 33, ADR 0057): the knower and, optionally, the subject by entry id, the statement
/// exactly as written, and either the scene it is learnt in (by id) or <paramref name="KnownFromStart"/>. Listed by knower
/// name, then creation, then id, so two exports of an unchanged world agree.
/// </summary>
public sealed record BackupKnowledgeRecord(
    Guid Id,
    Guid KnowerEntityId,
    Guid? SubjectEntityId,
    string Statement,
    Guid? SceneId,
    bool KnownFromStart,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>
/// The universe itself. <c>OwnerId</c> is deliberately absent: it names an Identity row that
/// means nothing outside the installation that issued it, and a backup that carried it would
/// be a backup of an account rather than of a world.
///
/// Since version 15, its public details: <paramref name="PublicSummary"/>, <paramref name="Category"/> and
/// <paramref name="Genres"/> (by name, in their fixed order), and <paramref name="Artwork"/>. Visibility, the
/// public address and the publication date are never here, and neither is the author's public name, which is
/// the account's - see <see cref="UniverseBackup.CurrentVersion"/>. Since version 17, its attribution:
/// <paramref name="OriginalCreator"/> and <paramref name="OriginalWork"/> (ADR 0039).
/// </summary>
public sealed record BackupUniverse(
    Guid Id,
    string Name,
    string? Description,
    string? AccentColor,
    bool IsArchived,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    string? PublicSummary = null,
    UniverseCategory? Category = null,
    IReadOnlyList<UniverseGenres>? Genres = null,
    BackupUniverseArtwork? Artwork = null,
    string? OriginalCreator = null,
    string? OriginalWork = null);

/// <summary>
/// The universe's artwork, as <see cref="BackupEntityImage"/> describes an entry's picture: the original's
/// identity and shape and where it sits in this archive (<see cref="BackupArchive.ArtworkPathFor"/>), and the
/// 16:10 frame its card was cut with. The card itself is derived and is not carried; an importer cuts it again
/// from the original and this frame. No object key, no URL.
/// </summary>
public sealed record BackupUniverseArtwork(
    Guid AssetId,
    string? FileName,
    string ContentType,
    int Width,
    int Height,
    long ByteSize,
    string MediaPath,
    BackupImageCrop Crop);

/// <summary>
/// One era of the universe's reckoning. The id is preserved because timeline entries and years on
/// entries reference it; <paramref name="SortOrder"/> and <paramref name="Direction"/> are what
/// place every year counted in it, and <paramref name="Abbreviation"/> and
/// <paramref name="LabelPosition"/> are how it is written. Nothing derived from them - a formatted
/// date, a sort key - is carried.
/// </summary>
public sealed record BackupChronologyEra(
    Guid Id,
    string Name,
    string? Abbreviation,
    int SortOrder,
    ChronologyEraDirection Direction,
    ChronologyLabelPosition LabelPosition);

/// <summary>

/// <summary>
/// One creative project of the universe (since version 39): what the author is making, with its kind and stage.
///
/// Its <c>Id</c> is this file's, like every other id here, and the entry types that belong to it name it by that id.
/// Nothing of the account is carried: a restore makes the project the restoring account's, as it does the universe.
/// </summary>
public sealed record BackupCreativeProject(
    Guid Id,
    string Name,
    ProjectKind Kind,
    ProjectLifecycle Lifecycle,
    string? Subtype,
    string Summary,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    string? Format = null,
    int? SortOrder = null,
    BackupFieldImage? Cover = null);

/// <summary>One section of a type's fields (since version 31): its id, which its fields name, its name, place and fold.</summary>
public sealed record BackupFieldSection(Guid Id, string Name, int DisplayOrder, bool StartsCollapsed);

/// <summary>
/// One custom field, with its declared meaning. <c>Semantic</c> is authored (ADR 0011) and
/// nothing infers it from a name, so losing it would silently disarm the chronology rules.
/// <paramref name="TargetEntityTypeId"/> (version 20) is the type of this file a link field is limited to, or null for any.
/// <paramref name="TargetGroupId"/> (version 23) is the group of this file it is limited to instead, or null.
/// <paramref name="ArchivedAt"/> (version 25) is when the field was archived, or null for an active field.
/// <paramref name="SectionId"/> (version 31) is the section of its own type it is shown in, or null.
/// <paramref name="ImageShape"/> (version 48) is an image field's crop shape, or null on any other kind.
/// </summary>
public sealed record BackupFieldDefinition(
    Guid Id,
    string Name,
    EntityFieldKind Kind,
    EntityFieldSemantic? Semantic,
    bool IsRequired,
    int DisplayOrder,
    string? DefaultValue,
    IReadOnlyList<BackupFieldOption> Options,
    Guid? TargetEntityTypeId = null,
    Guid? TargetGroupId = null,
    DateTime? ArchivedAt = null,
    Guid? SectionId = null,
    FieldImageShape? ImageShape = null);

/// <summary>
/// A semantic group (since version 23): its id, which fields and memberships name, its name, and the types of this file in
/// it, sorted by id. Membership is the author's statement and is carried as it is, never derived again from names.
/// <paramref name="FamilyTreeEnabled"/> (since version 24) is whether the author enabled it for the Family Tree; false in an
/// older file, whatever it carries.
/// </summary>
public sealed record BackupEntityTypeGroup(
    Guid Id,
    string Name,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<Guid> TypeIds,
    bool FamilyTreeEnabled = false);

public sealed record BackupFieldOption(Guid Id, string Value, int DisplayOrder);

/// <summary>
/// A tag by name. The stored <c>Slug</c> is not carried: it is
/// <c>Name.ToLowerInvariant()</c> at the one place a tag is ever created, so it is a
/// derived index column rather than something an author wrote.
/// </summary>
public sealed record BackupTag(Guid Id, string Name);

/// <summary>
/// One entry, with its history alongside it so a version never travels apart from the entry
/// it is a version of.
///
/// <paramref name="Content"/> is the article as it stands: the Tiptap document exactly as stored - the same string, not a
/// re-serialised object graph - so it round-trips byte for byte. Null for an entry with no article, and for one whose
/// article was written and then cleared. <paramref name="ArticleUpdatedAt"/> is when the article was last saved, null if
/// it never was, which is what tells those two apart (since version 9).
///
/// <paramref name="ArticleRevisions"/> is every saved version of the article, oldest first; the newest is
/// <paramref name="Content"/>. Each is the whole document, or <c>""</c> for a save that cleared it. Its ids are preserved,
/// and a version's <c>restoredFromRevisionId</c> names another version of the same entry's article (since version 9).
///
/// The importer (ADR 0032) restores the article to the entry it belongs to, in the universe being restored and owned by the
/// importing account - nothing about ownership is in the file. It validates each document as a save does, re-creates the
/// versions with their numbers under new ids, writes no entry revision for any of it, and reindexes search. It never applies a
/// <see cref="BackupRevision.Content"/> to the article.
///
/// <paramref name="DeletedAt"/> is when the entry was moved to the Trash, or null while it is
/// live. Trashed entries are carried in full, with their values, aliases, tags and history:
/// they are authored lore the owner has not thrown away irrecoverably, and a backup that
/// silently omitted them would turn a recoverable mistake into a permanent one. It is why this
/// format is at version 2 - see <see cref="UniverseBackup.CurrentVersion"/> and ADR 0014.
/// </summary>
public sealed record BackupEntity(
    Guid Id,
    Guid EntityTypeId,
    string Name,
    string? Summary,
    string? Content,
    DateTime? ArticleUpdatedAt,
    CanonStatus CanonStatus,
    bool IsArchived,
    DateTime? DeletedAt,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<Guid> TagIds,
    IReadOnlyList<BackupFieldValue> FieldValues,
    BackupEntityImage? Image,
    IReadOnlyList<BackupRevision> Revisions,
    IReadOnlyList<BackupArticleRevision>? ArticleRevisions,
    BackupProgression? Progression = null,
    BackupPrivateNote? PrivateNote = null,
    IReadOnlyList<BackupFieldImage>? FieldImages = null,
    IReadOnlyList<BackupFieldAudio>? FieldAudios = null);

/// <summary>
/// The MP3 an entry holds in one audio field (since version 65): its facts and where it sits in the archive. Stored again
/// byte for byte on restore.
/// </summary>
public sealed record BackupFieldAudio(
    Guid FieldDefinitionId,
    string? FileName,
    long ByteSize,
    string MediaPath);

/// <summary>
/// The picture an entry holds in one image field (since version 48, Issue #238), as <see cref="BackupEntityImage"/> describes
/// an entry's own: the original's facts, where it sits in the archive, and the frame the author chose. The crop itself is
/// derived and cut again on restore.
/// </summary>
public sealed record BackupFieldImage(
    Guid FieldDefinitionId,
    string? FileName,
    string ContentType,
    int Width,
    int Height,
    long ByteSize,
    string MediaPath,
    BackupImageCrop Crop);

/// <summary>
/// The owner's private note on an entry (since version 32, ADR 0056): the text exactly as saved - <c>""</c> for a note that
/// was emptied - and when. No history and no author: the owner's alone, and the restore makes it version 1 again.
/// </summary>
public sealed record BackupPrivateNote(string Content, DateTime UpdatedAt);

/// <summary>
/// One saved version of an entry's article (since version 9). <paramref name="Content"/> is the whole document exactly as
/// saved, or <c>""</c> for a save that cleared the article. <paramref name="Kind"/> is <c>Created</c> for the first version,
/// <c>Edited</c> for a save and <c>Restored</c> for a version put back, which names it in
/// <paramref name="RestoredFromRevisionId"/>.
/// </summary>
public sealed record BackupArticleRevision(
    Guid Id,
    int Number,
    EntityRevisionKind Kind,
    Guid? RestoredFromRevisionId,
    DateTime CreatedAt,
    string Content);

/// <summary>
/// An entry's progression (since version 27): its eras in the author's order, and every saved version of it, oldest first.
/// Null for an entry that never had one. Ids are preserved, because relationships and an older version name an era by id.
/// </summary>
public sealed record BackupProgression(
    DateTime UpdatedAt,
    IReadOnlyList<BackupEntityEra> Eras,
    IReadOnlyList<BackupProgressionRevision> Revisions,
    IReadOnlyList<BackupForm>? Forms = null,
    IReadOnlyList<BackupAbility>? Abilities = null,
    IReadOnlyList<BackupAppearance>? Appearances = null);

/// <summary>
/// One appearance of one entry (since version 30): <paramref name="SortOrder"/> its place; the eras and forms of this entry and
/// the scenes of this file it belongs to, sorted; its pictures in gallery order, each original in the archive.
/// </summary>
public sealed record BackupAppearance(
    Guid Id,
    string Label,
    string? Notes,
    int SortOrder,
    IReadOnlyList<Guid> EraIds,
    IReadOnlyList<Guid> FormIds,
    IReadOnlyList<Guid> SceneIds,
    IReadOnlyList<BackupAppearanceImage> Images);

/// <summary>
/// One picture of an appearance, as <see cref="BackupEntityImage"/> describes an entry's own: the original's facts and where it
/// sits in the archive. No framing - a gallery thumbnail is always the centred square, cut again on restore.
/// </summary>
public sealed record BackupAppearanceImage(
    Guid Id,
    string? FileName,
    string ContentType,
    int Width,
    int Height,
    long ByteSize,
    string MediaPath);

/// <summary>
/// One form of one entry (since version 29): <paramref name="SortOrder"/> its place; the first unlock, each part optional - an
/// era of this entry, a scene, a timeline moment of this file; the eras it is available in and the scenes it is used in, sorted.
/// </summary>
public sealed record BackupForm(
    Guid Id,
    string Name,
    string? Description,
    int SortOrder,
    Guid? UnlockEraId,
    Guid? UnlockSceneId,
    Guid? UnlockMomentId,
    IReadOnlyList<Guid> EraIds,
    IReadOnlyList<Guid> SceneIds);

/// <summary>One ability of one entry (since version 29): what a form carries, and the forms of this entry it belongs to.</summary>
public sealed record BackupAbility(
    Guid Id,
    string Name,
    string? Description,
    int SortOrder,
    Guid? UnlockEraId,
    Guid? UnlockSceneId,
    Guid? UnlockMomentId,
    IReadOnlyList<Guid> EraIds,
    IReadOnlyList<Guid> SceneIds,
    IReadOnlyList<Guid> FormIds);

/// <summary>
/// One era of one entry: <paramref name="SortOrder"/> its place, from 0; <paramref name="Start"/> and <paramref name="End"/>
/// its optional bounds, each as precise as written; <paramref name="StoryIds"/> and <paramref name="SceneIds"/> stories and
/// scenes of this file, sorted; <paramref name="FieldValues"/> what it overrides, archived fields' included.
/// </summary>
public sealed record BackupEntityEra(
    Guid Id,
    string Name,
    string? Description,
    int SortOrder,
    BackupChronologyValue? Start,
    BackupChronologyValue? End,
    IReadOnlyList<Guid> StoryIds,
    IReadOnlyList<Guid> SceneIds,
    IReadOnlyList<BackupEraFieldValue> FieldValues);

/// <summary>One override row, in <see cref="BackupFieldValue"/>'s members, or <paramref name="IsCleared"/> with none set.</summary>
public sealed record BackupEraFieldValue(
    Guid FieldDefinitionId,
    bool IsCleared,
    string? TextValue,
    double? NumberValue,
    Guid? EraId,
    bool? BooleanValue,
    DateTime? DateValue,
    Guid? OptionId,
    Guid? ReferencedEntityId);

/// <summary>One saved version of a progression: the whole of it as that save stored it, ids as they were then.</summary>
public sealed record BackupProgressionRevision(
    Guid Id,
    int Number,
    EntityRevisionKind Kind,
    Guid? RestoredFromRevisionId,
    DateTime CreatedAt,
    ProgressionSnapshot Snapshot);

/// <summary>
/// The entry's primary image, as a reader of the archive needs to see it.
///
/// <paramref name="MediaPath"/> is the whole point: a path inside this same archive, holding
/// the original bytes exactly as the author uploaded them. A backup that only named an object
/// in a bucket would stop being a backup the moment the bucket did, so the picture travels with
/// the lore or the export fails.
///
/// <b>No object key, no bucket, no endpoint, no URL.</b> Those are how this installation happens
/// to store the file today; none of them is the picture's identity, and none of them means
/// anything to a reader on another machine. <paramref name="AssetId"/> is carried because it is
/// the identity the entry itself uses, so a future importer can recognise the same image across
/// two backups of the same world.
///
/// The thumbnail's bytes are deliberately absent. It is derived - the square in
/// <paramref name="Crop"/>, cut from the original and scaled to a fixed size in a fixed format -
/// so an importer regenerates it rather than carrying a second copy of every picture that would
/// have to be trusted to match. What is carried is the one part that is not derivable: which
/// square the author chose. See ADR 0019.
///
/// <paramref name="Width"/> and <paramref name="Height"/> are the picture as displayed, the frame
/// <paramref name="Crop"/>'s fractions are measured against.
///
/// Adding <paramref name="Crop"/> is not a version bump, by the rule on
/// <see cref="UniverseBackup.CurrentVersion"/>: it is nullable, and a reader that ignores it
/// still restores every picture whole - it only loses the framing, and falls back to the centred
/// square every thumbnail had before an author could choose.
///
/// For a short while (2026-09-11) a thumbnail could also fit the whole picture instead of cropping
/// it, and version 3 files written then carry a <c>framing</c> member - <c>"Crop"</c>, or
/// <c>"Fit"</c> with a null crop. That mode was withdrawn and the member is not part of the format:
/// a reader ignores it, so such a file reads exactly like any other version 3 file, and a fitted
/// picture's thumbnail is regenerated as the centred square. Nothing it held is lost: the original
/// is in the archive, and a chosen crop is still in <paramref name="Crop"/>.
/// </summary>
public sealed record BackupEntityImage(
    Guid AssetId,
    string? FileName,
    string ContentType,
    int Width,
    int Height,
    long ByteSize,
    string MediaPath,
    BackupImageCrop? Crop);

/// <summary>
/// The square the entry's thumbnail is cut from, as fractions of the displayed original: X and
/// Width of its width, Y and Height of its height, from the top-left corner.
///
/// To regenerate the thumbnail: orient the original as a browser displays it (EXIF orientation
/// applied for JPEG and PNG, ignored for WebP), round each edge to the nearest pixel, cut that
/// square, and scale it to at most 320 pixels square. Null means the picture predates framing
/// and its thumbnail is the largest centred square.
/// </summary>
public sealed record BackupImageCrop(double X, double Y, double Width, double Height);

/// <summary>
/// One stored value, in the same typed members the live row uses so a null stays a null and
/// never collapses into an empty string or a zero. A multi-select contributes one of these
/// per chosen option, exactly as the table does.
///
/// The value row's own id is absent. It is rewritten every time the entry is saved - which
/// is precisely why ADR 0010 fingerprints the field definition instead - so it identifies
/// nothing worth carrying.
///
/// <paramref name="EraId"/> is the era <paramref name="NumberValue"/> is a year in, or null for
/// a plain number - since version 4.
/// </summary>
/// <summary>
/// One entry of one project (since version 40): a game's map or unit, a film's shot. Carried because #144 lets a
/// project hold entries of its own types, and a universe that owns its projects (#171) is not whole without them.
///
/// <para>Narrower than <see cref="BackupEntity"/> on purpose, and not a variant of it: a project's entry has no Canon
/// status, no article, no aliases, no tags, no picture and no revisions, because each of those says something about the
/// world's record. <paramref name="CanonEntityId"/> is the optional link to the lore entry it stands for, carried as
/// this file's own id like every other reference.</para>
/// </summary>
/// <summary>
/// A season of one project, with its episodes (since version 41, #145). Carried for the same reason the projects and
/// their entries are: a universe owns its projects (#171), so a universe restored without a series' episodes and their
/// scripts is not the universe that was backed up.
/// </summary>
public sealed record BackupProjectSeason(
    Guid Id,
    Guid ProjectId,
    string Name,
    string? Summary,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<BackupProjectEpisode> Episodes);

/// <summary>One episode, with its script exactly as the author saved it, and a comic chapter's pages (version 43).</summary>
public sealed record BackupProjectEpisode(
    Guid Id,
    string Title,
    string? Synopsis,
    string? Script,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<BackupProjectPage>? Pages = null);

/// <summary>
/// One page of a comic's chapter, with its panels (since version 43, #147). Carried for the reason every other project
/// row is: a universe owns its projects, so a universe restored without a comic's pages is not the one backed up.
/// </summary>
public sealed record BackupProjectPage(
    Guid Id,
    string? Name,
    string? Notes,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<BackupProjectPanel> Panels);

/// <summary>
/// One panel: what it shows, what is said in it, and the lore entry it names, carried as this file's own id like every
/// other reference.
/// </summary>
public sealed record BackupProjectPanel(
    Guid Id,
    string? Description,
    string? Dialogue,
    Guid? CanonEntityId,
    int SortOrder,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>A universe's reusable type template (since version 50, #281), with its fields in order.</summary>
public sealed record BackupTypeTemplate(
    Guid Id,
    string Name,
    string? Description,
    string? Icon,
    string? AccentColor,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<BackupTypeTemplateField> Fields);

public sealed record BackupTypeTemplateField(
    Guid Id,
    string Name,
    EntityFieldKind Kind,
    bool IsRequired,
    int DisplayOrder,
    FieldImageShape? ImageShape,
    IReadOnlyList<BackupTypeTemplateFieldOption> Options);

public sealed record BackupTypeTemplateFieldOption(Guid Id, string Value, int DisplayOrder);

public sealed record BackupProjectEntity(
    Guid Id,
    Guid ProjectId,
    Guid EntityTypeId,
    string Name,
    string? Summary,
    Guid? CanonEntityId,
    DateTime? DeletedAt,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<BackupFieldValue> FieldValues,
    /// <summary>
    /// The entry's saved versions (since version 42, #146). The lore's own <see cref="BackupRevision"/> shape, because
    /// a project entry's history is captured by the same code; carried because history that vanishes on a restore is
    /// worse than no history at all.
    /// </summary>
    IReadOnlyList<BackupRevision>? Revisions = null,
    /// <summary>The entry's pictures in its image fields (since version 48, Issue #238), as <see cref="BackupEntity.FieldImages"/>.</summary>
    IReadOnlyList<BackupFieldImage>? FieldImages = null,
    /// <summary>The entry's profile picture (since version 56, Issue #286), as <see cref="BackupEntity.Image"/>.</summary>
    BackupEntityImage? Image = null,
    /// <summary>The entry's tracks in its audio fields (since version 65), as <see cref="BackupEntity.FieldAudios"/>.</summary>
    IReadOnlyList<BackupFieldAudio>? FieldAudios = null);

public sealed record BackupFieldValue(
    Guid FieldDefinitionId,
    string? TextValue,
    double? NumberValue,
    Guid? EraId,
    bool? BooleanValue,
    DateTime? DateValue,
    Guid? OptionId,
    Guid? ReferencedEntityId);

/// <summary>
/// One version of one entry, as ADR 0013 recorded it: a full snapshot, carrying both the raw
/// id of everything it references and the text that reference displayed at the time.
///
/// <paramref name="Content"/> is the article as it read then, for a version recorded before articles kept their own
/// history, and null for every version recorded since - which holds no copy of the article and says nothing about it.
/// A reader keeps it as history and never applies it to the article (version 9, ADR 0028).
/// </summary>
public sealed record BackupRevision(
    Guid Id,
    int Number,
    EntityRevisionKind Kind,
    EntityRevisionChange Changes,
    Guid? RestoredFromRevisionId,
    DateTime CreatedAt,
    Guid EntityTypeId,
    string EntityTypeName,
    string Name,
    string? Summary,
    string? Content,
    CanonStatus CanonStatus,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Tags,
    IReadOnlyList<BackupRevisionFieldValue> FieldValues);

/// <summary>
/// One value of one version. <paramref name="EraLabel"/> is what was written beside the year at
/// the time, kept with <paramref name="EraId"/> the way every other reference in a version keeps
/// its display text.
/// </summary>
public sealed record BackupRevisionFieldValue(
    Guid FieldDefinitionId,
    string FieldName,
    EntityFieldKind Kind,
    int DisplayOrder,
    string? TextValue,
    double? NumberValue,
    Guid? EraId,
    string? EraLabel,
    bool? BooleanValue,
    DateTime? DateValue,
    Guid? OptionId,
    string? OptionValue,
    Guid? ReferencedEntityId,
    string? ReferencedEntityName);

/// <summary>
/// One relationship type, with the Canon constraints its author configured (ADR 0023).
///
/// <paramref name="AgeOrder"/>, <paramref name="MinAgeDifferenceYears"/> and
/// <paramref name="MaxAgeDifferenceYears"/> were added within version 4, not as a bump, by the rule on
/// <see cref="UniverseBackup.CurrentVersion"/>. They are rules checked against the lore, not lore: a
/// reader that ignores them loses the checks and misreads no year, link or entry. A type is written
/// with <c>None</c> and two nulls when it has no constraint, and a file written before they existed -
/// where all three are absent - means exactly that.
///
/// <paramref name="FamilySemantic"/> was added in version 14, as a bump (see <see cref="UniverseBackup.CurrentVersion"/>). Written by
/// name, <c>None</c> for a kind with no family meaning; absent, in any earlier file, it means <c>None</c>. <c>NonStructuralFamily</c>
/// exists from version 18.
/// </summary>
public sealed record BackupRelationshipType(
    Guid Id,
    string Name,
    string? InverseName,
    bool IsSymmetric,
    string? Description,
    int DisplayOrder,
    RelationshipAgeOrder AgeOrder,
    int? MinAgeDifferenceYears,
    int? MaxAgeDifferenceYears,
    RelationshipFamilySemantic FamilySemantic,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>
/// One link, stored once and read from either end (ADR 0008). <paramref name="DeletedAt"/> is when it went to the Trash, or
/// null while it is live (since version 26). <paramref name="Periods"/> are when it holds (since version 28), in order; empty
/// for a timeless link.
/// </summary>
public sealed record BackupRelationship(
    Guid Id,
    Guid RelationshipTypeId,
    Guid SourceEntityId,
    Guid TargetEntityId,
    CanonStatus CanonStatus,
    DateTime? StartDate,
    DateTime? EndDate,
    string? Notes,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? DeletedAt = null,
    IReadOnlyList<BackupRelationshipPeriod>? Periods = null);

/// <summary>One period of a link (since version 28): a dated span, or one era of either end by its id in this file. Never both.</summary>
public sealed record BackupRelationshipPeriod(
    Guid? EntityEraId,
    BackupChronologyValue? Start,
    BackupChronologyValue? End);

/// <summary>
/// One moment. The date components stay integers with their eras beside them, so a year survives
/// as the number the author typed (ADR 0009) and is never coerced into a Gregorian date.
///
/// <paramref name="StartEraId"/> and <paramref name="EndEraId"/> name the era each year is counted
/// in, on a universe with eras (version 4). Null means a plain signed year, and then
/// <paramref name="EraLabel"/> is the free-text label that reckoning allows.
///
/// <paramref name="Validation"/> is the moment's structured details for world rule checks, or null for a moment with none (since
/// version 13). <paramref name="StoryIds"/> are the stories of this file it is linked to (since version 21), null in an older
/// file. <paramref name="StartMonthId"/> and <paramref name="EndMonthId"/> are months of the file's custom calendar, in place
/// of the numeric months (since version 22). <paramref name="DeletedAt"/> is when the moment went to the Trash, or null while
/// it is live (since version 26).
/// </summary>
public sealed record BackupTimelineEntry(
    Guid Id,
    string Title,
    string? Description,
    CanonStatus CanonStatus,
    TimelineDateKind DateKind,
    int? StartYear,
    int? StartMonth,
    int? StartDay,
    int? EndYear,
    int? EndMonth,
    int? EndDay,
    Guid? StartEraId,
    Guid? EndEraId,
    string? EraLabel,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<Guid> ParticipantEntityIds,
    BackupTimelineValidation? Validation = null,
    IReadOnlyList<Guid>? StoryIds = null,
    Guid? StartMonthId = null,
    Guid? EndMonthId = null,
    DateTime? DeletedAt = null);

/// <summary>
/// A moment's structured details for world rule checks (since version 13): an event kind and a method from this file's
/// <see cref="UniverseBackupPayload.ValidationTerms"/>, and a participant from its entries - each by id, each optional. No name is
/// carried, and nothing here is derived from the moment's title or its linked entries: the participant is its own reference.
/// </summary>
public sealed record BackupTimelineValidation(Guid? EventKindTermId, Guid? MethodTermId, Guid? ParticipantEntityId);

/// <summary>
/// One story, with its chapters and scenes alongside it so neither travels apart from the story it is
/// told in (since version 5). Authored narrative, not lore: nothing in it is a fact about the world.
///
/// <paramref name="Chapters"/> are in story order (since version 6). Empty means a story with no
/// chapters; absent - null, in a version 5 file - means the same thing.
///
/// <paramref name="Scenes"/> is every scene of the story in reading order: Unchaptered first, then chapter
/// by chapter, each in its own narrative order.
///
/// <paramref name="PlotArcs"/> are the story's arcs in order (since version 7; structure since version 37, ADR 0070). Empty
/// means a story with no arcs; absent - null, in any earlier file - means the same thing. A file before version 37 carries
/// plot arcs that are not restored.
///
/// <paramref name="PublicSummary"/> is what its author wrote for readers of the public portal (since version 16); never
/// its publication, address or date.
///
/// <paramref name="SortOrder"/> is the story's place in its universe's list of stories, from 0 (since version 38); null in an
/// earlier file, which restores its stories in title order.
///
/// <paramref name="DeletedAt"/> is when the story was moved to the Trash, or null while it is live (since version 10).
/// A story in the Trash travels whole - it is authored work its owner can still restore - and what it holds is exactly
/// what it held: nothing inside it is marked on its account.
///
/// The importer (ADR 0032) restores every row with its marker, and puts nothing in the Trash into a live order: in each
/// collection below, a row carrying <c>deletedAt</c> is listed after the live ones and its <c>sortOrder</c> is the place
/// it had, which it no longer holds.
/// </summary>
public sealed record BackupStory(
    Guid Id,
    string Title,
    string? Premise,
    StoryStatus Status,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? DeletedAt,
    IReadOnlyList<BackupChapter>? Chapters,
    IReadOnlyList<BackupScene> Scenes,
    IReadOnlyList<BackupPlotArc>? PlotArcs,
    string? PublicSummary = null,
    int? SortOrder = null,
    BackupFieldImage? Cover = null);

/// <summary>
/// One chapter (since version 6): its place in the story, from 0, and the author's title, summary and
/// notes. The number a reader sees - "Chapter 3" - is <paramref name="SortOrder"/> plus one and is not
/// carried; neither is anything the chapter holds, because each scene names its chapter itself.
/// <paramref name="DeletedAt"/> is when it went to the Trash (since version 10); a chapter there holds no scene.
/// <paramref name="PlotArcId"/> is the arc of this same story it is told in, or null for none (since version 37).
/// </summary>
public sealed record BackupChapter(
    Guid Id,
    int SortOrder,
    string Title,
    string? Summary,
    string? Notes,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? DeletedAt,
    Guid? PlotArcId = null);

/// <summary>
/// One scene, carried with its container and its place in it.
///
/// <paramref name="ChapterId"/> is the chapter of this same story the scene is told in, or null for
/// Unchaptered - and null too in a version 5 file, where every scene was. <paramref name="SortOrder"/> is
/// the scene's place inside that container, from 0 (story-wide before version 6, which is the same thing
/// when every scene is Unchaptered). The number is carried so the order is explicit rather than implied by
/// position.
///
/// <paramref name="PovEntityId"/> and <paramref name="LinkedEntityIds"/> are references to entries in
/// this same file, never copies of them: no name, type or picture is carried here. <paramref name="LinkedEntityIds"/> is in
/// the order the author picked the lore (since version 38; sorted by id before). An entry in the
/// Trash may be among them, and is in the file too. <paramref name="Chronology"/> is where the scene
/// happens in the world, or null; it has no bearing on the order.
///
/// <paramref name="Manuscript"/> is the scene's prose (since version 8), carried with the scene it belongs to rather than
/// in a file of its own, or null when nothing has been written for it.
///
/// <paramref name="DeletedAt"/> is when the scene was moved to the Trash, or null while it is live (since version 10). A
/// scene in the Trash carries its prose, versions and links like any other, and its <paramref name="SortOrder"/> holds no
/// place in its container.
///
/// <paramref name="Beats"/> are its beats in order (since version 37, ADR 0070); null or empty means none.
/// </summary>
public sealed record BackupScene(
    Guid Id,
    Guid? ChapterId,
    int SortOrder,
    string Title,
    string? Summary,
    string? Notes,
    Guid? PovEntityId,
    BackupChronologyValue? Chronology,
    IReadOnlyList<Guid> LinkedEntityIds,
    BackupSceneManuscript? Manuscript,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? DeletedAt,
    IReadOnlyList<BackupSceneBeat>? Beats = null);

/// <summary>One beat of a scene (since version 37): its place in the scene, from 0, its title and its optional note.</summary>
public sealed record BackupSceneBeat(
    Guid Id,
    int SortOrder,
    string Title,
    string? Note,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>
/// One scene's prose (since version 8), exactly as stored: the text with every line break, blank line and character the
/// author wrote, and when it was last saved. Plain text - never HTML, Markdown or an editor's document - and never read
/// for meaning. A scene saved and then emptied carries an empty <paramref name="Content"/>; a scene never written for
/// carries no manuscript at all, and both read as nothing written.
///
/// <paramref name="Revisions"/> is every saved version of the prose, oldest first, the newest being
/// <paramref name="Content"/> (since version 10). The importer re-creates them with their numbers, under new ids, and never
/// applies one to the prose. A browser's unsaved recovery copy is never in a backup: it was never saved.
/// </summary>
public sealed record BackupSceneManuscript(
    string Content,
    DateTime UpdatedAt,
    IReadOnlyList<BackupManuscriptRevision>? Revisions);

/// <summary>
/// One saved version of a scene's manuscript (since version 10): the whole text exactly as saved, or <c>""</c> for a save
/// that emptied it. <paramref name="Kind"/> is <c>Created</c> for the first version, <c>Edited</c> for a save and
/// <c>Restored</c> for a version put back, which names it in <paramref name="RestoredFromRevisionId"/>.
/// </summary>
public sealed record BackupManuscriptRevision(
    Guid Id,
    int Number,
    SceneManuscriptRevisionKind Kind,
    Guid? RestoredFromRevisionId,
    DateTime CreatedAt,
    string Content);

/// <summary>
/// One arc (since version 7; structure since version 37, ADR 0070): its place in the story, from 0, and the author's title,
/// description and notes. The number a reader sees - "Arc 2" - is <paramref name="SortOrder"/> plus one and is not carried;
/// its chapters name it themselves. <paramref name="DeletedAt"/> is when it went to the Trash (since version 10).
/// </summary>
public sealed record BackupPlotArc(
    Guid Id,
    int SortOrder,
    string Title,
    string? Description,
    string? Notes,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? DeletedAt);

/// <summary>
/// One idea that belongs to this universe (since version 11): a possibility the author kept, never lore. Nothing in it is a
/// fact about the world, and a reader must never turn it into an entry, a relationship, a moment or Canon.
///
/// <paramref name="Body"/> is plain text exactly as stored, <c>""</c> when there is none. <paramref name="DeletedAt"/> is when
/// it was deleted, or null while it is live; a deleted idea travels whole, because it can still be restored.
///
/// <paramref name="References"/> point at content in this same file by kind and id, sorted by kind and then id; no name is
/// carried. The owning account is not in the file: an importer gives the idea to the importing account and associates it
/// with the universe being restored, re-creates each reference whose target is in the file, and never attaches the idea to
/// any other universe. A browser's unsaved recovery copy of an idea is never in a backup: it was never saved.
///
/// <paramref name="ProjectId"/> (since version 47, #197) is the project of this same file the idea is a note for, or null.
/// </summary>
public sealed record BackupIdea(
    Guid Id,
    string Title,
    string Body,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? DeletedAt,
    IReadOnlyList<BackupIdeaReference> References,
    Guid? ProjectId = null);

/// <summary>One reference of an idea: what the target is, stated explicitly, and its id.</summary>
public sealed record BackupIdeaReference(IdeaReferenceKind Kind, Guid Id);

/// <summary>
/// One world rule of this universe (since version 12): an explicit statement, in the author's words, about how the world works.
/// Text and nothing else - no meaning, status, finding or validation result is carried, because none exists: nothing reads a
/// rule's words.
///
/// <paramref name="Description"/> is plain text exactly as stored, <c>""</c> when there is none. <paramref name="DeletedAt"/> is
/// when the rule was moved to the Trash, or null while it is live; a rule in the Trash travels whole, because it can still be
/// restored. The importer (ADR 0032) gives the rule a new id in the universe being restored, keeps its marker and moments, and
/// its search index is derived again from the row.
///
/// <paramref name="Validation"/> is the rule's structured check, or null for a rule that is words only (since version 13). What the
/// check finds is never carried: it is counted again from the restored moments, and a Canon finding it raised is derived again,
/// with its dismissal re-applied like any other.
/// </summary>
public sealed record BackupWorldRule(
    Guid Id,
    string Title,
    string Description,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    DateTime? DeletedAt,
    BackupWorldRuleValidation? Validation = null);

/// <summary>
/// A world rule's structured check (since version 13): the one supported pattern, the event kind and method it limits by id from
/// this file's <see cref="UniverseBackupPayload.ValidationTerms"/>, and the limit.
/// </summary>
public sealed record BackupWorldRuleValidation(
    WorldRuleValidationKind Kind,
    Guid EventKindTermId,
    Guid MethodTermId,
    int MaxOccurrences);

/// <summary>
/// One System of the universe (since version 44, ADR 0072): a named set of rule definitions.
///
/// <paramref name="ProjectId"/> names a project of this file for a project-scoped System, and is null for one that is
/// the whole universe's. <paramref name="RuleIds"/> are the rule definitions it references, in this System's own
/// order; they are ids of this file's <see cref="UniverseBackupPayload.SystemRules"/>, never copies, because two
/// Systems referencing one rule reference one definition. <paramref name="Revisions"/> are its saved states, oldest
/// first, and <paramref name="Version"/> is the one it is at now.
/// </summary>
public sealed record BackupLoreSystem(
    Guid Id,
    WorldLogicScope Scope,
    Guid? ProjectId,
    string Name,
    string Summary,
    int Version,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<Guid> RuleIds,
    IReadOnlyList<BackupWorldLogicRevision> Revisions,

    /// <summary>The System's state machine (since version 57, ADR 0073), or null for a System with none.</summary>
    BackupSystemMachine? Machine = null);

/// <summary>
/// A System's state machine (since version 57, ADR 0073): its binding, its states in order and its transitions in
/// declared order. State and transition ids are the document's own, kept as they are on a restore because they are
/// unique only inside one System; a guard is an id of this file's <see cref="UniverseBackupPayload.SystemRules"/>.
/// </summary>
public sealed record BackupSystemMachine(
    int SchemaVersion,
    string SubjectType,
    string Attribute,
    IReadOnlyList<BackupSystemState> States,
    IReadOnlyList<BackupSystemTransition> Transitions);

/// <summary>One state of a machine, with where the author put it on the canvas.</summary>
public sealed record BackupSystemState(Guid Id, string Name, string Value, bool Initial, double X, double Y);

/// <summary>One transition of a machine. <paramref name="GuardRuleId"/> is a rule definition of this file, or null.</summary>
public sealed record BackupSystemTransition(Guid Id, Guid FromStateId, Guid ToStateId, string? Label, Guid? GuardRuleId);

/// <summary>
/// One reusable rule definition (since version 44, ADR 0072).
///
/// <paramref name="Condition"/> is the condition tree as stored text, byte for byte, with
/// <paramref name="SchemaVersion"/> the version it was written against; both are null for a rule that is words only.
/// The text is carried rather than re-serialised so a restored rule is the rule that was validated, and the ids
/// inside it are translated on restore like every other reference. <paramref name="DependsOn"/> is the declared
/// dependency set, by id in this file.
/// </summary>
public sealed record BackupSystemRule(
    Guid Id,
    WorldLogicScope Scope,
    Guid? ProjectId,
    string Title,
    string Description,
    int? SchemaVersion,
    string? Condition,
    int Version,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    IReadOnlyList<Guid> DependsOn,
    IReadOnlyList<BackupWorldLogicRevision> Revisions,

    /// <summary>
    /// The rule's explicit exceptions as stored text (since version 45), or null for a rule with none. Carried
    /// as text for the reason the condition is: a restored rule is the rule that was validated.
    /// </summary>
    string? Exceptions = null);

/// <summary>
/// One saved state of a System or a rule definition (since version 44). <paramref name="Body"/> is a System's summary
/// or a rule's description, and <paramref name="Condition"/> with <paramref name="SchemaVersion"/> are a rule's
/// condition at that version - both null for a System, whose revisions carry no condition.
/// </summary>
public sealed record BackupWorldLogicRevision(
    int Version,
    string Title,
    string Body,
    int? SchemaVersion,
    string? Condition,
    DateTime SavedAt,

    /// <summary>The exceptions the rule carried at that version (since version 45), or null.</summary>
    string? Exceptions = null);

/// <summary>
/// One event kind or method of the universe (since version 13). The id is preserved because checks and moments name it; the kind
/// is explicit, and the name is what an author reads. Two terms of one kind never share a name, compared case-insensitively.
/// </summary>
public sealed record BackupValidationTerm(
    Guid Id,
    ValidationTermKind Kind,
    string Name,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>
/// A position on the universe's line: the era the year is counted in - null on the plain reckoning -
/// and the numbers. Nothing formatted is carried; the eras in the same file say how to write it. <paramref name="MonthId"/>
/// is a month of the file's custom calendar, in place of <paramref name="Month"/> (since version 22).
/// </summary>
public sealed record BackupChronologyValue(Guid? EraId, int Year, int? Month, int? Day, Guid? MonthId = null);

/// <summary>
/// The one piece of Canon Integrity that is not rebuildable: the author's decision to live
/// with a problem.
///
/// Conflicts themselves are derived findings and the whole table regenerates from the lore
/// by evaluating again (ADR 0010) - so nothing pending or resolved is carried. A dismissal
/// is not derived, and the fingerprint is enough to re-apply it, because it hashes only the
/// rule code and the ids of the records at fault, all of which this backup preserves.
/// </summary>
/// <summary>
/// One World Logic finding the author chose to live with (since version 46, ADR 0072, #153).
///
/// Findings themselves are derived and the whole table regenerates by sweeping the restored lore again, so nothing
/// pending or resolved is carried. A dismissal is not derived, and unlike a Canon dismissal it cannot be carried as
/// a bare fingerprint: the fingerprint is a hash over ids this universe no longer uses, so what the hash was taken
/// over is carried instead and the fingerprint is computed again from the restored ids.
///
/// <paramref name="Evidence"/> is in the evaluator's own order, which is part of the fingerprint.
/// <paramref name="Rationale"/> is the stored trace as text, unlocalised and never shown as prose.
/// </summary>
public sealed record BackupDismissedFinding(
    Guid RuleId,
    Guid? ProjectId,
    WorldLogicFindingOutcome Outcome,
    string? ErrorCode,
    int RuleVersion,
    int SchemaVersion,
    string Rationale,
    IReadOnlyList<BackupFindingEvidence> Evidence,
    DateTime DetectedAt,
    DateTime DismissedAt);

/// <summary>
/// One id a dismissed finding's outcome depended on (since version 46): the fact source, the id as the evaluator
/// reported it, and the part it played. An id that is one of this file's rows is translated on restore; anything
/// else is carried through as it was.
/// </summary>
public sealed record BackupFindingEvidence(string Source, string Id, string Role);

/// <summary>
/// One machine finding the author chose to live with (since version 59, #360, ADR 0073). Carried as
/// <see cref="BackupDismissedFinding"/> is, for the same reason: what its fingerprint was taken over, so the restore
/// takes it again from the restored ids. <paramref name="StateId"/> keeps its id, as a machine's states do;
/// <paramref name="SystemId"/> and <paramref name="SubjectId"/> are translated. <paramref name="SystemVersion"/> is
/// the System's version when it was found.
/// </summary>
public sealed record BackupDismissedMachineFinding(
    Guid SystemId,
    Guid? ProjectId,
    MachineCheck Check,
    Guid? StateId,
    Guid SubjectId,
    string? Value,
    WorldLogicFindingOutcome Outcome,
    string? ErrorCode,
    int SystemVersion,
    int SchemaVersion,
    string Rationale,
    IReadOnlyList<BackupFindingEvidence> Evidence,
    DateTime DetectedAt,
    DateTime DismissedAt);

public sealed record BackupDismissedConflict(
    string RuleCode,
    CanonConflictSeverity Severity,
    string Fingerprint,
    DateTime DismissedAt);
