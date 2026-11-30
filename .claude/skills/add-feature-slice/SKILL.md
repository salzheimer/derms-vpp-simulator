---
name: add-feature-slice
description: Add one feature to a backend module in src/Rva.Backend - its contract method or endpoint, handler, Result and error codes, HTTP mapping, as-of reads or a UnitOfWork write, DI and route wiring, unit and integration tests, and the module-contracts.md rows - from the plan's error-handling contract and test catalogue. Use when a plan part adds a read or a write to an existing module (GridTopology, or one the scaffolder created). Never invents public surface the plan does not name. Thin stub; full definition lives at .agents/skills/add-feature-slice/SKILL.md.
---

See `.agents/skills/add-feature-slice/SKILL.md` for the canonical, full definition of this skill. This file exists only so Claude Code discovers it under `.claude/skills/`; do not duplicate the steps here — read the canonical file.

Claude Code note: `dotnet build` hangs in the sandbox unless run with `-m:1 -p:UseSharedCompilation=false`, and the integration tests need Docker; run either with the sandbox disabled if it does not complete.
