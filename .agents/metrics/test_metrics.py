#!/usr/bin/env python3
"""Tests for the factory metrics script. Needs python3, git, and the repo's full history (the calibrated tests read
the merged p1-s01 steps). Run: python3 .agents/metrics/test_metrics.py"""

import datetime as dt
import os
import subprocess
import sys
import tempfile
import unittest

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import metrics  # noqa: E402

ROOT = subprocess.run(["git", "rev-parse", "--show-toplevel"], cwd=os.path.dirname(os.path.abspath(__file__)),
                      capture_output=True, text=True, check=True).stdout.strip()
# The merge of PR #65: the newest main commit these expectations were checked on. Pinning it keeps later plan
# edits (a decided X item, p1-s01e starting) from changing the results.
PINNED = "07ec3d5"
# The merge of PR #75, the first main commit with SOFTWARE_FACTORY_PLAN.md's Parts table closed for sf-01..sf-21.
FACTORY = "8044906"
AS_OF = dt.datetime(2026, 12, 10, tzinfo=dt.timezone.utc)


class History(unittest.TestCase):
    """Calibrated on the merged p1-s01 steps (acceptance: a report for every p1-s01* step from git history alone)."""

    @classmethod
    def setUpClass(cls):
        cls.steps, cls.items = metrics.collect(metrics.Repo(ROOT, PINNED), ".ai/plans", "p1-s01*", AS_OF)
        cls.by = {s["step"]: s for s in cls.steps}

    def test_every_p1_s01_step_has_a_row(self):
        self.assertEqual(list(self.by), [f"p1-s01{c}" for c in "abcdefg"])
        self.assertEqual([self.by[f"p1-s01{c}"]["status"] for c in "abcdefg"], ["Done"] * 4 + ["Not started"] * 3)

    def test_pull_requests_and_lead_time(self):
        self.assertEqual(self.by["p1-s01a"]["prs"], ["#16", "#18"])  # #18 (docs/) is listed, not timed
        self.assertEqual(self.by["p1-s01d"]["prs"], ["#27"])
        # 34dc16e (2026-11-11 17:34:15 -08:00) to the merge 2f62a7b (2026-11-12 17:01:35 -08:00)
        self.assertAlmostEqual(self.by["p1-s01d"]["lead_time_h"], 23 + 27 / 60 + 20 / 3600, places=3)
        self.assertIsNone(self.by["p1-s01e"]["lead_time_h"])

    def test_gate_wait_uses_the_old_spec_title_and_is_none_without_one(self):
        d = self.by["p1-s01d"]
        self.assertEqual(d["spec_commit"], "34dc16e")  # "p1-s01d: tests first", before the Z13 rename
        self.assertAlmostEqual(d["gate_wait_h"], 16 + 31 / 60 + 26 / 3600, places=3)  # to 79feb51
        for s in ("p1-s01a", "p1-s01b", "p1-s01c"):
            self.assertIsNone(self.by[s]["spec_commit"])
            self.assertIsNone(self.by[s]["gate_wait_h"])
        self.assertTrue(all(not s["spec_corrections"] for s in self.steps))

    def test_review_items_opened_by_the_commit_that_added_the_row(self):
        got = {i["item"]: i for i in self.items}
        self.assertEqual(sorted(got, key=lambda k: (k[0], int(k[1:]))),
                         [f"X{n}" for n in range(1, 14)] + [f"Y{n}" for n in range(1, 7)])
        self.assertEqual((got["X1"]["added_in"], got["X1"]["state"], got["X1"]["days_open"]), ("bd51c92", "open", 33))
        self.assertEqual(got["X10"]["added_in"], "bd51c92")  # "| X1 |" must not match X10's row
        self.assertEqual((got["Y6"]["added_in"], got["Y6"]["days_open"]), ("79feb51", 28))

    def test_decided_items_use_the_date_in_the_cell(self):
        _, items = metrics.collect(metrics.Repo(ROOT, PINNED), ".ai/plans", "ai-05", AS_OF)
        z = {i["item"]: i for i in items}
        self.assertEqual(z["Z6"]["state"], "decided")
        self.assertEqual(z["Z6"]["decided"], dt.date(2026, 11, 15))
        self.assertEqual(z["Z6"]["days_open"], 1)
        self.assertNotIn("Z9", z)  # `information` is not a decision to wait for


class StepIds(unittest.TestCase):
    """One pattern, shared with preflight.py, for every kind of step ID (sf-01)."""

    def test_pattern(self):
        import re
        for good in ("ai-07a", "ai-24", "p1-s01c", "p12-s03", "sf-01", "sf-21"):
            self.assertTrue(re.fullmatch(metrics.STEP_ID, good), good)
        for bad in ("sf-", "sf01", "xy-01", "p1-01", "s01c", "M1"):
            self.assertFalse(re.fullmatch(metrics.STEP_ID, bad), bad)
        self.assertEqual(metrics.STEP_BRANCH.match("step/sf-01-close-out").group(1), "sf-01")
        self.assertEqual(metrics.STEP_BRANCH.match("step/ai-07a-flaky-tests").group(1), "ai-07a")

    def test_every_sf_part_in_the_factory_plan(self):
        steps, _ = metrics.collect(metrics.Repo(ROOT, FACTORY), ".ai/plans", "sf-*", AS_OF)
        self.assertEqual([s["step"] for s in steps], [f"sf-{n:02d}" for n in range(1, 22)])

    def test_suffixed_ai_part(self):
        steps, _ = metrics.collect(metrics.Repo(ROOT, FACTORY), ".ai/plans", "ai-07*", AS_OF)
        self.assertEqual([s["step"] for s in steps], ["ai-07", "ai-07a"])


