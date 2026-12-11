namespace LorEvolve.Api.Tests;

/// <summary>
/// Schema objects that migrations later than the one a migration test rolls back over add, so a rollback past them is
/// expected to take them too. A migration test compares what it read at the latest schema with what is left after rolling
/// back; these are left out of the first list before comparing. Not a test.
/// </summary>
internal static class LaterSchema
{
    /// <summary>Nested types (AddEntityTypeHierarchy, 2026-10-01): an index and three triggers on <c>EntityTypes</c>.</summary>
    private static readonly string[] NestedTypes =
    [
        "IX_EntityTypes_UniverseId_ParentId",
        "EntityTypes_ParentInUniverse_Insert",
        "EntityTypes_ParentInUniverse_Update",
        "EntityTypes_KeepsChildren_Delete",
    ];

    /// <summary>Memberships (AddUniverseMemberships, 2026-10-02, ADR 0041): a table, its key's index and one index.</summary>
    private static readonly string[] Memberships =
    [
        "sqlite_autoindex_UniverseMemberships_1",
        "IX_UniverseMemberships_UserId",

        // Invitations (AddUniverseInvitations, 2026-10-02, ADR 0041 amendment).
        "sqlite_autoindex_UniverseInvitations_1",
        "IX_UniverseInvitations_TargetUserId",
        "IX_UniverseInvitations_UniverseId_NormalizedEmail",
    ];

    /// <summary>A link field's allowed type (AddEntityReferenceTargetType, 2026-10-05, 036): its key's index.</summary>
    private static readonly string[] ReferenceTargets =
    [
        "IX_EntityFieldDefinitions_TargetEntityTypeId",
    ];

    /// <summary>A moment's stories (AddTimelineEntryStories, 2026-10-05, 038): a table, its key's index and one index.</summary>
    private static readonly string[] TimelineStories =
    [
        "sqlite_autoindex_TimelineEntryStories_1",
        "IX_TimelineEntryStories_StoryId",
    ];

    /// <summary>Custom calendars (AddChronologyCalendars, 2026-10-05, 039): two tables, their keys' and other indexes, and the three month references' indexes.</summary>
    private static readonly string[] Calendars =
    [
        "sqlite_autoindex_ChronologyCalendarMonths_1",
        "sqlite_autoindex_ChronologyCalendars_1",
        "IX_ChronologyCalendarMonths_CalendarId_SortOrder",
        "IX_ChronologyCalendars_UniverseId",
        "IX_Scenes_MonthId",
        "IX_TimelineEntries_EndMonthId",
        "IX_TimelineEntries_StartMonthId",
    ];

    /// <summary>Account storage (AddAccountStorageQuota, 2026-10-06, ADR 0042): the reservations table, its key's index and one index.</summary>
    private static readonly string[] Storage =
    [
        "sqlite_autoindex_StorageReservations_1",
        "IX_StorageReservations_UserId_ExpiresAt",
    ];

    /// <summary>Review comments (AddCommentThreads, 2026-10-13, task 043): two tables, their keys' indexes and four indexes.</summary>
    private static readonly string[] Comments =
    [
        "sqlite_autoindex_CommentThreads_1",
        "sqlite_autoindex_Comments_1",
        "IX_CommentThreads_EntityId",
        "IX_CommentThreads_SceneId",
        "IX_CommentThreads_StoryId",
        "IX_Comments_ThreadId",
    ];

    /// <summary>Suggested changes (AddSuggestedChanges, 2026-10-14, task 045): a table, its key's index and four key indexes.</summary>
    private static readonly string[] Suggestions =
    [
        "sqlite_autoindex_SuggestedChanges_1",
        "IX_SuggestedChanges_EntityId",
        "IX_SuggestedChanges_SceneId",
        "IX_SuggestedChanges_StoryId",
    ];

    /// <summary>MCP (AddMcpConnections, 2026-10-19, ADR 0046): five tables, their keys' indexes and nine indexes.</summary>
    private static readonly string[] Mcp =
    [
        "sqlite_autoindex_McpConnections_1",
        "sqlite_autoindex_OpenIddictApplications_1",
        "sqlite_autoindex_OpenIddictAuthorizations_1",
        "sqlite_autoindex_OpenIddictScopes_1",
        "sqlite_autoindex_OpenIddictTokens_1",
        "IX_McpConnections_AuthorizationId",
        "IX_McpConnections_UniverseId",
        "IX_McpConnections_UserId_UniverseId_ClientId",
        "IX_OpenIddictApplications_ClientId",
        "IX_OpenIddictAuthorizations_ApplicationId_Status_Subject_Type",
        "IX_OpenIddictScopes_Name",
        "IX_OpenIddictTokens_ApplicationId_Status_Subject_Type",
        "IX_OpenIddictTokens_AuthorizationId",
        "IX_OpenIddictTokens_ReferenceId",
    ];

