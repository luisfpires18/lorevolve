# Performance Audit: open findings

Measured 2026-10-29 on `dev` at `0f43927`. Closed findings (P01 to P05, P14, F58 and the workspace load chain W1 to W3) are
removed; the git history keeps them with their before and after numbers. Only open findings remain. Method, baseline and
severity: High = measured user-visible delay on a common path (over 300 ms on a cold page or over 100 ms per interaction)
or per-write or per-request work that grows with universe size; Medium = measurable but bounded or an uncommon path; Low =
payload or hygiene with no measured time cost.

| ID | Area | File:Line | Sev | Effort | Evidence | Smallest change | Status |
| --- | --- | --- | --- | --- | --- | --- | --- |
| P06 | Interaction | `src/LorEvolve.Web/src/components/LoreEditor.tsx:146` | Medium | M | Code-read: `JSON.stringify(editor.getJSON())` of the whole document on every Tiptap update, feeding P05 | Serialize on idle or on save; needs the dirty check reworked | Listed |
| P07 | Write path | `src/LorEvolve.Api/Features/Lore/EntitySearchIndex.cs:139-141`; `Data/Migrations/20260909234511_AddEntitySearchIndex.cs:27-35` | Medium | M | Code-read: FTS5 keyed by `EntityId UNINDEXED`, so `DELETE ... WHERE EntityId = ?` scans the whole index on every entry or article save; the 26 universe-search triggers share the shape | Key by rowid or a side table mapping EntityId to rowid; a migration | Listed |
| P08 | Startup | `src/LorEvolve.Api/Features/Lore/EntitySearchIndex.cs:240-256` | Medium | S | Measured: 1,928 ms for 2,000 rows, one autocommit per row | One transaction around the loop | Listed |
| P09 | Read path | `src/LorEvolve.Api/Features/Search/UniverseSearchEndpoints.cs:56-70` | Low | M | Measured: 10 queries, 11.1 ms median at 2,000 entries; the client asks at a 200 ms cadence while typing | Fewer, union-shaped queries; or a longer client debounce | Listed |
| P10 | Read path | `src/LorEvolve.Api/Features/Timeline/TimelineFeed.cs:118-137` | Low | M | Measured: 4 queries, 7.1 ms; Code-read: `COUNT` over the `UNION ALL` plus a sort per page | Persisted sort keys; count once per filter | Listed |
| P11 | Read path | `src/LorEvolve.Api/Features/Lore/EntityEndpoints.cs:227-228` | Low | S | Measured: exact search 3.8 ms; Code-read: `lower(Name)` defeats any index | `COLLATE NOCASE` index on `(UniverseId, Name)` | Listed |
| P12 | Request chain | `src/LorEvolve.Web/src/pages/UniverseWorkspace.tsx:75-103,142-148` | Medium | L | Measured: Lore card to entry, 4x CPU, 1,674 ms wall, 4 long tasks; Code-read: `/me` -> universe + chronology -> page chunk -> types -> entries in sequence; no client cache, types refetched by 6 components | Client reference-data cache; start the page chunk import with the universe fetch | Listed |
| P13 | Images | `src/LorEvolve.Web/src/components/AppearanceList.tsx:280-294`; `ProgressionView.tsx:733-746` | Low | M | Code-read: galleries draw the `original` variant at 8rem | Fitted display copy (owner question 7) | Listed |
| P15 | Deploy size | `src/LorEvolve.Web/vite.config.ts:61` | Low | S | Measured: 7.5 MB of the 13.1 MB `dist` is source maps, copied to `wwwroot` on F1's 1 GB `/home` | `sourcemap: 'hidden'` or off (owner question 5) | Listed |
| P16 | Rendering | `src/LorEvolve.Web/src/components/LoreEditor.tsx:186-206` | Low | M | Code-read: read-only article views mount a Tiptap editor | Render read-only documents as HTML | Listed |
| P17 | Rendering | `src/LorEvolve.Web/src/components/FamilyTreeView.tsx:119-278`; `UniverseTypes.tsx:123-142`; `IdeaBoardCanvas.tsx:218-222,281` | Low | M | Code-read: hover and drag re-measure the DOM per event | Measure once per gesture | Listed |
| P18 | Interaction | `src/LorEvolve.Web/src/lib/usePanZoom.ts:192-226` | Low | S | Measured: map drag max event 40 ms at 4x, no long tasks | rAF batching only if a trace shows dropped frames (QW-K) | Deferred |
| P19 | Hosting | `infra/main.bicep` | Medium | S | Code-read: DEV runs F1 without Always On while bicep says B1 + alwaysOn; cold starts are outside every number here | Owner question 3 | Listed |
| F06 | Memory | `src/LorEvolve.Api/Features/Export/UniverseBackupArchive.cs:130,147` | High | M | Cross-reference, 2026-10-26 audit: archive built in memory then `ToArray()` | As F06 | Open |
| F07 | Memory | `src/LorEvolve.Api/Features/Media/ImagePreparation.cs:130` | Medium | M | Cross-reference: no ImageSharp `MemoryAllocator` cap | As F07 | Open |
| F24 | Read path | `src/LorEvolve.Api/Features/Publishing/PublicContentEndpoints.cs:186-192` | Medium | M | Cross-reference: anonymous story GET returns every manuscript unpaged | As F24 | Open |
| F46 | Health | `src/LorEvolve.Api/Program.cs:48` | Low | S | Cross-reference: `/health` has no DB check | As F46, with the SMB flap caveat | Open |
| W4 | Database | `src/LorEvolve.Api/Data/DatabaseSetup.cs:26` | Medium | M | Cross-reference, 2026-10-25 audit: rollback journal; WAL untested off the SMB share | Phase 023 experiment; DEV stays on `delete` | Open |

## Left over from the workspace load chain pass

- `UniverseAccessMatrixTests.Every_member_lacking_a_capability_is_refused_with_403_and_nothing_changes` fails on this
  branch and on its base backend alike ("Reviewer: restore entry version: expected 403, got 404"); no server file it
  touches changed here. Not fixed in this pass.
- `entity detail` in the bench went from 5.0 ms to 46 to 72 ms with the new seed: it has its own per-field reads, not
  `LoadTypesAsync`. A candidate for the same treatment.
- The idle prefetch fetches every section's code, the rich-text editor's included, once per workspace visit until the
  service worker holds it. If that ever shows on a metered phone, prefetch only the entry page and the sidebar
  sections the author actually uses.
