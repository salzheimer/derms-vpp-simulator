---
name: decision-brief
description: Prepare one brief for a human to decide the open review items that hold a part - every undecided item in the review-items tables of the parts it depends on, plus reviewer findings that never reached a table (added as open rows), each with the question, options, a recommendation and its reason, and the parts it blocks. Use when a human asks what blocks a part, or asks for a brief before deciding (for example "brief me on p1-s01e"). Never decides an item and never changes a Decision cell.
---

# decision-brief

The decision gate (`.ai/rules/agent-workflow.md`, "Review items") holds a part while any review item of a part it depends on is undecided. This skill gathers those items into one brief, so the human can decide them in one sitting. It applies the rules for review items and does not repeat or override them. The human's answers are recorded afterwards with the `record-decision` skill (`.agents/skills/record-decision/SKILL.md`).

**It prepares; a human decides.** It never writes a decision, never changes a `Decision` cell, never marks an item `information` or non-blocking, and never starts the part. A recommendation in the brief is not a decision, and the brief says so.

This skill works on today's Markdown plans. `sf-10` (`.ai/plans/SOFTWARE_FACTORY_PLAN.md`) moves it to GitHub Issues.

## Commands

| Purpose | Command |
|---|---|
| The undecided items holding a part, with their rows and what each blocks | `.agents/skills/decision-brief/scripts/open-items.py <part-id>` (`--json` for the same as data) |
| The gate's own view of the part | `.agents/skills/run-step/scripts/preflight.py <part-id>` |
| Checks for the change | `.agents/skills/verify/scripts/select-checks.py --worktree` |

`open-items.py` reads the plans through `preflight.py`, so it counts as undecided exactly what the gate does. Do not write a second parser for the tables.

## 1. The request

A human names the part (for example `p1-s01e`). If it has no single row in a Parts table, `open-items.py` says so; stop and ask.

## 2. Collect the recorded items

Run `open-items.py <part-id>`. Every item it lists goes in the brief, including one recorded only for information (the human still marks it `information`) and one in a table with no `Decision` column (the gate counts it as undecided; `record-decision` adds the column).

## 3. Find the findings no table records

Reviewers and authors raise points that never reach a review-items table, and the gate cannot see those. For each part the target depends on, read:

* the reviewer's reports on its pull requests: review comments, and replayed reports under `.agents/evals/results/reviewer-pr<n>/`;
* its pull request descriptions: "Review items", "Risks and follow-up", and any deviations section;
* plan text that lists findings awaiting a table (for example `.ai/plans/AI_HARNESS_PLAN.md`, section 7, item 1). Take such a list whole, even the findings that belong to a part the target does not depend on: the list is the record that they are waiting.

A finding belongs in a table when it is a review item (`agent-workflow.md`): a departure from the plan, an open choice the plan and the tests left to the agent, or an addition to the public surface. Check the plan, the code, and the tests for each one before adding it: a finding the plan already covers, or one a later change made moot, is not added; say so in the brief's notes.

Add each remaining finding as a new row, with `open` in its `Decision` cell, in the review-items table of the part that raised it:

* the next ID in that table's sequence (after X13 comes X14);
* the table's own columns, written as the earlier rows are: what the plan said (or "Not specified"), what was built, and why, from the code and the finding, not from memory;
* the source of the finding in the row (the pull request and report), so the human can check it.

Commit the rows as `<part-id>: review items from reviewer findings`, where `<part-id>` is the part whose table gained rows. New rows can hold more parts than the target; the brief lists what each one blocks.

## 4. Write the brief

One Markdown document, for the human who decides. Start with:

* the part, what it depends on, and how many items hold it (recorded, and added in step 3);
* how to answer: one line per item, as `record-decision` expects (`keep X1`, `change X4: <follow-up>`, `X13 information`, `X9 open (non-blocking)`), with who decides;
* a summary table: item, the question in a few words, the recommendation, and the parts it blocks.

Then one section per item, grouped by theme (contract shape, errors, reads, tests, ...) rather than by ID:

* **Question:** what the human is deciding, in one or two sentences, without the row's shorthand.
* **Options:** at least *keep as built* and one concrete *change*, each with its cost: what a change touches (contract, tests, docs, a later part) and which part would carry it.
* **Recommendation:** one option and its reason, citing a source: a rule, a decision ID, a test, the code, or a standard. Where the evidence is thin, say so and name who could settle it; never present a guess as settled.
* **Blocks:** the parts from `open-items.py`.

Rows added in step 3 that do not hold the target go in a last group, "Also added, holding other parts", in the same form, so they are decided while the evidence is fresh.

End with notes: findings checked and not added (step 3), and anything the human should know that is not an item.

## 5. Deliver it

Write the brief to `$TMPDIR/decision-brief-<part-id>.md` and give it to the human in the session. When step 3 added rows, open a pull request with them on `step/<part-id>-review-items` from the latest `main`, with the brief as its description, so the human reads it where they review the new rows. Then stop. Do not record a decision, even one the human gives in reply; that is `record-decision`'s job, run on the human's request.

## 6. Check

* `open-items.py <part-id>` lists every item the brief covers, and the brief covers every item it lists.
* The diff, if any, adds rows only: no existing cell changed, and every new `Decision` cell is `open`.
* `select-checks.py --worktree`: the reference check passes.