    /// <summary>
    /// Indexes a migration later than every rollback target drops, as <c>name on table</c>: the invitation's account binding
    /// (DropInvitationTargetUser, issue #33 H-1). The latest schema no longer has them, but a rollback past the drop
    /// brings them back.
    /// </summary>
    private static readonly string[] Dropped =
    [
        "IX_IdeaPlotBeatReferences_PlotBeatId on IdeaPlotBeatReferences",
        "IX_PlotBeatEntities_EntityId on PlotBeatEntities",
        "IX_PlotBeatScenes_SceneId on PlotBeatScenes",
        "IX_PlotBeats_PlotArcId on PlotBeats",
        "IX_PlotBeats_PlotArcId_SortOrder on PlotBeats",
        "IX_UniverseInvitations_TargetUserId on UniverseInvitations",
        "sqlite_autoindex_IdeaPlotBeatReferences_1 on IdeaPlotBeatReferences",
        "sqlite_autoindex_PlotBeatEntities_1 on PlotBeatEntities",
        "sqlite_autoindex_PlotBeatScenes_1 on PlotBeatScenes",
        "sqlite_autoindex_PlotBeats_1 on PlotBeats",
    ];

    /// <summary>
    /// Triggers a migration later than every rollback target drops: the plot beat search triggers (RestructureStoryArcs,
    /// ADR 0070). A rollback past the drop brings them back.
    /// </summary>
    private static readonly string[] DroppedTriggers =
    [
        "StorySearchIndex_PlotBeatDeleted",
        "StorySearchIndex_PlotBeatInserted",
        "StorySearchIndex_PlotBeatUpdated",
    ];

    /// <summary>The latest schema's triggers plus those a later migration dropped, in name order.</summary>
    public static IEnumerable<string> WithDroppedTriggers(IEnumerable<string> latest) =>
        latest.Concat(DroppedTriggers).Order(StringComparer.Ordinal);

    /// <summary>
    /// The latest schema's indexes plus those a later migration dropped, in SQLite's <c>ORDER BY name</c> order: what a
    /// rollback past the drop shows, before a <c>Before...</c> filter takes out what was added after its target.
    /// </summary>
    public static IEnumerable<string> WithDropped(IEnumerable<string> latest) =>
        latest.Concat(Dropped).Order(StringComparer.Ordinal);

    /// <summary>
    /// Semantic type groups (AddEntityTypeGroups, 2026-10-19, Issue #36): two tables, their keys' indexes, three indexes and four
    /// triggers.
    /// </summary>
    private static readonly string[] TypeGroups =
    [
        "sqlite_autoindex_EntityTypeGroupMembers_1",
        "sqlite_autoindex_EntityTypeGroups_1",
        "IX_EntityFieldDefinitions_TargetGroupId",
        "IX_EntityTypeGroupMembers_EntityTypeId",
        "IX_EntityTypeGroups_UniverseId_Name",
        "EntityTypeGroupMembers_SameUniverse_Insert",
        "EntityTypeGroupMembers_SameUniverse_Update",
        "EntityFieldDefinitions_TargetGroup_Insert",
        "EntityFieldDefinitions_TargetGroup_Update",
    ];

    /// <summary>
    /// A field's version and its history checks (AddEntityFieldVersion, 2026-10-20, Issue #39): two indexes on
    /// <c>EntityRevisionFieldValues</c>, by field and by choice.
    /// </summary>
    private static readonly string[] FieldHistory =
    [
        "IX_EntityRevisionFieldValues_FieldDefinitionId",
        "IX_EntityRevisionFieldValues_OptionId",
    ];

    /// <summary>Pending AI Changes (AddAiChangeProposals, 2026-10-23, ADR 0047): two tables, their keys' indexes and four indexes.</summary>
    private static readonly string[] AiChanges =
    [
        "sqlite_autoindex_AiChangeOperations_1",
        "sqlite_autoindex_AiChangeProposals_1",
        "IX_AiChangeOperations_ProposalId_Key",
        "IX_AiChangeOperations_ProposalId_Sequence",
        "IX_AiChangeProposals_ProposedByUserId_Status",
        "IX_AiChangeProposals_UniverseId_Status_CreatedAt",
    ];

    /// <summary>
    /// Relationships and moments in the Trash (AddRelationshipAndTimelineTrash, 2026-10-23, ADR 0048): one index on each table.
    /// </summary>
    private static readonly string[] LinkTrash =
    [
        "IX_Relationships_UniverseId_DeletedAt",
        "IX_TimelineEntries_UniverseId_DeletedAt",
    ];

