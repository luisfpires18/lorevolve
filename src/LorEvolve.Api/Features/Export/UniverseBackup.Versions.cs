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
    /// 2 - Phase 019 added <see cref="BackupEntity.DeletedAt"/>. The member itself is nullable
    /// and ignorable, but it re-means the <c>entities</c> collection: membership no longer
    /// implies the entry is live, and a reader that ignored it would restore an author's Trash
    /// into their world as ordinary lore. That is the "re-meaning" case above, so it is a bump.
    /// A version 1 file still means exactly what it always meant - every entry in it is live.
    ///
    /// 3 - A backup became an archive. The download is a ZIP holding this document as
    /// <c>backup.json</c> plus every entry's original image beside it, and
    /// <see cref="BackupEntity.Image"/> names where each one sits. This is the largest kind of
    /// change the version can carry: a reader that only knows versions 1 and 2 is handed a file
    /// it cannot parse at all, which is exactly what a version number is for.
    ///
    /// 4 - A universe may name its eras (ADR 0022). <see cref="UniverseBackupPayload.ChronologyEras"/>
    /// carries them, and <see cref="BackupTimelineEntry.StartEraId"/>,
    /// <see cref="BackupTimelineEntry.EndEraId"/> and <see cref="BackupFieldValue.EraId"/> say
    /// which era a year is counted in. Each member is nullable, but together they re-mean the year
    /// beside them: a start year of 10 in an era that counts down is ten years before that era
    /// ends, not the signed year 10. A reader that ignored them would put every such year on the
    /// wrong line - the re-meaning case above, so it is a bump. A file at versions 1 to 3 names no
    /// eras, and every year in it is a plain signed year.
    ///
    /// 5 - A universe may hold stories (ADR 0024). <see cref="UniverseBackupPayload.Stories"/> carries
    /// every story with its scenes, their narrative order, point of view, chronology and linked lore.
    /// The member is nullable, but it is not the "ignorable" case above: that case is for members a
    /// reader can skip without losing anything an author wrote, which is why relationship constraints -
    /// rules checked against the lore - were added within version 4. A reader that skipped this one
    /// would restore a world with every story silently missing, turning a complete backup into a lossy
    /// one. So it is a bump: a reader that knows only version 4 is told it is holding something it
    /// cannot carry. A file at versions 1 to 4 holds no stories - <c>stories</c> is absent and reads
    /// as null.
    ///
    /// 6 - A story may group its scenes into chapters (ADR 0025). <see cref="BackupStory.Chapters"/>
    /// carries them, and <see cref="BackupScene.ChapterId"/> says which one each scene is told in - null
    /// for Unchaptered. Both fail the "ignorable" test twice over. A chapter's title, summary and notes
    /// are authored, so a reader that skipped them would lose writing. And the chapter id re-means
    /// <see cref="BackupScene.SortOrder"/>: from this version it is a scene's place inside its chapter or
    /// inside Unchaptered, not in the whole story, so every chapter starts again from 0. A version 5
    /// reader would find several scenes claiming each place and flatten the story into a wrong order.
    /// A file at version 5 has no <c>chapters</c> and no <c>chapterId</c>; both read as null, every
    /// scene is Unchaptered, and its story-wide order is exactly its order there.
    ///
    /// 7 - A story may plan its plot as arcs of beats (ADR 0026). <see cref="BackupStory.PlotArcs"/> carries every
    /// arc in order with its beats in order, each beat naming the scenes it plays out in and the entries it concerns
    /// by id. The member is nullable, but it is not the "ignorable" case either: an arc's and a beat's title,
    /// description and notes are authored, and so is every link, so a version 6 reader would restore each story
    /// with its plot silently gone - the loss version 5 was bumped for. A file at version 6 or earlier has no
    /// <c>plotArcs</c>; it reads as null, which means a story with no plot.
    ///
    /// 8 - A scene may hold manuscript prose (ADR 0027). <see cref="BackupScene.Manuscript"/> carries it - the text exactly
    /// as the author wrote it, and when it was last saved. Nullable, and the least ignorable member yet: it is the writing
    /// itself, so a version 7 reader would restore every scene with its prose silently gone. A file at version 7 or earlier
    /// has no <c>manuscript</c>; it reads as null, which means a scene with nothing written.
    ///
    /// 9 - An entry's article moved into a row of its own with a history of its own (ADR 0028).
    /// <see cref="BackupEntity.Content"/> keeps its meaning - the article as it stands - and gains
    /// <see cref="BackupEntity.ArticleUpdatedAt"/> and <see cref="BackupEntity.ArticleRevisions"/>, every saved version of
    /// the article. It fails the "ignorable" test twice. The versions are authored text a version 8 reader would drop
    /// silently, as it would have dropped an entry's history. And <see cref="BackupRevision.Content"/> is re-meant: in
    /// version 8 a null there said the entry had no article at that version, and restoring the version applied that; from
    /// version 9 an entry revision recorded after the move holds no copy of the article at all, so a version 8 reader
    /// restoring one would wipe an article that exists. A file at version 8 or earlier has neither new member; both read as
    /// null, and each revision's <c>content</c> is the article as it read then.
    ///
    /// 10 - A story's content may sit in the Trash, and a scene's manuscript keeps its saved versions (ADR 0029).
    /// <see cref="BackupStory.DeletedAt"/>, <see cref="BackupChapter.DeletedAt"/>, <see cref="BackupScene.DeletedAt"/>
    /// and <see cref="BackupPlotArc.DeletedAt"/> say what is in it, and
    /// <see cref="BackupSceneManuscript.Revisions"/> carries every saved version of the prose. It fails the "ignorable" test
    /// twice, as versions 2 and 9 did. The markers re-mean <c>stories</c> and every collection inside a story: membership no
    /// longer implies something is live, and the <c>sortOrder</c> of a row in the Trash holds no place - so a version 9 reader
    /// would restore the Trash into the story as ordinary content, with two scenes claiming one place. And the versions are
    /// authored text a version 9 reader would drop silently. A file at version 9 or earlier has none of these members: each
    /// reads as null, everything in it is live, and a manuscript has no versions but its text.
    ///
    /// 11 - An account may keep ideas, and an idea may belong to a universe and reference its content (ADR 0030).
    /// <see cref="UniverseBackupPayload.Ideas"/> carries every idea that belongs to this universe - its title and body, its
    /// deleted marker and its references by kind and id. Nullable, but not ignorable: an idea's text is authored, so a version
    /// 10 reader would parse the file and restore the universe with every idea about it silently gone. An idea that belongs
    /// to no universe is an account's, not a world's, and is in no universe backup. A file at version 10 or earlier has no
    /// <c>ideas</c>; it reads as null, which means none.
    ///
    /// 12 - A universe may state its world rules (ADR 0033). <see cref="UniverseBackupPayload.WorldRules"/> carries every rule -
    /// its title and description exactly as stored, and its Trash marker. Nullable, but not ignorable: a rule's words are
    /// authored, so a version 11 reader would parse the file and restore the universe with every rule silently gone - the loss
    /// versions 5 and 11 were bumped for. A file at version 11 or earlier has no <c>worldRules</c>; it reads as null, which means
    /// none.
    ///
    /// 13 - A world rule may carry one structured check, and a moment structured details for it, both naming the universe's own
    /// event kinds and methods by id (ADR 0034). <see cref="UniverseBackupPayload.ValidationTerms"/> carries that vocabulary,
    /// <see cref="BackupWorldRule.Validation"/> a rule's check and <see cref="BackupTimelineEntry.Validation"/> a moment's details.
    /// Nullable, but not ignorable. A relationship constraint was added within version 4 because a reader that skipped it lost a
    /// check and nothing an author wrote; this is not that case. A term's name is authored, and a moment's details are recorded
    /// facts about the world - what kind of event it was, by what means, and whose - that nothing derives again: a version 12
    /// reader would parse the file and restore the universe with all of them silently gone. A file at version 12 or earlier has
    /// none of these members; each reads as null, which means no terms, no rule checked and no moment described.
    ///
    /// 14 - A relation kind may carry a family meaning (ADR 0035). <see cref="BackupRelationshipType.FamilySemantic"/> says every
    /// link of the kind is a biological or an adoptive parent link, source parent and target child. Not ignorable, and not the
    /// relationship constraint case either: a constraint is a check run against links whose meaning a reader keeps, and this is
    /// that meaning. It is authored, nothing derives it again - and nothing may derive it from the kind's name - so a version 13
    /// reader would restore every link with the family it records silently gone and every family tree in the universe empty. A
    /// file at version 13 or earlier has no <c>familySemantic</c>; it reads as <c>None</c>, whatever a kind is called.
    ///
    /// 15 - A universe may be prepared for the public portal (ADR 0036). <see cref="BackupUniverse.PublicSummary"/>,
    /// <see cref="BackupUniverse.Category"/>, <see cref="BackupUniverse.Genres"/> and <see cref="BackupUniverse.Artwork"/>
    /// carry what its author wrote and chose for it, and the archive gains the artwork's original beside the entries'
    /// pictures. Not ignorable: the summary is authored text and the artwork an authored picture, so a version 14 reader
    /// would lose both silently - and would refuse the archive anyway, over a file it does not know. <b>Whether the universe
    /// is public is deliberately not in the format</b>, and neither is its address or when it was published: publishing is
    /// a decision about one universe in one installation, and a restore makes a new universe that has never been
    /// published. A restored universe is always private. A file at version 14 or earlier has none of these members; each
    /// reads as null, which means none.
    ///
    /// 16 - A story may carry a public summary (Task 011, ADR 0036): <see cref="BackupStory.PublicSummary"/>, what its
    /// author wrote for readers of the portal, separate from its premise. Not ignorable - it is authored text, which a
    /// version 15 reader would lose silently. As in 15, whether the story was published is not in the format, nor its
    /// address or date: every restored story is private. A file at version 15 or earlier has no <c>publicSummary</c> on
    /// a story; it reads as null, and nothing is ever filled from the premise.
    ///
    /// 17 - A universe may say it is based on someone else's work (ADR 0039): <see cref="BackupUniverse.OriginalCreator"/>
    /// and <see cref="BackupUniverse.OriginalWork"/>, the attribution its author wrote. Not ignorable - it is authored text,
    /// and a version 16 reader would restore a fan or reference world as its new owner's own creation, crediting nobody. A
    /// file at version 16 or earlier has neither; each reads as null, an original world. What a story's scenes, manuscripts
    /// and plot arcs were selected for is not in the format either, as for entries and stories: every restored part is
    /// private.
    ///
    /// 18 - A type may be enabled for the Family Tree, and a relation kind may carry a family meaning that is not ancestry
    /// (ADR 0040). <see cref="BackupEntityType.FamilyTreeEligible"/> is the type's authored capability, and
    /// <see cref="BackupRelationshipType.FamilySemantic"/> may now be <c>NonStructuralFamily</c> - "uncle of", "married to".
    /// Not ignorable: a version 17 reader does not know the new meaning and must never read it as a parent link, and the
    /// capability is an authored choice nothing derives again. A file at version 17 or earlier has no
    /// <c>familyTreeEligible</c>; each type reads as eligible only when it is the untouched starter Character, the rule the
    /// migration applied to a live database, and no older file may carry <c>NonStructuralFamily</c> - one that does was not
    /// written by LorEvolve and is refused.
    ///
    /// 19 - A type may sit beneath another type (ADR 0007 amendment, 2026-10-01). <see cref="BackupEntityType.ParentId"/> names
    /// the type of the same file it is nested in, null for a root, and <see cref="BackupEntityType.DisplayOrder"/> is now its
    /// place among its siblings. Types are listed parent before descendants. Not ignorable: the hierarchy is how the author
    /// organised their lore and how Lore is browsed - choosing a type shows its whole branch - so a version 18 reader would
    /// restore every type flat and the organisation would be silently gone. A file at version 18 or earlier has no
    /// <c>parentId</c>; every type reads as a root in its stored order, and nothing is ever inferred from names.
    ///
    /// 20 - A field that links to an entry may be limited to one type (ADR 0007 amendment, 036).
    /// <see cref="BackupFieldDefinition.TargetEntityTypeId"/> names a type of the same file, null for any type, and only a link
    /// field may carry one. Not ignorable: the limit is the author's statement of what the field means, nothing derives it again
    /// - not from the field's name, not from the entries it already links - so a version 19 reader would restore every limited
    /// field open to any type. A file at version 19 or earlier has no <c>targetEntityTypeId</c>; each link field reads as open
    /// to any type, and one that carries it was not written by LorEvolve and is refused.
    ///
    /// 21 - A timeline moment may be linked to the stories it matters to (ADR 0009 amendment, 038).
    /// <see cref="BackupTimelineEntry.StoryIds"/> names stories of the same file, sorted, each once; the restore links the moment
    /// to those stories' new ids. The moment stays one moment however many stories it names. Not ignorable: the links are the
    /// author's statement of which stories a moment belongs to, which nothing derives again - so a version 20 reader would
    /// restore every story's timeline empty of its moments. Scenes and birth and death years on the timeline are not in the
    /// format as timeline items: they are read from the scenes and entries, which already travel. A file at version 20 or
    /// earlier has no <c>storyIds</c>; each moment reads as linked to no story, and one that carries them was not written by
    /// LorEvolve and is refused.
    ///
    /// 22 - A universe may divide its years with a custom calendar (ADR 0022 amendment, 039).
    /// <see cref="UniverseBackupPayload.ChronologyCalendar"/> carries its months in order - id, name, short name, place and
    /// length - and <see cref="BackupTimelineEntry.StartMonthId"/>, <see cref="BackupTimelineEntry.EndMonthId"/> and
    /// <see cref="BackupChronologyValue.MonthId"/> name a month of it in place of a numeric month. The restore gives the
    /// calendar and every month new ids and points each date at its month's new id. Not ignorable: a version 21 reader would
    /// restore every custom date without its month. A file at version 21 or earlier has no calendar and no month ids; every
    /// date restores as the simple date it was, and one that carries them was not written by LorEvolve and is refused.
    ///
    /// 23 - Lore types may belong to semantic groups (ADR 0007 amendment, Issue #36).
    /// <see cref="UniverseBackupPayload.EntityTypeGroups"/> carries each group - id, name and the ids of its member types of
    /// this file - and <see cref="BackupFieldDefinition.TargetGroupId"/> names the group of this file a link field is limited
    /// to. The restore gives every group a new id and points memberships and targets at it. Not ignorable: a version 22 reader
    /// would restore every group-limited field open to any type. A file at version 22 or earlier has no groups and no
    /// <c>targetGroupId</c>; it restores with no groups and nothing is inferred from names. Groups such a file carries are
    /// ignored, and a group target in it was not written by LorEvolve and is refused.
    ///
    /// 24 - A group may be enabled for the Family Tree (ADR 0040 amendment, Issue #37). <see cref="BackupEntityTypeGroup.FamilyTreeEnabled"/>
    /// is the author's choice, carried on the group, so a restore that gives the group a new id keeps it with no reference to
    /// remap. Not ignorable: a version 23 reader would restore every enabled group off, and the tree would quietly stop being
    /// offered for the types it covered. A file at version 23 or earlier reads every group as not enabled, even if it carries a
    /// value: nothing is enabled because of a group's name, and a restored universe offers the tree exactly where its file says.
    ///
    /// 25 - A field may be archived (Issue #39). <see cref="BackupFieldDefinition.ArchivedAt"/> is when its author archived it,
    /// null while it is active. An archived field travels whole - its id, options, meaning, target, required flag and every
    /// value an entry holds for it, in Lore and in the Trash - and restores archived. Not ignorable: a version 24 reader would
    /// restore every archived field active, back in every entry form and, if it was required, refusing every save of an entry
    /// without it. A file at version 24 or earlier has no <c>archivedAt</c>; every field restores active, even if it carries a
    /// value.
    ///
    /// 26 - A relationship and a timeline moment may be in the Trash (ADR 0048, Issue #45).
    /// <see cref="BackupRelationship.DeletedAt"/> and <see cref="BackupTimelineEntry.DeletedAt"/> are when each was moved there,
    /// null while live; each travels whole and restores into the Trash, still restorable. Not ignorable: a version 25 reader
    /// would restore every trashed link and moment live, back in Canon and on the timeline. A file at version 25 or earlier
    /// has no <c>deletedAt</c> on either; every link and moment restores live, even if it carries a value.
    ///
    /// 27 - An entry may have eras (Issue #41). <see cref="BackupEntity.Progression"/> carries them in the author's order - each
    /// era's name, description, dated span on the file's chronology, the stories and scenes of this file it covers, and the
    /// fields it overrides or leaves empty - with every saved version of them. Not ignorable: the eras and their overrides are
    /// authored, so a version 26 reader would restore every entry without them. A file at version 26 or earlier has no
    /// <c>progression</c>; every entry restores with no eras, even if it carries one.
    ///
    /// 28 - A relationship may hold during periods (Issue #18). <see cref="BackupRelationship.Periods"/> carries them in order,
    /// each a dated span on the file's chronology or one era of either end, by the era's id in this file. Not ignorable: a
    /// version 27 reader would restore every link timeless, true at every time its author said it was not. A file at version 27
    /// or earlier has no <c>periods</c>; every link restores timeless, even if it carries some.
    ///
    /// 29 - An entry may have forms and abilities (Issue #42). <see cref="BackupProgression.Forms"/> and
    /// <see cref="BackupProgression.Abilities"/> carry them in the author's order - name, description, the first unlock (an era
    /// of the entry, a scene, a moment of this file), the eras each is available in, the scenes it is used in, and an ability's
    /// forms. Not ignorable: they are authored, so a version 28 reader would restore every entry without them. A file at version
    /// 28 or earlier has neither; every entry restores with no forms or abilities, even if it carries some.
    ///
    /// 30 - An entry may have appearances (Issue #43). <see cref="BackupProgression.Appearances"/> carries them in order - label,
    /// notes, the eras, forms and scenes each belongs to - with each one's pictures in gallery order, every original in the
    /// archive under <c>media/entities/{entryId}/appearances/</c>. Not ignorable: a version 29 reader would restore every entry
    /// without its looks. A file at version 29 or earlier has none; every entry restores with no appearances.
    ///
    /// 31 - A type's fields may be organised into sections (Issue #26). <see cref="BackupEntityType.FieldSections"/> carries a
    /// type's sections in order - name and whether each starts collapsed - and <see cref="BackupFieldDefinition.SectionId"/>
    /// names the section of the same type a field is in, archived fields included. The restore gives every section a new id
    /// and points its fields at it. Not ignorable: a version 30 reader would restore every form flat. A file at version 30 or
    /// earlier has no sections; every field restores ungrouped, even if it names one, and nothing is inferred from names.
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
    /// </summary>
    public const int CurrentVersion = 63;
}