class Decision(unittest.TestCase):
    def test_cells(self):
        self.assertEqual(metrics.decision_of("`keep (S. A., 2026-11-17)`"), ("decided", dt.date(2026, 11, 17)))
        self.assertEqual(metrics.decision_of("`change (S. A., 2026-11-29, PR #49)`: x")[1], dt.date(2026, 11, 29))
        self.assertEqual(metrics.decision_of("`open`"), ("open", None))
        self.assertEqual(metrics.decision_of("open (non-blocking, S. A., 2026-11-20)"), ("open", None))
        self.assertEqual(metrics.decision_of("`information`"), ("information", None))
        self.assertEqual(metrics.decision_of(""), ("open", None))


class Synthetic(unittest.TestCase):
    """A small repository with a spec correction, a decided item, and a later non-step pull request."""

    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = self.tmp.name
        self.sh("git", "init", "-q", "-b", "main")
        self.sh("git", "config", "user.email", "t@example.com")
        self.sh("git", "config", "user.name", "t")
        self.write(".ai/plans/P.md", "# P\n\n| Part | Scope | Status |\n|---|---|---|\n| `p9-s01a` | x | Done |\n")
        self.commit("plan", "2026-01-01T09:00:00+00:00")
        self.branch("step/p9-s01a-thing", [
            ("p9-s01a: test spec", "2026-01-02T10:00:00+00:00"),
            ("p9-s01a: spec correction", "2026-01-03T10:00:00+00:00"),
            ("p9-s01a: implement", "2026-01-03T16:00:00+00:00"),
        ], 1, "2026-01-04T10:00:00+00:00", extra=lambda: self.write(
            ".ai/plans/P.md", self.read(".ai/plans/P.md")
            + "\n### Choices in `p9-s01a`, for review\n\n| # | Item | Decision |\n|---|---|---|\n"
            + "| Q1 | a | `open` |\n| Q11 | b | `open` |\n"))
        self.branch("chore/p9-s01a-decide", [("p9-s01a: record Q1", "2026-01-09T10:00:00+00:00")], 2,
                    "2026-01-09T11:00:00+00:00", extra=lambda: self.write(
                        ".ai/plans/P.md", self.read(".ai/plans/P.md").replace(
                            "| Q1 | a | `open` |", "| Q1 | a | `keep (S. A., 2026-01-09)` |")))

    def tearDown(self):
        self.tmp.cleanup()

    def sh(self, *cmd, env=None):
        subprocess.run(cmd, cwd=self.root, check=True, capture_output=True, env={**os.environ, **(env or {})})

    def read(self, path):
        with open(os.path.join(self.root, path)) as f:
            return f.read()

    def write(self, path, text):
        full = os.path.join(self.root, path)
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, "w") as f:
            f.write(text)

    def commit(self, msg, date):
        self.sh("git", "add", "-A")
        self.sh("git", "commit", "-q", "--allow-empty", "-m", msg,
                env={"GIT_AUTHOR_DATE": date, "GIT_COMMITTER_DATE": date})

    def branch(self, name, commits, number, merged, extra):
        self.sh("git", "switch", "-q", "-c", name, "main")
        for i, (msg, date) in enumerate(commits):
            if i == len(commits) - 1:
                extra()
            self.commit(msg, date)
        self.sh("git", "switch", "-q", "main")
        self.sh("git", "merge", "-q", "--no-ff", "-m", f"Merge pull request #{number} from o/{name}", name,
                env={"GIT_AUTHOR_DATE": merged, "GIT_COMMITTER_DATE": merged})

    def test_metrics(self):
        steps, items = metrics.collect(metrics.Repo(self.root, "HEAD"), ".ai/plans", "*",
                                       dt.datetime(2026, 1, 20, tzinfo=dt.timezone.utc))
        (s,) = steps
        self.assertEqual(s["prs"], ["#1", "#2"])
        self.assertEqual(s["lead_time_h"], 48)  # the first step/ branch only: 01-02 10:00 to 01-04 10:00
        self.assertEqual(s["gate_wait_h"], 6)  # from the last correction to the implementation commit
        self.assertEqual(len(s["spec_corrections"]), 1)
        got = {i["item"]: (i["state"], i["days_open"]) for i in items}
        self.assertEqual(got, {"Q1": ("decided", 6), "Q11": ("open", 17)})

    def test_markdown_has_a_row_per_step_and_item(self):
        steps, items = metrics.collect(metrics.Repo(self.root, "HEAD"), ".ai/plans", "*",
                                       dt.datetime(2026, 1, 20, tzinfo=dt.timezone.utc))
        md = metrics.markdown(steps, items, dt.datetime(2026, 1, 20), "HEAD")
        self.assertIn("| `p9-s01a` | Done | #1, #2 | 2026-01-02 | 2026-01-04 | 2.0 d | `", md)
        self.assertIn("| Q1 | `p9-s01a` |", md)
        self.assertIn("decided 2026-01-09 | 6 |", md)


if __name__ == "__main__":
    unittest.main(verbosity=2)