    /// <summary>
    /// An entry's progression (AddEntityProgression, 2026-10-24, Issue #41): six tables, their keys' indexes and thirteen indexes.
    /// </summary>
    private static readonly string[] Progression =
    [
        "sqlite_autoindex_EntityEraFieldValues_1",
        "sqlite_autoindex_EntityEraScenes_1",
        "sqlite_autoindex_EntityEraStories_1",
        "sqlite_autoindex_EntityEras_1",
        "sqlite_autoindex_EntityProgressionRevisions_1",
        "sqlite_autoindex_EntityProgressions_1",
        "IX_EntityEraFieldValues_EntityEraId_FieldDefinitionId",
        "IX_EntityEraFieldValues_EraId",
        "IX_EntityEraFieldValues_FieldDefinitionId",
        "IX_EntityEraFieldValues_OptionId",
        "IX_EntityEraFieldValues_ReferencedEntityId",
        "IX_EntityEraScenes_SceneId",
        "IX_EntityEraStories_StoryId",
        "IX_EntityEras_EndEraId",
        "IX_EntityEras_EndMonthId",
        "IX_EntityEras_EntityId_SortOrder",
        "IX_EntityEras_StartEraId",
        "IX_EntityEras_StartMonthId",
        "IX_EntityProgressionRevisions_EntityId_Number",
    ];

    /// <summary>Relationship periods (AddRelationshipPeriods, 2026-10-24, Issue #18): a table, its key's index and six indexes.</summary>
    private static readonly string[] Periods =
    [
        "sqlite_autoindex_RelationshipPeriods_1",
        "IX_RelationshipPeriods_EndEraId",
        "IX_RelationshipPeriods_EndMonthId",
        "IX_RelationshipPeriods_EntityEraId",
        "IX_RelationshipPeriods_RelationshipId_SortOrder",
        "IX_RelationshipPeriods_StartEraId",
        "IX_RelationshipPeriods_StartMonthId",
    ];

    /// <summary>Forms and abilities (AddEntityFormsAndAbilities, 2026-10-24, Issue #42): seven tables, their keys' indexes and thirteen indexes.</summary>
    private static readonly string[] Forms =
    [
        "sqlite_autoindex_EntityAbilities_1",
        "sqlite_autoindex_EntityAbilityEras_1",
        "sqlite_autoindex_EntityAbilityForms_1",
        "sqlite_autoindex_EntityAbilityScenes_1",
        "sqlite_autoindex_EntityFormEras_1",
        "sqlite_autoindex_EntityFormScenes_1",
        "sqlite_autoindex_EntityForms_1",
        "IX_EntityAbilities_EntityId_SortOrder",
        "IX_EntityAbilities_UnlockEntityEraId",
        "IX_EntityAbilities_UnlockSceneId",
        "IX_EntityAbilities_UnlockTimelineEntryId",
        "IX_EntityAbilityEras_EntityEraId",
        "IX_EntityAbilityForms_EntityFormId",
        "IX_EntityAbilityScenes_SceneId",
        "IX_EntityFormEras_EntityEraId",
        "IX_EntityFormScenes_SceneId",
        "IX_EntityForms_EntityId_SortOrder",
        "IX_EntityForms_UnlockEntityEraId",
        "IX_EntityForms_UnlockSceneId",
        "IX_EntityForms_UnlockTimelineEntryId",
    ];

    /// <summary>Appearances (AddEntityAppearances, 2026-10-24, Issue #43): five tables, their keys' indexes and five indexes.</summary>
    private static readonly string[] Looks =
    [
        "sqlite_autoindex_EntityAppearanceEras_1",
        "sqlite_autoindex_EntityAppearanceForms_1",
        "sqlite_autoindex_EntityAppearanceImages_1",
        "sqlite_autoindex_EntityAppearanceScenes_1",
        "sqlite_autoindex_EntityAppearances_1",
        "IX_EntityAppearanceEras_EntityEraId",
        "IX_EntityAppearanceForms_EntityFormId",
        "IX_EntityAppearanceImages_EntityAppearanceId_SortOrder",
        "IX_EntityAppearanceScenes_SceneId",
        "IX_EntityAppearances_EntityId_SortOrder",
    ];

    /// <summary>
    /// Field sections (AddEntityFieldSections, 2026-10-24, Issue #26): a table, its key's index, two indexes and three triggers.
    /// </summary>
    private static readonly string[] Sections =
    [
        "sqlite_autoindex_EntityFieldSections_1",
        "IX_EntityFieldDefinitions_SectionId",
        "IX_EntityFieldSections_EntityTypeId",
        "EntityFieldDefinitions_SectionOfType_Insert",
        "EntityFieldDefinitions_SectionOfType_Update",
        "EntityFieldSections_Ungroup_Delete",
    ];

    /// <summary>Private notes (AddEntityPrivateNotes, 2026-10-24, issue 23): a table and its key's index.</summary>
    private static readonly string[] Notes =
    [
        "sqlite_autoindex_EntityPrivateNotes_1",
    ];

    /// <summary>Knowledge records (AddKnowledgeRecords, 2026-10-25, issue 15): a table, its key's index and four key indexes.</summary>
    private static readonly string[] Knowledge =
    [
        "sqlite_autoindex_KnowledgeRecords_1",
        "IX_KnowledgeRecords_UniverseId",
        "IX_KnowledgeRecords_KnowerEntityId",
        "IX_KnowledgeRecords_SubjectEntityId",
        "IX_KnowledgeRecords_SceneId",
    ];

