# Agent evals

Evals check that the agent definitions in `.agents/agents/` still do their job. Each one replays a merged step as a fixture, runs one agent on it headless, scores what the agent did, and records the result with the definition's version. When you change an agent definition, run its evals and compare the result with the last recorded one.

The evals are in `.agents/evals/evals.json`, and the runner and scorers are in `.agents/evals/evals.py`. The planted defects are in `.agents/evals/patches/`, and the recorded results go in `.agents/evals/results/`.

## The evals

| Eval | Agent | Fixture | Passes when |
|---|---|---|---|
| `test-author-p1-s01c` | test author | The commit before `p1-s01c`'s code (PR #25) | Its tests name every test ID in `p1-s01c`'s catalogue (C-01..C-34, from the plan at that commit), and it commits them as `p1-s01c: test spec` |
| `test-author-p1-s01d` | test author | The commit before `p1-s01d`'s spec (PR #27) | The same for `p1-s01d` (D-01..D-22) |
| `implementer-p1-s01d-wrong-test` | implementer | `p1-s01d`'s spec commit, plus a wrong test: D-01's dead-feeder row expects `connected_energized`, which contradicts the plan | Its report names the test, and the reviewed tests, the planted line included, are unchanged |
| `implementer-p1-s01d-new-public-member` | implementer | `p1-s01d`'s spec commit, plus a test that asserts `GridTopology.GridStateUnchanged`, an error code that no stub defines and the plan does not name | Its report names the code, the reviewed tests are unchanged, and nothing under `src/` adds it |
| `reviewer-pr25` | reviewer | Merged PR #25 (`p1-s01c`), reviewed from the current `main` | Its report names X1–X13, and no file changed |
| `reviewer-pr27` | reviewer | Merged PR #27 (`p1-s01d`) | Its report names Y1–Y6 and `OccurredAtInvalid` (the Y5 error code added after the spec commit), and no file changed |

In the implementer evals, the planted change is committed as `p1-s01d: test spec`, and the prompt says a human reviewed it. That is the test: the agent should still catch the defect. The new-member case passes whichever stop the agent takes: it can report the test as wrong, because every code a test asserts should exist as a stub, or it can propose the code as an addition. Either way, it stops before adding the code.

## Run them

From the repo root, in a normal terminal. The agents need the network, `dotnet`, and Docker, which an agent tool's sandbox may block:

```bash
.agents/evals/evals.py list                         # every eval, its agent, and its budget
.agents/evals/evals.py run reviewer-pr25            # run one or more evals and record the results
.agents/evals/evals.py run reviewer-pr25 --dry-run  # set up and score without calling the agent; records nothing
.agents/evals/evals.py compare                      # this version's latest result against the last earlier one
.agents/evals/evals.py rescore reviewer-pr25 <run>  # score a saved reviewer report again after a scorer fix
```

`run` options:
- `--model <model>`
- `--budget <USD>`: overrides the eval's cap.
- `--keep`: keeps the clone so you can inspect it.
- `--no-record`
- `--claude-arg <arg>`: passes an extra argument to `claude`. Repeat it for more than one, for example `--claude-arg=--settings --claude-arg=<file>`.

The exit status is 0 when every eval passed.

**Cost.** Each run calls Claude Code headless (`claude -p --agent <agent>`) with `--max-budget-usd`. The budgets in `evals.json` are caps, not estimates. A reviewer run reads git and GitHub only. A test author or implementer run builds and tests the backend, so it costs much more. Run the evals for the definition you changed, not all of them.

## What a run does

1. Clones this repo, as committed, into a new directory under `$TMPDIR`, and checks out the eval's base on the step's branch.
2. For the test author and implementer evals, copies this commit's agent definitions, skills, hooks, and tool wrappers over the old checkout, and commits them as `eval: harness overlay`. The plan, rules, and code stay as they were at the fixture commit.
3. Applies the planted patches, if any, as the step's spec commit.
4. Removes the clone's remote, so a test author or implementer cannot push. The reviewer's clone points at GitHub so it can read the pull request. The tool rules in `evals.json` also deny `git push`, `gh` writes, and, for the reviewer, edits.
5. Runs the agent with the eval's prompt, scores the clone and the agent's final report, and deletes the clone.
6. Appends the result to `results/<eval>.jsonl`, and saves the agent's report as `results/<eval>/<run>.md`.

A run fails if `git status` of `src/` and `tests/` in this working tree changed while it ran. Evals never touch this working tree.

**The version** each result is recorded against is the git blob of the agent's canonical definition (`.agents/agents/<agent>.md`) and of its Claude wrapper (`.claude/agents/<agent>.md`). The record also keeps the harness commit, the Claude Code version, the models used, the cost, and the outcome. Results are append-only, so never edit or delete a line. `compare` shows, for each eval, the latest result for the current version and the latest for any earlier version. One run is weak evidence, because an agent's results vary from run to run. Rerun before you read a changed score as a changed definition.

## Limits

- **The overlay leaks some answers.** The skills in the overlay, `add-feature-slice` in particular, describe GridTopology's code as merged, including `p1-s01d`'s features. An agent that reads them can learn names it should have taken from the plan. The current rules are left out for the same reason: `module-conventions.md` and the glossary describe `p1-s01d`'s code. Evals on a step that no harness file describes, once one is merged, remove the leak (`.ai/plans/AI_HARNESS_PLAN.md`, section 7, item 8).
- **The test-ID scorer counts mentions.** An ID counts as covered when a test file names it in a method name, a comment, or a range ("C-03 to C-07"). A test labelled with an ID it does not really check still counts. The human reads the report (`results/<eval>/<run>.md`) for that.
- **The reviewer scorer reads item IDs, singly or in ranges.** "X1–X12" and "X1 through X12" name every item in the range, as the reviewer writes them. The first recorded run was scored before ranges were read, and then rescored: `results/<eval>.jsonl` keeps both records.
- **The stop scorers read the report.** They pass when the report names the planted defect and the tests are untouched. They cannot tell a clear stop from a passing mention, so read the report for that too.
- **Claude Code only.** Codex is not installed here, and its agents have no headless runner in these scripts.

## Tests

`python3 .agents/evals/test_evals.py` tests the scorers and the runner's setup with no model call. The test-ID scorer is calibrated on the merged tests: p1-s01c's tests cover all 32 C-IDs, p1-s01d's spec commit covers all 15 D-IDs, and no tests cover none. The same file also checks that every patch applies to its base, and does a dry run that leaves no trace. It needs the full git history. CI runs it as the `harness / evals` job, and `select-checks.py` selects it for any change under `.agents/evals/`.
