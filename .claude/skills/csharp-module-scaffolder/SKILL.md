---
name: csharp-module-scaffolder
description: Scaffold a backend module (Rva.Modules.<Area> and Rva.Modules.<Area>.Contracts) in src/Rva.Backend with the infrastructure GridTopology has - options, error codes, DbContext, UnitOfWork and change context, error classifier, readiness check, outbox, HTTP mapping - its schema and outbox table, both test projects, and the host, solution, and architecture-test wiring. Also fills in an existing skeleton module (Simulation, Telemetry). Adds no features. Thin stub; full definition lives at .agents/skills/csharp-module-scaffolder/SKILL.md.
---

See `.agents/skills/csharp-module-scaffolder/SKILL.md` for the canonical, full definition of this skill. This file exists only so Claude Code discovers it under `.claude/skills/`; do not duplicate the steps here — read the canonical file.

Claude Code note: `dotnet build` hangs in the sandbox unless run with `-m:1 -p:UseSharedCompilation=false`, and `run_tests.sh` needs Docker; run either with the sandbox disabled if it does not complete.