    /// <summary>
    /// The Admin workspace (AddPlatformAdmin, 2026-10-25, issue 40, ADR 0059): a table, its key's index, one index, and the
    /// one-Admin index on <c>AspNetUsers</c>.
    /// </summary>
    private static readonly string[] Admin =
    [
        "sqlite_autoindex_AdminAuditRecords_1",
        "IX_AdminAuditRecords_TargetUserId_CreatedAt",
        "IX_AspNetUsers_SoleAdmin",
    ];

    /// <summary>AI change pictures in quarantine (AddAiChangeMedia, 2026-10-25, issue 59, ADR 0062): a table, its key's index and two indexes.</summary>
    private static readonly string[] AiMedia =
    [
        "sqlite_autoindex_AiChangeMedia_1",
        "IX_AiChangeMedia_OperationId",
        "IX_AiChangeMedia_UploadedByUserId",
    ];

    /// <summary>Friendly MCP addresses (AddMcpUniverseAliases, 2026-10-25, issue 59, ADR 0062): a table, its key's index and one index.</summary>
    private static readonly string[] McpAlias =
    [
        "sqlite_autoindex_McpUniverseAliases_1",
        "IX_McpUniverseAliases_Alias",
    ];

    /// <summary>Maps (AddUniverseMaps, 2026-10-25, issue 52, ADR 0060): two tables, their keys' indexes and four indexes.</summary>
    private static readonly string[] Maps =
    [
        "sqlite_autoindex_MapPins_1",
        "sqlite_autoindex_UniverseMaps_1",
        "IX_MapPins_EntityId",
        "IX_MapPins_MapId",
        "IX_MapPins_MapId_EntityId",
        "IX_UniverseMaps_UniverseId_Name",

        // A map's scale (AddMapCalibrations, 2026-10-25, issue 53, ADR 0061): one table and its key's index.
        "sqlite_autoindex_MapCalibrations_1",
    ];

    /// <summary>Universes with AI help off (AddUniverseAiHelpOff, 2026-10-28): a table and its key's index.</summary>
    private static readonly string[] AiHelp =
    [
        "sqlite_autoindex_UniverseAiHelpOff_1",
    ];

    /// <summary>Bug reports and feature requests (AddFeedbackReports, 2026-10-28): a table, its key's index and one index.</summary>
    private static readonly string[] Feedback =
    [
        "sqlite_autoindex_FeedbackReports_1",
        "IX_FeedbackReports_CreatedAt",
    ];

    /// <summary>Idea boards (AddIdeaBoards, 2026-10-27, ADR 0066): three tables, their keys' indexes and six indexes.</summary>
    private static readonly string[] Boards =
    [
        "sqlite_autoindex_IdeaBoards_1",
        "sqlite_autoindex_IdeaBoardCards_1",
        "sqlite_autoindex_IdeaBoardConnections_1",
        "IX_IdeaBoardCards_EntityId",
        "IX_IdeaBoardCards_IdeaId",
        "IX_IdeaBoardConnections_BoardId_FromCardId",
        "IX_IdeaBoardConnections_BoardId_ToCardId",
        "IX_IdeaBoards_OwnerId_DeletedAt_UpdatedAt",
        "IX_IdeaBoards_UniverseId_DeletedAt_UpdatedAt",
    ];

    /// <summary>
    /// Arcs as story structure (RestructureStoryArcs, 2026-11-11, ADR 0070): two tables, their keys' indexes and two indexes.
    /// </summary>
    private static readonly string[] StoryArcs =
    [
        "sqlite_autoindex_ChapterArcs_1",
        "sqlite_autoindex_SceneBeats_1",
        "IX_ChapterArcs_PlotArcId",
        "IX_SceneBeats_SceneId_SortOrder",
    ];

    /// <summary>
    /// Project-scoped entity types (AddProjectScopedEntityTypes, 2026-11-14, #143): one new index. The universe's own
    /// unique index keeps its name and gains a filter, so nothing else here changes.
    /// </summary>
    private static readonly string[] ProjectScopedTypes =
    [
        "IX_EntityTypes_ProjectId_Name",
    ];

    /// <summary>
    /// A comic chapter's pages and panels (AddComicPages, 2026-11-15, #147): two tables, their autoindexes and three
    /// indexes of their own.
    /// </summary>
    private static readonly string[] Pages =
    [
        "IX_ProjectPages_EpisodeId_SortOrder",
        "IX_ProjectPanels_CanonEntityId",
        "IX_ProjectPanels_PageId_SortOrder",
        "sqlite_autoindex_ProjectPages_1",
        "sqlite_autoindex_ProjectPanels_1",
    ];

