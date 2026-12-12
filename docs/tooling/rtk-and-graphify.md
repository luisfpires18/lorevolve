# RTK and Graphify

The permission rules for RTK stay in `CLAUDE.md` (Tooling).

## RTK

- The `PreToolUse` hook `.claude/hooks/rtk-safe-hook.ps1` prefixes simple Bash commands with `rtk ` to compress output. Compound commands run unfiltered.
- Binary: `%USERPROFILE%\.local\bin\rtk.exe`.
- Full output: `rtk proxy <command>`.

## Graphify

Optional and manual: `python -m graphify <command>`. Output goes to `graphify-out/` (gitignored). Usage: `.claude/skills/graphify/SKILL.md`.
