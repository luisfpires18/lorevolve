# Audit: "Import lore entity" on a Gaming project entry

Issue #607, plan and review on PR #612. Date: 2026-12-01. Investigation only: no product code changed here.
Follow-up fix: #620 ([LOREX-150]).

## Verdict

The import is not broken in the API: matching, link copies, permissions, isolation and the version check all behave as
coded. What fails is what the author sees. In the case the owner most likely met (a starter lore entity imported into a
Game template entry) the import copies nothing and the page shows nothing, so the button looks dead.

**Root cause.** The import copies field values only, matched to the project type's fields by name and kind. It never
copies name, summary, aliases, tags, article or pictures. The starter lore types a new universe gets have no fields at
all (`src/LorEvolve.Api/Features/Lore/EntityTypeDefaults.cs`), and the Game template types hold only `Notes`, `Cost`
and `Supported players` (`src/LorEvolve.Api/Features/ProjectEntities/ProjectTemplates.cs:43`). So the API answers
`200` with `imported: []` and `skipped: []`, and `importLore` in `src/LorEvolve.Web/src/lore/useEntryActions.ts:132`
shows a message only when `skipped` is not empty. Nothing on the page changes. The entry's Lore link
(`CanonEntityId`) is set, but view mode does not show it.

Classification: **UI failure** (missing outcome feedback), caused by expected API behavior on data that has nothing to
copy. Not an API failure, not a persistence or rendering failure.

## Hypotheses from the plan

| # | Hypothesis | Result |
| --- | --- | --- |
| 1 | Silent no-op when nothing matches | **Held.** Reproduced in the UI and the API (cases A1, A6, A7). Root cause above. |
| 2 | Name, summary, article, aliases, tags not copied | **Held, by design.** The lore entity's summary, alias and tag did not arrive (A1). It adds to the confusion of 1. |
| 3 | Game template field names differ from lore field names | **Held.** Starter lore types have 0 fields each; Game types have 1 or 2. Nothing can match by default. |
| 4 | Link fields skipped when the project has no type of the target's type name | **Held, by design, and named.** `Home` (to a Location) is skipped and listed in `skipped` (A8). |
| 5 | Picker or request failure | **Ruled out.** The picker lists lore only, the request is sent, no 4xx/5xx, no console error, no server exception. |
| 6 | Rendering keeps the old view | **Ruled out.** After a matching import the page shows the new values, and a reload shows the same. |

## Environment

- Local stack from the worktree `D:\tmp\lv-607` at `603aca09` (branch `docs/gameentity-lore-import-audit`, based on
  `dev`): API on port 5291 (`ASPNETCORE_ENVIRONMENT=Development`), Vite on 5191, own SQLite file
  `App_Data/lorevolve.audit607.db`. Never DEV or PROD data.
- Fresh local test accounts (owner and a viewer), a universe created with the starter types, a second universe for the
  isolation case, and a Game project with the Game template applied.
- Browser: the `chrome-devtools` MCP, isolated Chrome context. API cases: direct HTTP calls with the owner's or the
  viewer's session cookie. The viewer membership row was written straight into the local DB (setup only).
- Server log: no request logging at the default level; the log has no exception or `fail:` line for the whole run.
- Lore types used: the starter `Item` and `Location`; a custom `Soldier` (`Cost` Number, `Notes` LongText, `Rank`
  Select Captain/Private, `Supported players` MultiSelect 2/9, `Weapon` link to Item, `Home` link to Location,
  `Portrait` Image); a custom `Relic` (`Notes` and `Cost` as ShortText).
- Lore entities: `Starter Sword` (Item, summary, alias and tag, no field values), `Starter Keep` (Location), `Grunt`
  (Soldier, every field set except Portrait), `Nine Player Grunt` (only `Supported players` = 9), `Empty Soldier`
  (no values), `Short Relic`.
- Game types after the template: Map (`Supported players` MultiSelect 2 to 8, `Notes`), Unit (`Cost`, `Notes`), Item
  (`Notes`). For the link cases, `Weapon` and `Home` (link fields) were added to Unit.

## Cases

Steps are the plan's step 4. "UI" means through the page in the browser; "API" means a direct call.

