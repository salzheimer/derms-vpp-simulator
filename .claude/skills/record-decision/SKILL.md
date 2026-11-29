---
name: record-decision
description: Record a human's keep or change decision on one or more review items (X, Y, Z rows in a plan's review-items table) - the Decision cell with who and when, the plan sections and docs the decision affects, and a pull request that links back. Use when a human gives a decision on a review item (for example "keep X1, S. A."). Never decides an item itself. Thin stub; full definition lives at .agents/skills/record-decision/SKILL.md.
---

See `.agents/skills/record-decision/SKILL.md` for the canonical, full definition of this skill. This file exists only so Claude Code discovers it under `.claude/skills/`; do not duplicate the procedure here — read the canonical file.

Claude Code note: `git worktree add` and `git worktree remove` (the dry run) fail in the sandbox, because `.git/worktrees` is read-only there; run them with the sandbox disabled.