    /// <summary>
    /// Cinema Sagas and Phases (AddCinemaSagas, 2026-11-17, #289): three tables, their keys' indexes and four indexes
    /// of their own.
    /// </summary>
    private static readonly string[] CinemaSagas =
    [
        "IX_CinemaPhaseMemberships_PhaseId_SortOrder",
        "IX_CinemaPhaseMemberships_ProjectId",
        "IX_CinemaPhases_SagaId_SortOrder",
        "IX_CinemaSagas_UniverseId_SortOrder",
        "sqlite_autoindex_CinemaPhaseMemberships_1",
        "sqlite_autoindex_CinemaPhases_1",
        "sqlite_autoindex_CinemaSagas_1",
    ];

    /// <summary>
    /// Comic Story Arcs and Events (AddComicCollections, 2026-11-17, #296): two tables, their keys' indexes and four
    /// indexes of their own; plus the Volume project index (AddComicVolumeProject, #297).
    /// </summary>
    private static readonly string[] ComicCollections =
    [
        "IX_ComicCollectionEntries_CollectionId_NodeId",
        "IX_ComicCollectionEntries_CollectionId_SortOrder",
        "IX_ComicCollectionEntries_NodeId",
        "IX_ComicCollections_ProjectId_SortOrder",
        "IX_ComicCollections_UniverseId_Kind_SortOrder",
        "sqlite_autoindex_ComicCollectionEntries_1",
        "sqlite_autoindex_ComicCollections_1",
    ];

    /// <summary>
    /// A project's seasons and episodes (AddProjectSeasons, 2026-11-15, #145): two tables, their keys' indexes and
    /// three indexes of their own.
    /// </summary>
    private static readonly string[] Seasons =
    [
        "IX_ProjectEpisodes_SeasonId_SortOrder",
        "IX_ProjectSeasons_ProjectId_Name",
        "IX_ProjectSeasons_ProjectId_SortOrder",
        "sqlite_autoindex_ProjectEpisodes_1",
        "sqlite_autoindex_ProjectSeasons_1",
    ];

    /// <summary>
    /// A project's own entries (AddProjectEntities, 2026-11-15, #144): two indexes on "Entities" and the trigger that
    /// keeps a lore entry a project entry stands for. The columns themselves are excluded by the tests that compare a
    /// table's columns, not here.
    /// </summary>
    private static readonly string[] ProjectEntities =
    [
        "IX_Entities_CanonEntityId",
        "IX_Entities_ProjectId_DeletedAt_UpdatedAt",
        "Entities_CanonLinkKeepsEntry_Delete",
    ];

    /// <summary>
    /// Creative projects (AddCreativeProjects, 2026-11-14, #138): one table, its key's index and two indexes.
    /// </summary>
    private static readonly string[] Projects =
    [
        "sqlite_autoindex_CreativeProjects_1",
        "IX_CreativeProjects_OwnerId_UpdatedAt",
        "IX_CreativeProjects_UniverseId_UpdatedAt",
    ];

    /// <summary>
    /// World Logic (AddWorldLogicSystems, 2026-11-15, #150, ADR 0072): six tables, their keys' autoindexes and seven
    /// indexes of their own. The migration only creates tables, so it drops nothing and rebuilds nothing.
    /// </summary>
    private static readonly string[] WorldLogic =
    [
        "sqlite_autoindex_LoreSystems_1",
        "sqlite_autoindex_LoreSystemRevisions_1",
        "sqlite_autoindex_SystemRules_1",
        "sqlite_autoindex_SystemRuleRevisions_1",
        "sqlite_autoindex_LoreSystemRules_1",
        "sqlite_autoindex_SystemRuleDependencies_1",
        "IX_LoreSystems_ProjectId",
        "IX_LoreSystems_UniverseId_ProjectId_NormalizedName",
        "IX_LoreSystems_UniverseId_UpdatedAt",
        "IX_LoreSystemRules_RuleId",
        "IX_SystemRules_ProjectId",
        "IX_SystemRules_UniverseId_UpdatedAt",
        "IX_SystemRuleDependencies_DependsOnRuleId",
    ];

    /// <summary>
    /// World Logic findings (AddWorldLogicFindings, 2026-11-15, #153, ADR 0072): three tables, their keys'
    /// autoindexes and six indexes of their own. The migration only creates tables, so it drops nothing and
    /// rebuilds nothing.
    /// </summary>
    /// <summary>
    /// Project ideas (AddIdeaProjects, 2026-11-15, #197): one index on the new Ideas.ProjectId. The column is added with
    /// SQLite's own ALTER, so Ideas is not rebuilt and keeps its search triggers.
    /// </summary>
    private static readonly string[] IdeaProjects =
    [
        "IX_Ideas_ProjectId_DeletedAt_UpdatedAt",
    ];

    private static readonly string[] Findings =
    [
        "sqlite_autoindex_WorldLogicFindings_1",
        "sqlite_autoindex_WorldLogicFindingEvidence_1",
        "sqlite_autoindex_WorldLogicFindingEvents_1",
        "IX_WorldLogicFindings_ProjectId",
        "IX_WorldLogicFindings_RuleId",
        "IX_WorldLogicFindings_UniverseId_Fingerprint",
        "IX_WorldLogicFindings_UniverseId_ProjectId",
        "IX_WorldLogicFindings_UniverseId_Status_Outcome",
        "IX_WorldLogicFindingEvents_FindingId_At",
    ];

