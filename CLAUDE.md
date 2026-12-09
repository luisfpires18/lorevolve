# LorEvolve

Worldbuilding app. Modular monolith: ASP.NET Core API (`src/LorEvolve.Api`, EF Core, SQLite) and a React/TypeScript (Vite) client (`src/LorEvolve.Web`). Azure App Service hosting; Cloudflare R2 for media.
Repository: https://github.com/luisfpires18/lorevolve (public).
Stack: .NET 10 (`net10.0`), Node 22, React 19, Vite 8, Playwright for e2e.
Branches: `dev` is the default and integration branch, `master` is production, `demo` is the demo page (`site/alpha`).
Roadmap: GitHub Milestones, with tasks as Issues inside them. Task Issue titles: `[LOREX-NNN] <outcome>`.

## Git and production safety
Merging into `dev` deploys DEV (`deploy-dev.yml`); that is intended, because the owner tests on DEV.
PROD deploys by hand only: Actions > Deploy PROD (`deploy-prod.yml`), from `master`. PROD holds the only copy of alpha users' work.

Never, without an explicit request from the owner:
- merge `dev` into `master`, deploy PROD, or touch GitHub Actions
- merge into `demo` (demo-only work goes to `demo`, never to `dev` or `master`)
- force-push
- delete a branch other than a merged task branch
- change a remote

`gh` is signed in as the owner with full access. Use it only for what the task needs.
Never work directly on `master`. Branches are `<type>/<short-kebab-description>`.
Commit subjects start with `[FEAT]`, `[FIX]`, `[CONFIG]`, `[DOCS]` or `[TEST]`. No em or en dashes.
Full convention: `docs/architecture/branching.md`.

## Hard boundaries
- Modular monolith. No generic Repository/Service layers over EF Core.
- Backend is feature-oriented: `src/LorEvolve.Api/Features/<Feature>/`.
- No secrets in committed configuration, including `.mcp.json`.
- Reuse UI, always. Reuse an existing component or extend it with a prop. Create a new one only when nothing can be adapted, and make it reusable. Catalogue: `docs/design/ui-components.md`.

## Commands and tests
```bash
# Run locally (Windows)
Start-LorEvolve.cmd
Stop-LorEvolve.cmd

# Project checks: Debug build, pending-migration check, web typecheck, lint, format, unit tests, line limit
.ai/checks.sh
```
- Not in `.ai/checks.sh`: `tests/LorEvolve.Api.Tests`, Playwright (`tests/LorEvolve.E2E`), the Release build.
- Never run the whole API test project or the whole Playwright suite locally. CI (`ci.yml`) runs both, sharded, on every PR.
- Locally: the API test classes of every touched area (`dotnet test --filter`) and the focused plus neighbouring Playwright specs. A change to shared code (the DbContext, auth, startup, migrations) widens the filter to the classes that use it.
- Playwright writes to the developer's own database unless `LOREVOLVE_E2E_DB` is set. See `tests/LorEvolve.E2E/README.md`.
- Schema change: `dotnet ef migrations has-pending-model-changes --project src/LorEvolve.Api --configuration Debug --no-build` must pass; add the migration if one is owed.

## Tooling
- RTK: the `PreToolUse` hook `.claude/hooks/rtk-safe-hook.ps1` prefixes simple Bash commands with `rtk ` to compress output; compound commands run unfiltered. Binary: `%USERPROFILE%\.local\bin\rtk.exe`. Full output: `rtk proxy <command>`.
- RTK never decides permissions. Never wire `rtk hook claude` in directly and never add a blanket `Bash(rtk *)` allow rule.
- Use `Read`, `Grep` and `Glob` for repository work, not `rtk read`, `rtk grep` or `rtk find`.
- Graphify is optional and manual: `python -m graphify <command>`, output in `graphify-out/` (gitignored). Usage: `.claude/skills/graphify/SKILL.md`.
- MCP servers are in `.mcp.json`; setup in `docs/tooling/claude-code-mcp.md`. Check a docs server before guessing an API that may have moved. Never put universe content, keys or personal data in a docs query.

## Where things live
| Need | Go to |
| --- | --- |
| A file or a responsibility | `SYSTEMS.md` |
| An architecture decision | `docs/architecture/decisions/README.md` |
| Backend conventions | `.claude/skills/aspnet-core-guidance/SKILL.md` |
| Any UI change | `docs/design/ui-components.md` |
| Deployment (DEV, PROD, R2) | `docs/deployment/` |
| Backups and restore | `docs/recovery/` |
