# Architecture & Code Quality Audit (issue #55): open findings

Date: 2026-10-25, at `a12ea9ca` on `dev`. Findings fixed since (M1, M3, W2, W3, W6, W9), the retired web assistant item
(W5) and the state-file item (W7, the file is gone) are removed; the git history keeps the full audit with its diagram and
measurements. Only open findings remain. Security and privacy testing belong to #33.

## Findings register

#### M2. Merges reach `dev` before CI has validated them

> **Status:** process only. Left with the owner; no code change (section 7).

- **Evidence (Measured).** `gh run list` over the last 40 runs: 28 success, 11 failure. Every run
  is `Deploy DEV` on `push` to `dev`. `ci.yml` validates pull requests into `dev`, but most merges are
  local `Merge branch '…' into dev` commits that are pushed directly. Examples:
  `specs/trash-permanent-delete.spec.ts:330` failed identically on three consecutive dev pushes
  (runs 40137578174, 40180740487, 40184813329, 2026-10-24 22:12 to 2026-10-25 10:26) until
  `fb3304b fix/trash-e2e-row`. M1 is the same pattern again.
- **Impact.** `dev` is the deploy branch. A failure that is deterministic (not a flake) blocks DEV
  until someone notices, and stacked merges make the cause harder to isolate. Alpha testers would sit
  on stale builds.
- **Smallest change.** Process only: push the feature branch and open the PR (which runs `ci.yml`
  unchanged) before merging, or merge only after a green branch run. No workflow change is needed.
  This is the owner's call.
- **Regression scope.** None. **Risk.** None technical; it costs CI wait time per merge (about 20 to
  45 minutes per the job timeouts).

#### M4. The #33 dependency gate has a concrete, measured input: ImageSharp 3.1.12

> **Status:** stays with #33/#51. Not touched.

- **Evidence (Measured).** The Release build emits `NU1903` (high) for
  GHSA-j3p4-wp97-rph4, GHSA-j9gm-c75j-xc9q and GHSA-jjfr-hcj7-qf5w, and `NU1902` (moderate) for
  GHSA-gwg2-r3hj-4w44 and GHSA-wmxv-xphr-5c9g, all against `SixLabors.ImageSharp 3.1.12`.
  ImageSharp decodes untrusted uploads in `Features/Media/ImagePreparation.cs` (entry images, profile
  photos, maps, artwork, AI change media, and pictures inside restored archives). A `4.x` upgrade
  was reverted (`b7c7969 fix/revert-imagesharp-4`); #51 tracks the licensed upgrade.
- **This audit does not assess exploitability.** That belongs to #33. It is listed as must-fix
  because #33 says known high findings are not deferred without an explicit release stop.
- **Smallest change.** Decide under #51/#33: upgrade within licence terms, or document the
  mitigation and residual risk.

#### W1. Migration rollback tests depend on hand-maintained `LaterSchema` lists

> **Status:** deferred. The M1 fix edited `LaterSchema.cs` and the migration tests in parallel; converting them now would collide with that work. Draft D stands.

- **Evidence (Measured).** `tests/LorEvolve.Api.Tests/LaterSchema.cs`. Every `Before*` predicate
  concatenates up to 25 arrays (`:298-323`), and each new migration must append its objects to every
  predicate that precedes it. `LaterSchema.cs` was touched in 22 of the 59 migration-bearing merges
  (section 3). M1 is this design failing: two tests bypassed it and a later migration broke them.
- **Smallest change.** A helper that migrates a second, fresh in-memory database straight to the
  same target migration and compares `sqlite_master` (indexes, triggers, tables) between the
  rolled-back database and the fresh one. The rolled-back schema must equal the never-upgraded
  schema, whatever came later. The `LaterSchema` lists can then be deleted one test at a time.
- **Regression scope.** All `*MigrationTests` (about 40 classes). **Risk.** Low, test-only, but wide;
  convert incrementally.

#### W4. SQLite runs in rollback-journal mode; WAL has not been tested off the SMB share

> **Status:** deferred. It needs repeated full E2E runs in CI to measure, and the production journal mode is Phase 023's decision.

- **Evidence (Measured and Code-read).** `PRAGMA journal_mode` on the dev database answers `delete`.
  No code sets `journal_mode` or `busy_timeout` (`Data/DatabaseSetup.cs:26`, a plain `UseSqlite`).
  The earlier state notes recorded measured `SQLite Error 5` under parallel E2E against a long-lived database, and a
  lock that poisoned a pooled connection.