    /// <summary>
    /// Submitted semantic findings (AddSemanticFindings, 2026-11-15, #154, ADR 0072): two tables, their keys'
    /// autoindexes and four indexes of their own. The migration only creates tables, so it drops nothing and
    /// rebuilds nothing.
    /// </summary>
    private static readonly string[] SemanticFindings =
    [
        "sqlite_autoindex_SemanticFindings_1",
        "sqlite_autoindex_SemanticFindingCitations_1",
        "IX_SemanticFindings_ProjectId",
        "IX_SemanticFindings_RuleId",
        "IX_SemanticFindings_UniverseId_ProjectId",
        "IX_SemanticFindings_UniverseId_Status_CreatedAt",
    ];

    /// <summary>
    /// Image fields (AddEntityFieldImages, 2026-11-16, Issue #238): one table, its key's autoindex and one index. The
    /// migration adds a column and creates a table, so it rebuilds nothing.
    /// </summary>
    private static readonly string[] FieldImages =
    [
        "sqlite_autoindex_EntityFieldImages_1",
        "IX_EntityFieldImages_FieldDefinitionId",

        // Audio fields (AddEntityFieldAudio, 2026-12-10): the same shape, a table of its own. Every helper that names the
        // image fields comes after them too, so they are listed here.
        "sqlite_autoindex_EntityFieldAudios_1",
        "IX_EntityFieldAudios_FieldDefinitionId",
    ];

    /// <summary>
    /// A universe's type templates (AddTypeTemplates, 2026-11-17, #281): three tables, their keys' autoindexes and
    /// three indexes of their own. The migration only creates tables, so it rebuilds nothing.
    /// </summary>
    private static readonly string[] TypeTemplates =
    [
        "sqlite_autoindex_TypeTemplates_1",
        "sqlite_autoindex_TypeTemplateFields_1",
        "sqlite_autoindex_TypeTemplateFieldOptions_1",
        "IX_TypeTemplates_UniverseId_Name",
        "IX_TypeTemplateFields_TemplateId",
        "IX_TypeTemplateFieldOptions_FieldId",
    ];

    /// <summary>
    /// A project's structure nodes (AddProjectNodes, 2026-11-17, #290): one table, its key's autoindex and two indexes.
    /// A comic node's picture (AddComicPanelScripts, #295): one table keyed by its node, its autoindex only.
    /// </summary>
    private static readonly string[] Nodes =
    [
        "sqlite_autoindex_ProjectNodes_1",
        "IX_ProjectNodes_ParentId", /* AddStoryStructureLevels, #616 */ "IX_ProjectNodes_StoryId_BeatId_ParentId_SortOrder", "IX_ProjectNodes_BeatId",
        "IX_ProjectNodes_ProjectId_ParentId_SortOrder", /* #616 */ "IX_ProjectLevels_StoryId_Key", "IX_ProjectLevels_StoryId_SortOrder",
        "sqlite_autoindex_ProjectNodeImages_1", /* AddProjectLevels, #614 */ "sqlite_autoindex_ProjectLevels_1", "IX_ProjectLevels_ProjectId_Key", "IX_ProjectLevels_ProjectId_SortOrder", /* AddEntityTypeTombstones, #638 */ "sqlite_autoindex_EntityTypeTombstones_1",

        // Story and project covers (AddStoryProjectCoversAndProjectOrder): two tables keyed by their subject, one index each.
        "sqlite_autoindex_StoryCovers_1",
        "sqlite_autoindex_ProjectCovers_1",
        "IX_StoryCovers_UniverseId",
        "IX_ProjectCovers_UniverseId",
    ];

    /// <summary>
    /// A System's state machine (AddSystemMachines, 2026-11-17, #357, ADR 0073): three tables, their keys' autoindexes
    /// and three indexes of their own. The migration only creates tables, so it drops nothing and rebuilds nothing.
    /// </summary>
    private static readonly string[] Machines =
    [
        "sqlite_autoindex_SystemMachines_1",
        "sqlite_autoindex_SystemStates_1",
        "sqlite_autoindex_SystemTransitions_1",
        "IX_SystemTransitions_GuardRuleId",
        "IX_SystemTransitions_SystemId_FromStateId",
        "IX_SystemTransitions_SystemId_ToStateId",
    ];

    /// <summary>
    /// Machine findings (AddMachineFindings, 2026-11-17, #360, ADR 0073): one table, its key's autoindex and one index of
    /// its own. The findings table is rebuilt to make RuleId nullable, and its indexes come back under the same names.
    /// </summary>
    private static readonly string[] MachineFindings =
    [
        "sqlite_autoindex_WorldLogicFindingMachines_1",
        "IX_WorldLogicFindingMachines_SystemId",
    ];

