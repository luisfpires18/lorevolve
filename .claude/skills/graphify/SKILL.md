---
name: graphify
description: "Manual knowledge-graph tool for the codebase. Use only when the owner asks to build or query a graph; it is not run automatically."
---

# graphify

Optional and manual. Never run it unless asked.

Run from the repo root:

```bash
python -m graphify update .      # rebuild the graph (AST only)
python -m graphify query "<question>"
python -m graphify --help        # all commands
```

- Output goes to `graphify-out/` (gitignored). Do not commit it.
- If `graphify-out/` is missing, the graph has not been built; build it only on request.
- The full manual is in the graphify package docs (`python -m graphify --help`, or the package README).
