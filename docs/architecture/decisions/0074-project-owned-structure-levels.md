# ADR 0074 - A project owns its structure levels; the rules are derived from them

Status: accepted (2026-12-01)

## Context

Film, Series and Comic projects keep their hierarchy in one generic node table (`ProjectNodes`, #290). Which level
may sit where was a static map keyed by format (`ProjectStructures`). The owner wants an author to rename, add and
remove levels per project (#596): remove Act so Chapter becomes the root, add Speech after Beat. A level must have a
stable id, existing projects must open with the hierarchy they have today, and nothing may be lost silently.

## Decision

1. **Lazy storage with derived default ids, no seeding migration.** A project's levels are stored (`ProjectLevels`)
   only once the author changes them (#615). Until then the project resolves to its format's default list, and each
   default level's id is a name-based UUID v5 over the project id and the key. The ids are stable from the first read
   and are kept when the defaults are saved. The migration only creates an empty table.
2. **Keys are immutable, labels rename.** A node keeps its `Level` key, so a rename touches one row and no node.
3. **An ordered list with an optional flag, not an explicit child map.** The roots are the first level plus the next
   while the current one is optional; level i holds level i+1 plus the next while that one is optional. All eleven
   current formats are such a list, and each default list derives exactly the map it replaced.
4. **Project owner only, and saved levels are never deleted to make a change fit.** A kind or format change is refused
   with 409 `project_levels_configured` while saved levels exist; the author restores the defaults first (#615).
   Writing keeps its own tables; story-owned levels are #616.

   **Amended by #615.** A kind or format change no longer refuses saved levels. With saved levels, every node must
   fit the new kind and format's default list; if one does not, the change is refused 409 `project_structure_conflict`
   with counts per level and nothing changes. If every node fits, the saved rows are cleared in the same transaction
   as the change, so the project resolves to the new defaults. Nodes are never moved or dropped. `project_levels_configured`
   is gone. Restoring defaults is `DELETE /api/projects/{id}/levels`, under the same fit check.

   **Amended by #616.** A Writing story saves its own levels in `ProjectLevels` (`StoryId`, `ProjectId` null): the
   built-ins `arc, chapter, scene, beat` stay first in that order with their own optional flags (Arc alone may be left
   out, and only while the story has no arc, live or in the Trash), and custom levels follow Beat. A custom level's
   nodes are `ProjectNodes` rows owned by the story (`StoryId`) and anchored to a beat (`BeatId`, every node of a
   subtree carries its root's beat). The existing `/structure` and `/levels` routes resolve a story id with the
   story's access; `project_levels_not_editable` is gone. A scene save may name its beats' ids so nodes follow a
   reordered beat; removing a beat that holds nodes is 409 `project_structure_conflict`.

   **Amended by #598.** Every `ProjectNodes` row holds its own Idea / Draft / Canon status, Lore's `CanonStatus`. New
   and existing nodes are Draft. A node save may send `canonStatus`; without it the status stays. A change touches that
   node only, never its children. Writing's built-in Arc, Chapter, Scene and Beat tables carry no status. MCP
   `get_project_structure` and `get_story` nodes show it.

   **Amended by #599.** The Writing story page reads the story's levels and nodes (`useStoryNodes`, one read owned by
   `StoryPage`) and names its rows, buttons, counts and drawers with the author's labels; an unnamed level keeps the
   built-in word. A story without the Arc level shows chapters as its root list and no Arc control. Nodes of a custom
   level after Beat sit under their beat on the scene card. No data, API or backup change.

   **Amended by #600 (C1, #669).** A Film or Series without a format resolves its kind's default levels
   (`ProjectStructures.DefaultLevels(kind, format)`): a Film `sequence, scene, beat`, a Series the `tv-show` list.
   `ProjectLevels.RulesFor(kind, format)` is the one lookup for the structure, the level routes, the format change
   guard and backup validation. `Format` stays null, and the tree read names it null. With no saved levels, a kind or
   format change between Film and Series that would strand a node is refused with `project_structure_conflict` and
   counts per level; changes to or from other kinds are unchanged.

   **Amended by #601.** A `ProjectNodes` row may name a lore entry of its universe (`CanonEntityId`, #665): nullable,
   no foreign key, the same shape as a legacy Comic panel's. A node save sends `canonEntityId` (null clears) and the
   route checks a changed one with `CanonLink.CheckAsync`; any level takes it, a Writing story's node does not. The read
   returns `canonEntityName`, null once the entry is no longer live. The panel card and the panel drawer reuse
   `PanelLore`. MCP `get_project_structure` nodes show `canonEntityId`.

   **Amended by #666.** A Comic without a format resolves `chapter, page, panel`. A Comic's legacy rows are converted
   once into nodes with the same ids, order and dates, and its volumes into Volumes with the same ids, at startup
   (`ComicLegacyBackfill`, one transaction per project) and inside a universe restore. A page's notes become its node's
   text, because a node's `Notes` belong to a panel. `ComicLegacyLevels.Fit` widens a level list that cannot hold the
   rows (inserted levels are optional), so no node is stranded; saved levels keep their id, key, label and order, and
   a level saved without a name may stay so. The Comic page and panel routes are gone and the season routes refuse a
   Comic; the legacy tables stay for older backups. A Volume also holds `episode` nodes. The save caps are not applied
   to a conversion.

   **Amended by #670.** A Film's or Series' legacy rows are converted once into nodes with the same ids, order and dates:
   a season becomes a `season` (Series) or `sequence` (Film) root after the roots already there, an episode an `episode`
   or `scene` child. `CinemaLegacyBackfill` runs it at startup and, after a restore has committed, for the restored
   universe, so it never fails a restore. `CinemaLegacyLevels.Fit` widens the level list like the Comic one. A list that
   holds the inner level above the outer, one that would pass 12 levels, or an episode that holds Comic pages keeps that
   project's rows, logged at every start. The season routes are gone; the legacy tables stay for older backups.

Universe backup format 60 carries saved levels; format 61 adds `storyLevels` and `storyNodes` (#616); format 63 adds each node's `canonStatus`, and an older file restores every node as Draft (#598); format 64 adds a project node's `canonEntityId`, written only when its lore entry is in the file, and an older file restores every node with none (#665); a node in a backup is checked against its project's saved levels when
they are valid, else against its format's defaults.

## Consequences

- Every caller of `ProjectStructures` compiles unchanged; node create and move read the resolved rules.
- The tree read gains `levels` (id, key, label, optional, order). `roots` and `children` stay. MCP `get_project_structure` and `get_story` return the same `levels` (#617); `get_story` also lists custom-level nodes, capped at 80.
- Writing levels, restoring defaults and the UI are later children of #596 (#615, #616, #617).