    /// <summary>
    /// Whether an index or trigger name (or "name on table") predates creative projects, the newest migration. A test that
    /// rolls back to its own target rolls back past this one too, so what it added is not there to compare.
    /// </summary>
    public static bool BeforeProjects(string name) =>
        !Projects.Concat(ProjectScopedTypes).Concat(ProjectEntities).Concat(Seasons).Concat(CinemaSagas).Concat(ComicCollections).Concat(Pages).Concat(WorldLogic).Concat(Findings).Concat(IdeaProjects).Concat(SemanticFindings).Concat(FieldImages).Concat(TypeTemplates).Concat(Nodes).Concat(Machines).Concat(MachineFindings)
            .Any(later => name == later || name.StartsWith($"{later} ", StringComparison.Ordinal));

    /// <summary>Whether an index or trigger name predates AI change pictures - and so everything after them.</summary>
    public static bool BeforeAiMedia(string name) =>
        !AiMedia.Concat(McpAlias).Concat(Boards).Concat(Feedback).Concat(AiHelp).Concat(StoryArcs).Concat(Projects).Concat(ProjectScopedTypes).Concat(ProjectEntities).Concat(Seasons).Concat(CinemaSagas).Concat(ComicCollections).Concat(Pages).Concat(WorldLogic).Concat(Findings).Concat(IdeaProjects).Concat(SemanticFindings).Concat(FieldImages).Concat(TypeTemplates).Concat(Nodes).Concat(Machines).Concat(MachineFindings).Any(later => name == later || name.StartsWith($"{later} ", StringComparison.Ordinal));

    /// <summary>Whether an index or trigger name predates semantic type groups.</summary>
    public static bool BeforeTypeGroups(string name) =>
        !TypeGroups.Concat(FieldHistory).Concat(AiChanges).Concat(LinkTrash).Concat(Progression).Concat(Periods).Concat(Forms).Concat(Looks).Concat(Sections).Concat(Notes).Concat(Knowledge).Concat(Admin).Concat(Maps).Concat(AiMedia).Concat(McpAlias).Concat(Boards).Concat(Feedback).Concat(AiHelp).Concat(StoryArcs).Concat(Projects).Concat(ProjectScopedTypes).Concat(ProjectEntities).Concat(Seasons).Concat(CinemaSagas).Concat(ComicCollections).Concat(Pages).Concat(WorldLogic).Concat(Findings).Concat(IdeaProjects).Concat(SemanticFindings).Concat(FieldImages).Concat(TypeTemplates).Concat(Nodes).Concat(Machines).Concat(MachineFindings).Any(later => name == later || name.StartsWith($"{later} ", StringComparison.Ordinal));

    /// <summary>Whether an index or trigger name (or "name on table") predates nested types - and so everything after them.</summary>
    public static bool BeforeNestedTypes(string name) =>
        !NestedTypes.Concat(Memberships).Concat(ReferenceTargets).Concat(TimelineStories).Concat(Calendars).Concat(Storage).Concat(Comments).Concat(Suggestions).Concat(Mcp).Concat(TypeGroups).Concat(FieldHistory).Concat(AiChanges).Concat(LinkTrash).Concat(Progression).Concat(Periods).Concat(Forms).Concat(Looks).Concat(Sections).Concat(Notes).Concat(Knowledge).Concat(Admin).Concat(Maps).Concat(AiMedia).Concat(McpAlias).Concat(Boards).Concat(Feedback).Concat(AiHelp).Concat(StoryArcs).Concat(Projects).Concat(ProjectScopedTypes).Concat(ProjectEntities).Concat(Seasons).Concat(CinemaSagas).Concat(ComicCollections).Concat(Pages).Concat(WorldLogic).Concat(Findings).Concat(IdeaProjects).Concat(SemanticFindings).Concat(FieldImages).Concat(TypeTemplates).Concat(Nodes).Concat(Machines).Concat(MachineFindings)
            .Any(later => name == later || name.StartsWith($"{later} ", StringComparison.Ordinal));

    /// <summary>Whether an index or trigger name predates the link field's allowed type - and so everything after it.</summary>
    public static bool BeforeReferenceTargets(string name) =>
        !ReferenceTargets.Concat(TimelineStories).Concat(Calendars).Concat(Storage).Concat(Comments).Concat(Suggestions).Concat(Mcp).Concat(TypeGroups).Concat(FieldHistory).Concat(AiChanges).Concat(LinkTrash).Concat(Progression).Concat(Periods).Concat(Forms).Concat(Looks).Concat(Sections).Concat(Notes).Concat(Knowledge).Concat(Admin).Concat(Maps).Concat(AiMedia).Concat(McpAlias).Concat(Boards).Concat(Feedback).Concat(AiHelp).Concat(StoryArcs).Concat(Projects).Concat(ProjectScopedTypes).Concat(ProjectEntities).Concat(Seasons).Concat(CinemaSagas).Concat(ComicCollections).Concat(Pages).Concat(WorldLogic).Concat(Findings).Concat(IdeaProjects).Concat(SemanticFindings).Concat(FieldImages).Concat(TypeTemplates).Concat(Nodes).Concat(Machines).Concat(MachineFindings).Any(later => name == later || name.StartsWith($"{later} ", StringComparison.Ordinal));

