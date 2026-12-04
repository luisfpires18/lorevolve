# CLAUDE.md - traffic controller

## Where things live

| Need | Go to |
| --- | --- |
| A file or a responsibility | `SYSTEMS.md` |
| An architecture decision | `docs/architecture/decisions/README.md` |
| Git workflow and branch naming | `docs/architecture/branching.md` |
| Graphify, RTK and MCP server usage | `.claude/CLAUDE.md` |
| How to run a phase | `.claude/skills/phase-workflow/SKILL.md` |
| Backend conventions | `.claude/skills/aspnet-core-guidance/SKILL.md` |
| Any UI change | `docs/design/ui-components.md` |

## Every session

1. Use only the skills listed under "Skills" below.
2. Load only context relevant to the current task. Nothing else.
3. Prefer targeted reads over repository-wide scanning.
4. Keep context files concise. Trim instead of appending.
5. Use caveman-style concise output.

## Issues

When given an issue, read the acceptance criteria and verification commands first, and don't finish
until every box passes. Report a box you could not check as unchecked, with the reason.

## Git safety

Merging into `dev` deploys DEV; that is intended, because the owner tests on DEV.

Never, without an explicit request from the owner:

- merge `dev` into `master` or deploy PROD
- merge into `demo`
- force-push
- delete a branch other than a merged task branch
- change a remote

Never work directly on `master` or `main`. Work on `<type>/<short-kebab-description>` branches;
commit subjects start with `[FEAT]`, `[FIX]`, `[CONFIG]`, `[DOCS]` or `[TEST]`.
`docs/architecture/branching.md` is authoritative for the full convention, including `demo`.

## Hard boundaries

- Modular monolith. No generic Repository/Service layers over EF Core.
- Backend is feature-oriented: `src/LorEvolve.Api/Features/<Feature>/`.
- No secrets in committed configuration.
- Reuse UI, always. Never write new design or UI code when an existing component can do the job: reuse it, or
  extend it with a prop. Create a new component only when nothing existing can reasonably be adapted, and make it
  reusable from the start. The catalogue is `docs/design/ui-components.md`.

## Project

LorEvolve: ASP.NET Core modular monolith (`src/LorEvolve.Api`, EF Core) with a web frontend. Azure hosting; Cloudflare R2 for media.
Repository: https://github.com/luisfpires18/lorevolve (public).
Branches: `dev` is the default and integration branch, `master` is production, `demo` is the demo page. Convention in `docs/architecture/branching.md`.
Roadmap: GitHub Milestones, tasks are Issues in them. Overview: [#35](https://github.com/luisfpires18/lorevolve/issues/35). Task Issue titles: `[LOREX-NNN] <outcome>`.

## Skills

Only these:

- Core, always on: `ponytail` (mandatory), `caveman`, `context-mode`, `humanizer`, `code-audit`, `tech-debt-audit`.
- Frontend: `taste-skill` and `impeccable` (mandatory for UI work), `frontend-design`, `web-design-guidelines`.
- Project skills in `.claude/skills/`: `phase-workflow`, `aspnet-core-guidance`, `graphify` (see `.claude/CLAUDE.md`).
- `playwright` / `playwright-cli`: browser and e2e checks. `security-guidance`: security review.
- MCP servers in `.mcp.json` (`microsoft-learn`, `context7`, `openai-docs`, `chrome-devtools`) and Azure.

`.claude/settings.json` (web preset merged in) turns off the game-engine plugins here.

## Commands and tests

Pre-push gate: `.ai/checks.sh` (run by `scripts/gate.py`).

- Locally: narrowest relevant tests during the work; near the end, the API test classes of every touched area (`dotnet test --filter`) and focused plus neighbouring Playwright specs. A change to shared code (the DbContext, auth, startup, migrations) widens the filter to the classes that use it.
- Never the whole API test project or the whole Playwright suite locally. CI (`ci.yml`) runs both, sharded, on every PR.
- A Release build where the change compiles, and a pending-migration check when the schema may be affected.
- Typecheck and lint.
