---
name: schema-change
description: Make one PostgreSQL schema change in infrastructure/postgres, in order - the pgTAP test first, the DDL, comments with facts tags, versioning or append-only triggers, the init script's self-check lists, data-model.md, and run_tests.sh. Use when adding or changing a table, column, constraint, trigger, function, or seed row. Never weakens the lint or a test. Thin stub; full definition lives at .agents/skills/schema-change/SKILL.md.
---

See `.agents/skills/schema-change/SKILL.md` for the canonical, full definition of this skill. This file exists only so Claude Code discovers it under `.claude/skills/`; do not duplicate the procedure here — read the canonical file.

Claude Code note: `run_tests.sh` needs Docker, which the sandbox blocks; run it with the sandbox disabled.