    /// <summary>Whether an index or trigger name predates a moment's stories - and so everything after it.</summary>
    public static bool BeforeTimelineStories(string name) =>
        !TimelineStories.Concat(Calendars).Concat(Storage).Concat(Comments).Concat(Suggestions).Concat(Mcp).Concat(TypeGroups).Concat(FieldHistory).Concat(AiChanges).Concat(LinkTrash).Concat(Progression).Concat(Periods).Concat(Forms).Concat(Looks).Concat(Sections).Concat(Notes).Concat(Knowledge).Concat(Admin).Concat(Maps).Concat(AiMedia).Concat(McpAlias).Concat(Boards).Concat(Feedback).Concat(AiHelp).Concat(StoryArcs).Concat(Projects).Concat(ProjectScopedTypes).Concat(ProjectEntities).Concat(Seasons).Concat(CinemaSagas).Concat(ComicCollections).Concat(Pages).Concat(WorldLogic).Concat(Findings).Concat(IdeaProjects).Concat(SemanticFindings).Concat(FieldImages).Concat(TypeTemplates).Concat(Nodes).Concat(Machines).Concat(MachineFindings).Any(later => name == later || name.StartsWith($"{later} ", StringComparison.Ordinal));

    /// <summary>Whether an index or trigger name predates custom calendars - and so everything after them.</summary>
    public static bool BeforeCalendars(string name) =>
        !Calendars.Concat(Storage).Concat(Comments).Concat(Suggestions).Concat(Mcp).Concat(TypeGroups).Concat(FieldHistory).Concat(AiChanges).Concat(LinkTrash).Concat(Progression).Concat(Periods).Concat(Forms).Concat(Looks).Concat(Sections).Concat(Notes).Concat(Knowledge).Concat(Admin).Concat(Maps).Concat(AiMedia).Concat(McpAlias).Concat(Boards).Concat(Feedback).Concat(AiHelp).Concat(StoryArcs).Concat(Projects).Concat(ProjectScopedTypes).Concat(ProjectEntities).Concat(Seasons).Concat(CinemaSagas).Concat(ComicCollections).Concat(Pages).Concat(WorldLogic).Concat(Findings).Concat(IdeaProjects).Concat(SemanticFindings).Concat(FieldImages).Concat(TypeTemplates).Concat(Nodes).Concat(Machines).Concat(MachineFindings).Any(later => name == later || name.StartsWith($"{later} ", StringComparison.Ordinal));

    /// <summary>Whether an index or trigger name predates review comments - and so everything after them.</summary>
    public static bool BeforeComments(string name) =>
        !Comments.Concat(Suggestions).Concat(Mcp).Concat(TypeGroups).Concat(FieldHistory).Concat(AiChanges).Concat(LinkTrash).Concat(Progression).Concat(Periods).Concat(Forms).Concat(Looks).Concat(Sections).Concat(Notes).Concat(Knowledge).Concat(Admin).Concat(Maps).Concat(AiMedia).Concat(McpAlias).Concat(Boards).Concat(Feedback).Concat(AiHelp).Concat(StoryArcs).Concat(Projects).Concat(ProjectScopedTypes).Concat(ProjectEntities).Concat(Seasons).Concat(CinemaSagas).Concat(ComicCollections).Concat(Pages).Concat(WorldLogic).Concat(Findings).Concat(IdeaProjects).Concat(SemanticFindings).Concat(FieldImages).Concat(TypeTemplates).Concat(Nodes).Concat(Machines).Concat(MachineFindings).Any(later => name == later || name.StartsWith($"{later} ", StringComparison.Ordinal));

    /// <summary>Whether an index or trigger name predates suggested changes.</summary>
    public static bool BeforeSuggestions(string name) =>
        !Suggestions.Concat(Mcp).Concat(TypeGroups).Concat(FieldHistory).Concat(AiChanges).Concat(LinkTrash).Concat(Progression).Concat(Periods).Concat(Forms).Concat(Looks).Concat(Sections).Concat(Notes).Concat(Knowledge).Concat(Admin).Concat(Maps).Concat(AiMedia).Concat(McpAlias).Concat(Boards).Concat(Feedback).Concat(AiHelp).Concat(StoryArcs).Concat(Projects).Concat(ProjectScopedTypes).Concat(ProjectEntities).Concat(Seasons).Concat(CinemaSagas).Concat(ComicCollections).Concat(Pages).Concat(WorldLogic).Concat(Findings).Concat(IdeaProjects).Concat(SemanticFindings).Concat(FieldImages).Concat(TypeTemplates).Concat(Nodes).Concat(Machines).Concat(MachineFindings).Any(later => name == later || name.StartsWith($"{later} ", StringComparison.Ordinal));
}
