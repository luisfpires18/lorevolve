# Configurable structure matrix

Issue #689 (part of #603). Which API test proves each level configuration scenario, per project type. All classes are
in `tests/LorEvolve.Api.Tests`. A cell with two tests needs both. When a scenario or a test name changes, change the
cell in the same pull request. UI coverage is #690.

Short names used below:

| Short | Class |
| --- | --- |
| Endpoint | `ProjectLevelEndpointTests` |
| Guard | `ProjectLevelGuardTests` |
| Kind | `ProjectLevelKindMatrixTests` |
| Backup | `ProjectLevelBackupTests` |
| Cinema | `CinemaConfiguredStructureTests` |
| Comic | `ComicConfiguredStructureTests` |
| StoryLevel | `StoryLevelEndpointTests` |
| StoryNode | `StoryNodeEndpointTests` |
| StoryIso | `StoryNodeIsolationTests` |
| StoryBackup | `StoryStructureBackupTests` |
| NodeStatus | `ProjectNodeStatusTests` |
| McpTool | `McpProjectEntityToolTests` |
| McpLevel | `McpConfiguredLevelTests` |

## Matrix

| Scenario | Writing story | Film | Series | Comic |
| --- | --- | --- | --- | --- |
| Rename keeps ids and nodes | `StoryLevel.A_rename_keeps_level_ids_and_the_nodes_at_a_renamed_custom_level` | `Endpoint.A_rename_keeps_ids_keys_and_nodes_and_a_saved_default_list_keeps_its_version` | `Kind.A_rename_keeps_ids_and_nodes` | `Kind.A_rename_keeps_ids_and_nodes` |
| Remove an empty top level, the next one is the root | `StoryLevel.Arc_goes_only_while_the_story_has_no_arc_and_then_a_new_arc_is_refused` | `Endpoint.Removing_an_empty_top_level_and_adding_a_custom_level_reshape_node_create` (Act), `Kind.Removing_an_empty_top_level_makes_the_next_level_the_root` (Sequence) | `Kind.Removing_an_empty_top_level_makes_the_next_level_the_root` | `Kind.Removing_an_empty_top_level_makes_the_next_level_the_root` |
| Insert a custom level, node create allows it under its parent | `StoryNode.Speech_sits_under_a_beat_and_is_refused_anywhere_else` | `Endpoint.Removing_an_empty_top_level_and_adding_a_custom_level_reshape_node_create` | `Cinema.Renamed_and_custom_levels_hold_nodes_and_status_and_touch_no_other_project` | `Comic.A_custom_level_holds_nodes_and_status_and_touches_no_other_Comic` |
| Reorder empty levels | `StoryLevel.Two_empty_custom_levels_swap_and_node_create_follows_the_new_order` | `Endpoint.Reordering_empty_levels_moves_the_root` | `Kind.Reordering_empty_levels_moves_the_root` | `Kind.Reordering_empty_levels_moves_the_root` |
| A populated level cannot be removed or moved, with counts | `StoryLevel.Moving_a_populated_custom_level_is_refused_with_counts_and_a_refused_arc_removal_changes_nothing`, `StoryLevel.A_level_holding_nodes_cannot_go_even_when_only_a_scene_in_the_trash_holds_them` | `Guard.Removing_or_moving_a_populated_level_is_refused_with_counts`, `Kind.A_populated_level_cannot_be_removed_or_moved_and_the_answer_carries_counts` (top level) | `Kind.A_populated_level_cannot_be_removed_or_moved_and_the_answer_carries_counts` | `Kind.A_populated_level_cannot_be_removed_or_moved_and_the_answer_carries_counts` |
| A parent the level rules refuse is rejected | `StoryNode.Speech_sits_under_a_beat_and_is_refused_anywhere_else` | `Endpoint.Removing_an_empty_top_level_and_adding_a_custom_level_reshape_node_create` | `Cinema.Renamed_and_custom_levels_hold_nodes_and_status_and_touch_no_other_project` | `Comic.A_custom_level_holds_nodes_and_status_and_touches_no_other_Comic` |
| A parent from another project is rejected | `StoryIso.Another_owners_beat_or_node_is_never_a_place_and_a_node_answers_only_on_its_own_route` | `Guard.A_level_or_parent_of_another_project_is_refused_and_another_users_project_is_hidden` | `Kind.A_level_or_parent_of_another_project_is_refused` | `Kind.A_level_or_parent_of_another_project_is_refused` |
| Node status persists: fresh read and backup round trip | `NodeStatus.A_custom_project_level_node_and_a_story_node_hold_their_own_status`, `StoryBackup.Story_node_statuses_round_trip_and_an_older_file_restores_them_as_draft` | `Cinema.Renamed_and_custom_levels_hold_nodes_and_status_and_touch_no_other_project`, `Backup.Each_node_status_round_trips_an_older_file_restores_draft_and_an_unknown_one_is_refused` | `Cinema.Renamed_and_custom_levels_hold_nodes_and_status_and_touch_no_other_project`, `Backup.A_series_and_a_comic_keep_each_node_status_through_a_backup` | `Comic.A_custom_level_holds_nodes_and_status_and_touches_no_other_Comic`, `Backup.A_series_and_a_comic_keep_each_node_status_through_a_backup` |
| Two projects of one kind keep separate levels | `StoryLevel.A_custom_level_stays_in_its_story` | `Cinema.Renamed_and_custom_levels_hold_nodes_and_status_and_touch_no_other_project` | `Cinema.Renamed_and_custom_levels_hold_nodes_and_status_and_touch_no_other_project` | `Comic.A_custom_level_holds_nodes_and_status_and_touches_no_other_Comic` |
| The MCP structure read shows the configured names | `McpLevel.A_story_read_shows_a_renamed_and_a_custom_level_label` | `McpTool.The_structure_lists_the_configured_levels_and_none_for_a_game` | `McpLevel.The_structure_tool_shows_a_renamed_and_a_custom_level` | `McpLevel.The_structure_tool_shows_a_renamed_and_a_custom_level` |
| A stale version is refused | `StoryLevel.A_story_saves_speech_after_beat_and_relabels_a_built_in_keeping_its_derived_id` | `Endpoint.A_stale_version_is_refused_with_the_current_one_and_a_missing_one_is_a_400` | `Kind.A_stale_version_is_refused_with_the_current_one` | `Kind.A_stale_version_is_refused_with_the_current_one` |

## Notes

- A Writing story keeps Arc, Chapter, Scene and Beat in order by design
  (`StoryLevel.The_built_ins_stay_in_order_with_their_flags_and_a_custom_level_goes_after_beat`), so its reorder cell
  swaps two custom levels.
- No default Comic format has a `volume` level, so the Comic top level tested is `chapter` (`manga`). The Series
  cells of `Kind` use `tv-show`.
- "Removing a populated level" is refused with counts and changes nothing. No node is moved automatically (#615).
- Statuses of the built-in Writing levels are not covered here: that is an open owner question.

## Run these tests

```shell
dotnet test tests/LorEvolve.Api.Tests --filter "FullyQualifiedName~ProjectLevel|FullyQualifiedName~StoryLevelEndpointTests|FullyQualifiedName~StoryNode|FullyQualifiedName~ProjectNodeStatusTests|FullyQualifiedName~StoryStructureBackupTests|FullyQualifiedName~CinemaConfiguredStructureTests|FullyQualifiedName~ComicConfiguredStructureTests|FullyQualifiedName~McpConfiguredLevelTests|FullyQualifiedName~McpProjectEntityToolTests"
```