| Id | Case | Path | Observed | Expected | Class |
| --- | --- | --- | --- | --- | --- |
| A1 | Starter lore `Starter Sword` into a default Game `Item` entry (hypothesis 3, as the owner most likely met it) | UI + API | `POST .../import-lore` `{"loreEntityId":"c38a...","expectedVersion":1}` -> `200`, `imported: []`, `skipped: []`, `copied: []`. Page unchanged, no message, no console error. Reload: same. DB: entry `Version` 1, 0 field values, 1 revision (the create), `CanonEntityId` = the lore id. Lore row unchanged. | A message saying nothing was imported and why | **UI failure** (root cause) |
| A2 | `Grunt` into a Unit entry that already holds `Cost`=1, `Notes` | UI + API | `200`, `imported: [Cost, Notes]`, `skipped: [Supported players, Rank, Home]` (UI run, with Weapon field) or `[..., Weapon, Home]` (API run, without). Page shows "Imported from Grunt. Not imported: Supported players, Rank, Home." and Cost 5, Notes, Weapon. Reload: same. DB: `Version` 2, a new revision. | As observed | Pass |
| A3 | Option that exists only in the lore: `Nine Player Grunt` (9) into a Map | API | `200`, `imported: []`, `skipped: [Supported players]` | As observed | Pass |
| A4 | Option partly matching: `Grunt` (2 and 9) into a Map | API | `200`, `imported: [Supported players, Notes]`; the field holds only "2". "9" is dropped and not named. | "9" named as not imported | **Minor UI/API gap** |
| A5 | Same name, different kind: `Short Relic` (`Notes`, `Cost` as ShortText) into the Unit after A2 | API | `200`, `imported: []`, `skipped: [Cost, Notes]`; the Unit keeps A2's values; `CanonEntityId` keeps Grunt (the first import) | As observed | Pass |
| A6 | No field values: `Empty Soldier` into a Unit | API | `200`, both lists empty, no change | Message, as A1 | **UI failure** (same as A1) |
| A7 | Picture only: lore `Portrait Only` (Soldier) with a picture in its `Portrait` Image field and a profile picture, no other values, into a new Unit entry `UI Portrait` | UI | Both uploads `PUT .../field-images/{fieldId}` and `PUT .../image` -> `200`. Import `{"loreEntityId":"0871...","expectedVersion":1}` -> `200`, `imported: []`, `skipped: []`, `copied: []`. Page unchanged, no message. DB: the lore entity has 1 `EntityFieldImages` row and 1 `EntityImages` row; the game entry has 0 of each, 0 field values, `Version` 1, 1 revision, `CanonEntityId` = the lore id. A field picture lives in `EntityFieldImages`, not `EntityFieldValues`, so the import never sees it (the Image branch at `ProjectEntityImportMapping.cs:54` is not even reached). | Message, as A1 | **UI failure** (same as A1) |
| A8 | Link field, target type exists (`Weapon` -> Item) and does not (`Home` -> Location) | API | `Weapon` imported and linked to the project entry `Game Sword`, which A1 had already made the copy of `Starter Sword` (`CanonEntityId`), so `copied: []` and no new copy. `Home` skipped and named. Second import: same, no duplicate copy. | As observed | Pass |
| A9 | Re-import of the same lore entity | API | `200`, same lists, `Version` stays 2 (no change, no new revision) | As observed | Pass |
| A10 | Stale version, two tabs | UI | Other tab imports `Grunt` (version 1 -> 2); this tab then imports `Starter Sword` with version 1 -> `409 project_entity_changed`. The page reloads the latest entry, but the message is the canon status text: "This entry changed after you opened it, so the status wasn't changed ... Choose the status again". | An import-specific message | **Minor UI failure** (wrong text) |
| A11 | Viewer without edit rights | API | Viewer can `GET` the entry (`200`); `POST import-lore` -> `403 universe_permission_denied`. Button: shown only when `access.editContent` (`EntryTools.tsx:79`); not checked live as the viewer. | As observed | Pass |
| A12 | Lore id from another universe | API | `404` | `404` | Pass |
| A13 | A project entry id passed as `loreEntityId` | API | `404` | `404` | Pass |
| A14 | Button visibility | UI | View mode: shown. Edit mode: hidden. While writing the article: hidden by `EntryTools.tsx` (code only). | As observed | Pass |
| A15 | Picker | UI | Lists the six lore entities with their type; no project entries. A name with no match: "No lore entity has that name." Close without choosing: no import request sent. | As observed | Pass |

Existing tests: `dotnet test tests/LorEvolve.Api.Tests --filter "FullyQualifiedName~ProjectEntityImportTests"`:
Passed 2, Failed 0. They cover the matching and link path and the stale/foreign refusals, not the empty result.

## Expected semantics, compared

- **Field mapping:** same name (case-insensitive) and same kind. Confirmed (A2, A5).
- **Options:** matched by text. Confirmed, but a partly matching field drops the rest without naming it (A4).
- **Links:** to the project's own copy of the target, made when missing, only when the project has a type of the
  target's type name; a copy takes plain values only. Confirmed (A8).
- **Permissions and isolation:** write access required; lore must be in the same universe and not a project entry.
  Confirmed (A11 to A13).
- **Version:** stale version refused with `409`, nothing written. Confirmed (A10); only the message is wrong.
- **Lore untouched:** the lore rows keep `Version` 1 and their `UpdatedAt` after every case.
- **Lore link:** `CanonEntityId` is set on the first import even when nothing is copied (A1), without a version bump or
  revision, and kept on later imports of other lore entities (A5).

## Fix, scoped narrowly (follow-up #620)

1. `src/LorEvolve.Web/src/lore/useEntryActions.ts` (`importLore`): always show an outcome message. When `imported` is
   empty, say nothing was imported and that only field values with the same name and kind are copied.
2. Same function: on `409`, an import-specific message instead of `entity.page.canon.changedElsewhere`.
3. `src/LorEvolve.Api/Features/ProjectEntities/ProjectEntityImportMapping.cs:84`: name unmatched options in `skipped`.
4. Strings in `src/LorEvolve.Web/src/i18n/en/projects/entries.ts` and the pt-PT file.

Not in the fix: copying summary or other entry properties (owner decision, open question on #620), seeding fields on
starter types, and the unversioned `CanonEntityId` change (noted here; low impact).

## Regression tests for the fix

- API, `tests/LorEvolve.Api.Tests/ProjectEntityImportTests.cs`: a lore entity with no values answers both lists empty
  and leaves the entry unchanged; a picture-only entity (field picture and profile picture) likewise, with no picture
  rows on the project entry; a partly matching multi-select imports the match and
  names the rest; a same-name different-kind field is skipped and named.
- Playwright, one focused spec: open a game entry, press `import-lore-entity`, pick in `import-lore-picker`, and check
  the message and the entry for the empty case and the matching case.

## Evidence

- Text evidence: the request and response bodies and DB rows quoted above.
- Screenshots (draft release `evidence-607-gameentity-lore-import`): `607-01-default-before.png`,
  `607-02-default-after.png`, `607-03-default-reload.png` (A1), `607-04-valid-after.png` (A2),
  `607-05-stale-message.png` (A10), `607-06-picture-only-after.png` (A7).
