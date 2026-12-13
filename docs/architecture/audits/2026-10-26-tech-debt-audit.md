# Tech Debt Audit: open findings

Generated 2026-10-26 on `dev` at `8295bab`. Fixed findings are removed (git history keeps them); only open findings,
the open questions and the two items the quick-win pass skipped remain. F08 and F11 belonged to the retired web assistant
and F56 to a file that no longer exists. Findings known to overlap `2026-10-25-architecture-audit.md` say so (`known #55 Px`).

## Findings

| ID | Category | File:Line | Sev | Eff | Description | Recommendation |
|---|---|---|---|---|---|---|
| F01 | Contract | `Restore/BackupRestoreLimits.cs:23,35`; `Storage/StorageQuota.cs:19` | High | M | Quota allows 1 GiB pictures; restore caps upload 512 MB, 1 GB uncompressed, 5,000 pictures (appearance + map pictures count, unbounded). Export checks nothing. `universe-recovery.md:82` admits size only. | Share constants; export warns/refuses past restore limits, or raise restore limits to match quota. |
| F05 | Security | `src/LorEvolve.Web/src/aiChanges/api.ts:223` (pattern in `lore/api.ts:315`, `stories/api.ts:46`, 16 `base()` builders) | High | M | Verified: RR7 `matchPath` re-decodes `%2F` to `/` in params (`react-router chunk:802`). `/ai-changes/..%2F..%2Fx` sends a same-origin cookie request to another `/api` route; a mutation needs a victim click. Server authz still applies. | One `universePath(id, ...segs)` in `lib/` that `encodeURIComponent`s, or GUID-check params. |
| F06 | Perf/DoS | `Export/UniverseBackupArchive.cs:130,147`; `Export/ReadableExport.cs:50,68` | High | M | Archive built in MemoryStream then `ToArray()`: ~2 GB peak for 1 GiB universe; >2 GB throws 500. No export concurrency cap on single instance. | Keep in-memory per ADR 0014 but drop `ToArray` (or temp FileStream); per-process semaphore on export/validate. |
| F07 | Perf/DoS | `Media/ImagePreparation.cs:130`; `Restore/BackupValidation.cs:199,277,347` | Medium | M | No ImageSharp `MemoryAllocator` cap; 24 MP decodes ×4 parallel ×16 staged requests = several GB. | `MemoryAllocator.Create(new() { AllocationLimitMegabytes = … })`; global restore-validation semaphore. |
| F10 | Contract | 325 hand-written types, 43 enum mirrors in `src/*/types.ts`, `api.ts` | Medium | M | No codegen, no contract test, though API serves OpenAPI (`Program.cs:45,87`). F09 slipped through. | API-side snapshot test of enum names/values, or `openapi-typescript` for enums only. |
| F12 | Consistency/Test | e.g. `Universes/InvitationEndpoints.cs:141` vs `:159`; `Restore/UniverseRestore.cs:280`; `Export/UniverseExportEndpoints.cs:108` | Medium | M | ~97 `DateTime.UtcNow` vs 53 `TimeProvider` sites. Invitation accept checks expiry with clock, stamps membership with UtcNow. Timestamps untestable. | Move to injected `TimeProvider` feature by feature; then BannedApiAnalyzers on `DateTime.UtcNow`. |
| F13 | Consistency | `Comments/CommentEndpoints.cs:315`; `Ideas/IdeaEndpoints.cs:579`; `Trash/TrashEndpoints.cs:322` (23 `SpecifyKind`) | Medium | M | No UTC value converter; each handler re-applies Kind; `Utc()` helpers disagree (some convert Local). | One `ConfigureConventions` DateTime converter in `LorEvolveDbContext`; delete helpers. |
| F15 | Duplication | `Lore/EntityImageEndpoints.cs:126-408`; `Profile/ProfileImageEndpoints.cs:196-247`; `Progression/AppearanceImageEndpoints.cs:154-195`; `Maps/MapEndpoints.cs:399,1004`; `Publishing/UniverseArtworkEndpoints.cs:514` | Medium | M | Upload pipeline (buffer, prepare, hold, put, catch, sweep, consume) copied 5×; a hold/sweep-order fix needs 5 edits. | One helper beside `MediaObjectWrites`; per-feature keys/row update as delegates. |
| F16 | Duplication | `Restore/BackupValidation.cs:133,191,266,340` | Medium | M | 4 near-identical picture checks (read, decode, catch-all, type/size). | One `CheckPictureAsync(path, expected, prepare)`. |
| F17 | Duplication | `Restore/UniverseRestore.cs:316,415,470,580` | Medium | M | 4 near-identical store routines; only one parallel. | One helper taking a key factory. |
| F18 | Test debt | `tests/LorEvolve.E2E/specs/account-usage.spec.ts:16-30` (pattern) | Medium | M | `signUp` copied in 72 specs, `unique()` 88, `scrollsSideways` 20; `specs/support/` exists. All sign up through UI. | Move to `support/account.ts`; API sign-up + `storageState` for non-auth specs. |
| F19 | Backup safety | `tests/LorEvolve.Api.Tests/BackupInventoryTests.cs:1-60` | Medium | M | Inventory catches new tables, not new columns. Round-trip compares export with export-of-restore, so a column the builder never reads passes. Silent backup loss. Extends #55 M3. | Column-level inventory: each `db.Model` property carried / derived / excluded. |
| F22 | Correctness risk | `Chronology/ChronologyCalendarEndpoints.cs:201,214,359,372,491,600-690`; `ChronologyEndpoints.cs:216,313` | Medium | M | Tables carrying a month/era listed in ~7 places; a missed site undercounts usage or orphans refs. | One queryable union of month/era references per universe. |
| F23 | DoS/Cost | `Mcp/LorEvolveMcpImageTools.cs:336`; `Mcp/McpSetup.cs:240-246,308` | Medium | M | Only client registration is rate limited; tool calls unlimited, each picture preview re-decodes up to 24 MP. | Per-connection fixed-window limiter on `/mcp/*`; cache previews or store derivative. |
| F24 | DoS | `Publishing/PublicContentEndpoints.cs:186-192` | Medium | M | Anonymous story GET returns every scene manuscript, unpaged, uncached; public groups have no rate limit. | Page per part; output cache or rate limit on public groups. |
| F25 | Architecture | `Lore/EntityTypeEndpoints.cs` (1927 LOC), `Lore/EntityEndpoints.cs` (1649), `Maps/MapEndpoints.cs` (1091); cross-feature `*Endpoints` calls at `Universes/UniverseEndpoints.cs:373`, `Trash/TrashEndpoints.cs:59` | Medium | L | God files; HTTP handlers double as domain API across 10+ call sites. **known #55 P1.** | As #55 P1: move rules into `<Feature>Operations` statics when next heavily edited. |
| F26 | Architecture | `AiChanges/AiChangeChecks.cs` (1406), `AiChangeCommit.cs:324-604`, `AiChangeViews.cs` (886) | Medium | L | 280-line resource switch; a new resource touches ~8 sites. | Partial file per resource (stage/check/snapshot/commit), thin dispatcher. |
| F27 | Architecture | Backup touchpoints: `UniverseBackup.cs`, `UniverseBackupBuilder.cs`, `BackupArchiveReader.cs:23`, `BackupNormalization.cs:73-130`, `UniverseRestore.cs:74`, `BackupValidation.cs:412`, `ReadableExport.cs` | Medium | L | Maps (format 34) touched 13 prod files in 33 hunks. **known #55 P2.** | Checklist beside `BackupFormatSupport`; keep CountRecords/KnownIds beside their record. |
| F30 | Web arch | `src/LorEvolve.Web/src/pages/EntityPage.tsx:201-1482` | Medium | L | `EntityScreen` 1,280-line function, 24 `useState`, 6 effects. | Extract `useEntryDetail`, `useEntryEditor`, `EntryFacts` when next touched. |
| F31 | Web arch | `src/LorEvolve.Web/src/pages/UniverseTrash.tsx:208-913` | Medium | M | ~700-line component with 3 parallel confirm state machines. | One `confirming: {kind, item}` union. |
| F32 | Consistency | `src/LorEvolve.Web/src/lib/useUsageLoad.ts:11` vs 78 hand-written load effects (`LorePage.tsx:61`, `MapsPage.tsx:14`, `CanonPage.tsx:29`) | Medium | M | Generic load hook exists, named for Profile; `AdminWorkspace.tsx:40` defines a second `Load<T>`. | Rename to `useLoad<T>`; adopt as screens are touched. |
| F33 | Consistency | `pages/UniverseTrash.tsx:914,1001,1077`; `UniverseSettings.tsx:331,417`; `UniversePublish.tsx:343,437` | Medium | M | ADR 0049 says confirmations go through `confirmAction`; these use bespoke in-row panels not listed as exceptions. | Migrate, or record as exceptions in ADR 0049. |
| F34 | CSS | `src/LorEvolve.Web/src/styles.css:1-18404` | Medium | M | 400 KB render-blocking single file, #1 churn (136 commits/6 mo), conflict magnet; 106 section headers already mark split points. Specificity is fine (1 `!important`). | Pure-move split into `styles/*.css` behind `@import` chain in current order. |
| F35 | CSS | `styles.css:80-87` scale vs 588 raw spacing, 194 raw font-size | Medium | M | ~40% bypass tokens; header (`:11-13`) says migration "Tasks 003-007" - stalled. | stylelint `declaration-strict-value` in warn mode; fix on touch. |
| F36 | CSS | `styles.css` media queries | Medium | S | 30 distinct breakpoints, `640px`×38 beside `40rem`×5 (same width), near-dupes 860/900/1023px. | 4-5 named breakpoints documented in tokens file. |
| F39 | Build | `Directory.Build.props:10-11` | Medium | M | Analyzers + `EnforceCodeStyleInBuild` on but advisory (CA1859 ×25, CA1861 ×12, CA1822 ×12). | Fix ~49, then `TreatWarningsAsErrors` (CI-only if needed). |
| F40 | CI | `ci.yml:55-73` | Medium | S | Web gets typecheck/lint/format gates; C# gets none. | `dotnet format --verify-no-changes LorEvolve.slnx` in shard 1. |
| F41 | Test debt | `tests/LorEvolve.Api.Tests/LaterSchema.cs:8-345` | Medium | M | Hand list per migration, 31 commits; already shaping schema design. **known #55 Draft D.** | Derive from `sqlite_master` of fresh vs rolled-back DB. |
| F42 | Test debt | `src/LorEvolve.Web/package.json:14` | Medium | M | 2 `node --test` files for ~61k LOC; pure `lib/` logic (`localDrafts.ts`, `leaveGuard.ts`, `editConflict.ts`, `dates.ts`) E2E-only. | Add `node --test` files beside pure `lib/` modules; no new dep. |
| F43 | Dependencies | `src/LorEvolve.Web/package.json` (dev) | Low | S | vite 8.2.2 (2 High: launch-editor, custom middleware) and source-map-js. Dev-server only. | `npm audit fix` -> vite 8.3.5. |
| F44 | Dependencies | `Directory.Packages.props:57` | Low | M | xunit 2.9.3 flagged legacy (-> xunit.v3); coverlet referenced but CI never collects coverage. | Plan v3 move; collect coverage or drop coverlet. |
| F45 | Observability | `Auth/AuthEndpoints.cs:189-226`; `Universes/CollaboratorEndpoints.cs` (no logger) | Low | S | Lockout, blocked sign-in, invite-only refusal, role change/removal unlogged; password spraying (#33 M-2) invisible. | `[LoggerMessage]` with user id only. |
| F46 | Observability | `Program.cs:48`; `Health/HealthEndpoints.cs:11` | Low | S | `AddHealthChecks()` with no checks: `/health` green with a broken DB. | `AddDbContextCheck<LorEvolveDbContext>()`. |
| F47 | Error handling | `Data/LorEvolveDatabaseInitializer.cs:46` | Low | S | `_ready ??= MigrateAsync(token)` caches a faulted/cancelled task for process lifetime. | Use `CancellationToken.None`/host token, or clear on fault. |
| F48 | Error handling | `Restore/BackupValidation.cs:155,218,293,363` | Low | S | Catch-all maps OOM/decoder bugs to "image could not be read", unlogged. | Log Warning; exclude OOM. |
| F49 | Security hygiene | `Maps/MapEndpoints.cs:75-79` | Low | S | Multipart POST + `DisableAntiforgery`; sibling uploads use PUT as second CSRF defence. | PUT, or record exception in #33. |
| F50 | Config | `Auth/AuthEndpoints.cs:57`; `Auth/DataProtectionSetup.cs:35`; `Program.cs:64` | Low | S | Config read 3 ways; no startup validation. | Options records + `ValidateOnStart` for Registration, PlatformAdmin, Cors. |
| F52 | Config | `.git/info/exclude:20-22` | Low | S | `review-artifacts/`, `worktrees/`, `ui-polish-references/` ignored only locally; fresh clone could commit a 280 MB log. | Move to `.gitignore`. |
| F53 | Infra | `infra/main.bicep:31`; `appsettings.json:10` | Low | S | `AllowedHosts=*`; SCM/FTP basic publishing creds not disabled despite OIDC deploy. | Hostname allow-list; `basicPublishingCredentialsPolicies` off. |
| F54 | Metric | `Admin/AdminEndpoints.cs:59-60` | Low | S | Admin "stored pictures" omits `UniverseMaps`; lower than sum of account usage. | Add maps sum; update ADR 0059 table. |
| F55 | Dead code | `universes/access.ts:103-111` (8 `can*`), `aiChanges/api.ts:197-203` (7 codes), `lib/dates.ts:45,50`, `Publishing/PublicAuthorBackfill.cs:30-50`, `Universes/InvitationEndpoints.cs:123,190` | Low | S | Zero-importer exports; one-off backfill blocks every startup; unused param/delegate. | Delete (backfill once all envs ran it). |
| F57 | Docs | `SYSTEMS.md:260,367,584-590`; `src/LorEvolve.Web/README.md:6-10`; `Restore/BackupArchiveReader.cs:11`; `.claude/skills/aspnet-core-guidance/SKILL.md:36` | Low | S | Stale: "eight tools" (12), export row lacks readable export, 25 specs + 7 API files unindexed, web README says editor not built, "versions 1 to 18" (35), "migrates in Development only" (all envs). | Fix rows; optional CI check for unindexed specs/features. |
| F58 | Bundle | `src/LorEvolve.Web/src/pages/ExplorePage.tsx:6,115` | Low | S | 2.37 MB PNG `<picture>` fallback ships and is SW-allow-listed. | ~200 KB JPEG or drop. |
| F59 | Lint | `src/LorEvolve.Web/.oxlintrc.json:3-7` | Low | S | jsx-a11y plugin off; nothing guards a11y regressions. | Enable recommended; disable dialog-backdrop rule with reason. |
| F60 | Test debt | `tests/LorEvolve.E2E/specs/universe-search.spec.ts:614` + 10 `waitForTimeout`; `McpClientInteropTests.cs:182-186` | Low | S | Fixed sleeps (worst 1.8 s) and real 5 s wall-clock waits; `retries: 2` hides flakes (`playwright.config.ts:47`). | `expect.poll`/request counters; TimeProvider for MCP timeout; report flaky count. |

## Open questions for the maintainer

1. F01: raise restore limits to match quota (and admin-raised quotas), or have export refuse?
2. F06/F07: acceptable to run one heavy archive job (export/validate/restore) at a time on the single instance?
3. F12: is `TimeProvider` meant to cover every timestamp, or only expiry/quota logic?
4. F23: rate limit `/mcp/*` per connection before more alpha testers connect?
5. F24: will public story pages stay one response with all scenes, or is paging planned?
6. F33: are the in-row Trash/Settings/Publish confirmations exceptions to ADR 0049, or missed?
7. F34: pure-move split of `styles.css` acceptable now, given parallel sessions edit it?
8. F39: is `TreatWarningsAsErrors` off by choice? No ADR says so.
9. CI: does branch protection require "CI"? `paths-ignore` (`ci.yml:12-16`) means docs-only PRs never report it.
10. CI: does the GitHub `dev` environment have required reviewers, or does every push deploy unattended?
11. F04: after an App Service deploy, do previous `/assets` chunks survive in `wwwroot`? Decides how urgent F04 is.
12. F55: has every environment run `PublicAuthorBackfill`?

## Skipped in the quick-win pass

- F36: skipped. `640px` and `40rem` match only at default font size, so unifying them changes layout for users with a larger font. It needs a visual pass.
- F40: deferred. `dotnet format --verify-no-changes` still reports 416 whitespace issues and 10 style issues in 9 files, mostly `AiChangeViews.cs` (225) and `EntityEndpoints.cs` (108). Reformat them in a quiet window, then add the CI gate.
