# Performance and security audit, 2026-11-07: open findings

Cut from `dev` at `e08d743`. Code reads, nothing measured. Findings that were done (A1 to A3, A5 to A7, A9, A12, A14, A15,
A21 and the audit half of A17) are removed; the git history keeps them. Earlier audits: `2026-10-26-tech-debt-audit.md`
(F items), `2026-10-29-performance-audit.md` (P and W items) and `docs/security/alpha-security-assessment.md` (M, L, N
items). Status: Listed = ranked for a later pass; Owner = a decision, not a change.

## Findings

| ID | Area | File:line | Sev | Finding | Change | Status |
| --- | --- | --- | --- | --- | --- | --- |
| A4 | Observability (#70) | `Program.cs`, `appsettings.AzureProd.json:3-12` | High (PROD) | No Application Insights or OpenTelemetry, no slow-query log, no alert; logs reachable only by `az webapp log tail`. | Application Insights with its connection string as an app setting; one availability test and one alert on the 5xx rate; a `DbCommandInterceptor` logging commands over 200 ms (EF has no threshold of its own). | Listed |
| A8 | Edge | `docs/design/custom-domain-plan.md:59-60` | High (PROD) | The apex is DNS-only in Cloudflare: no WAF, no edge rate limit, no edge cache, no edge Brotli. | Orange-cloud the apex; then `ForwardLimit` 2 with Cloudflare's ranges as known networks, or read `CF-Connecting-IP`. Runbook change. | Owner |
| A10 | Query shape | `Seo/SeoEndpoints.cs:107-117`, `Publishing/PublicationRules.cs:93-97` | Medium | The sitemap filters `Entities` and `Stories` on `Visibility` with no index and a correlated universe test per row: a full scan of both tables per request once `PublicSite:AllowIndexing` is on. | A filtered index `(UniverseId, Visibility) WHERE Visibility <> 0` on both tables, additive, no rebuild. | Listed |
| A11 | Client fetching (extends P12) | `lib/api.ts:96-139`, `ideas/api.ts:69-78`, `NameLinker.tsx:30-35` | Medium | No dedup or cache layer: `listAllUniverses` walks pages one after another and is called by four screens; `NameLinker` fetches a full entry per linked name. | In-flight dedup plus a 30 s TTL for GETs inside `apiFetch`, opt-in per call; `NameLinker` reads names in one request. | Listed |
| A13 | Bundle (extends P16) | `PublicLorePage.tsx:4`, `LoreEditor.tsx:186` | Medium | The anonymous reader page loads the whole Tiptap editor (400 KB raw) to show a read-only article. | Render the stored JSON to React nodes over the schema's node types; Tiptap leaves the public chunk. | Listed |
| A16 | Authorization | `Program.cs` | Low | Routes are anonymous unless they opt in; the access-matrix test covers the universe routes, a fallback policy would cover a new route someone forgets. | `SetFallbackPolicy(RequireAuthenticatedUser)` with `AllowAnonymous()` on the listed open groups. | Listed |
| A17 | CI | `.github/workflows/ci.yml` | Medium | No CodeQL. | CodeQL weekly for C# and JavaScript. | Listed |
| A18 | Load | `tests/load/k6-smoke.js` | Medium | No load test of any kind. | A k6 smoke script: 20 virtual users for two minutes over the shell, Explore, stats and, with credentials, My universes and a lore list; p95 under 800 ms, failures under 1%. Run by hand against DEV, not in CI. | Script done; the owner runs it against DEV and records p95 here |
| A19 | Rendering | `usePanZoom.ts:192-224`, `MapViewer.tsx:253`, `IdeaBoardCanvas.tsx:244` | Low | `setView` per pointer move re-renders the whole canvas; nothing is memoised. P18 measured no long tasks at 4x CPU. | Only on a trace showing dropped frames: a ref-driven transform and memoised pins and cards. | Listed |
| A20 | Preload | `UniverseWorkspace.tsx:178-187`, `screens.ts:107-109` | Low | Every section chunk, Tiptap included, is preloaded at idle on every universe open, whatever the connection. | Skip when `navigator.connection.saveData` is set or the effective type is 2g or 3g. | Listed |
| A22 | Infra (P19) | `infra/main.bicep:25,72` | Low | The template says B1 with Always On; DEV runs F1. A redeploy of the template diverges. | SKU as a parameter; `alwaysOn` only when the SKU allows it. | Listed |
| A23 | Cold start | `LorEvolve.Api.csproj`, `Data/DatabaseSetup.cs:30`, the backfills | Low | Migrations and three backfills run before Kestrel listens; no ReadyToRun. | `PublishReadyToRun` in the deploy publish; P08's one-transaction backfill; backfills after listen (F55). | Listed |

## Still open from the earlier audits

Performance: P06 article serialised per keystroke, P07 full-text index keyed by `EntityId UNINDEXED`, P08 backfill
per row, P09 universe search in ten queries, P10 timeline count over a UNION, P11 `lower(Name)`, P12 client request
chain, P13 galleries, P16 and P17 rendering, P19 DEV tier, F06 export in memory, F07 no ImageSharp allocator cap,
F24 public story unpaged, W4 no WAL (Phase 023). Security: M-1 ImageSharp 4.x licence (#51), M-3 in-memory
allowances, M-5 session lifecycle, M-6 AI disclosure, L-1, L-3, L-5, L-6, L-7, L-9, and M-4's `script-src`.


## Next, in gain order

A3 follow-up: a one-off backfill cutting display copies for pictures uploaded before it, if the originals are large enough to matter.
A4 Application Insights and one alert; A8 Cloudflare proxy (owner); A10 visibility index;
A11 client dedup; A13 public article without Tiptap; A16 fallback policy; A17 CodeQL; A23 ReadyToRun; A22 Bicep SKU;
A20 save-data preload; A19 only after a trace.