- **Constraint.** On Azure the file is on the `/home` SMB share (`appsettings.AzureDev.json:12`).
  WAL needs shared memory and is unsafe on a network file system, so WAL cannot simply be switched on
  everywhere. Production persistence is Phase 023's.
- **Smallest change.** An experiment, not a fix: an opt-in `Database:JournalMode=WAL` for local and
  CI runs only, then rerun the E2E contention measurement from `tests/LorEvolve.E2E/README.md` and compare
  `SQLite Error 5` counts. Keep DEV on `delete`.
- **Regression scope.** E2E full run in CI with the flag. **Risk.** Medium if it leaks into DEV.
  Guard it by configuration and leave it unset in `appsettings.AzureDev.json`.

#### W8. Frontend logic has almost no unit tests

> **Status:** deferred to whichever change next touches those modules, as recommended.

- **Evidence (Measured).** `package.json` `"test": "node --test devVersion.test.ts mentions.test.ts"`
  runs 2 files. Pure modules such as `lore/fieldFilters.ts`, `lore/typeTree.ts`,
  `lore/fieldSections.ts` and `lib/dates.ts` are reached only through Playwright. Typecheck, build and
  the node tests pass; lint passes with one intentional `exhaustive-deps` warning
  (`pages/LorePage.tsx:251`, documented at `:265`).
- **Smallest change.** Extend the existing zero-dependency `node --test` to the pure modules as they
  are touched. No new runner.
- **Risk.** None.

### 2.3 Larger post-alpha work (owner decision each; none recommended before alpha)

| # | Topic | Evidence | Recommendation |
| --- | --- | --- | --- |
| P1 | Endpoint classes double as application services | `EntityTypeEndpoints.cs` 1,845 lines, `EntityEndpoints.cs` 1,632; AiChanges calls `internal static *CoreAsync` on 15+ endpoint classes (`AiChangeCommit.cs:344-702`) | Works and is reused, not duplicated. Only when a file is next heavily edited, move its `*CoreAsync` methods into a sibling `<Feature>Operations` static class. No interface layer, no rewrite |
| P2 | Each feature table adds export, validation and restore code | 37/59 migration merges touched Export, 24/59 Restore; `BackupValidation.cs` 2,717 lines; format v35 | Accept for alpha (M3 makes it safe). Post-alpha, consider per-feature backup sections only if the format keeps churning |
| P3 | Each new AI resource needs a table-rebuild migration | `CK_AiChangeOperations_Resource` CHECK on an enum: 4 rebuild migrations in 3 days (`WidenAiChangeResources`, `AddSchemaProposals`, `AddDefinitionProposals`, `AddProgressionProposals`), each with a lossy `Down` that deletes proposals (`20261025205123_AddProgressionProposals.cs:27-28`). The rollbacks are walked by `AiChangeMigrationTests.cs:196-230` | Keep while resources are stable. If more are planned, drop the CHECK and rely on the enum parse already done in staging |
| P4 | Unpaged lists | `StoryEndpoints.cs:71`, `MapEndpoints.cs:141,174,257`, `RelationshipEndpoints.cs:592,712` read everything; lore, ideas, canon, admin and AI changes page | Fine at measured sizes (max 45 entries per universe). Revisit with W3's large-universe fixture |
| P5 | Single-process state | SQLite single writer; Data Protection keys on `/home` (ADR 0018) | A blocker for scale-out only. Phase 023 |
| P6 | Persistence (PostgreSQL), FTS rewrite | ADR 0016/0018 | Out of #55 scope by its own terms |

### 2.4 Hand-offs to #33 (not assessed here)

- ImageSharp advisories (M4).
- Production source maps are deployed: `vite.config.ts:61` has `sourcemap: true`, and
  `deploy-dev.yml:70-74` copies all of `dist/` (including `.map`) into `wwwroot`. Decide whether DEV
  and alpha should serve them.
- MCP cost and abuse limits.
- Coverage of routes outside `/api/universes/{id}`: the access-matrix inventory
  (`UniverseAccessMatrixTests.cs:430`) only enumerates that prefix. `/api/ai-changes`, `/api/ideas`,
  `/api/admin`, `/api/backups` and MCP rely on their own tests.

