#!/usr/bin/env python3
"""Factory metrics (ai-23): what each plan step cost in time, from git history and the plans alone.

For every step in a plan's Parts table (filtered with --step), it reports:

  * lead time: the first commit on the step's first `step/<id>-<slug>` branch to that branch's merge. Later
    pull requests for the step (decisions, fixes, status) are listed but not counted.
  * the wait at the human gate: from the step's spec commit (`<id>: test spec`, or the older `<id>: tests first`)
    to the next commit that is not a spec commit or a correction. "n/a" when the step has no spec commit.
  * agent stops that git can see: `<id>: spec correction` (older: `tests correction`) commits, each one a wrong
    reviewed test that an agent stopped on and a human corrected. Other stops (a proposed public-surface
    addition, a failed preflight) are recorded in handoffs and pull request descriptions, not in git, so they
    are not counted.
  * review items: for each row in the step's review-items table, the date of the commit that added the row,
    the date in its Decision cell (`keep (S. A., 2026-11-17)`), and the days between; an item still open is
    measured to --as-of.

Run: python3 .agents/metrics/metrics.py [--step 'p1-s01*'] [--as-of YYYY-MM-DD] [--ref REF] [--json]
It reads the plans at --ref (default HEAD) and only the history reachable from it; it needs the full history
(a shallow clone gives wrong dates)."""

import argparse
import datetime as dt
import fnmatch
import json
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "skills", "run-step", "scripts"))
import preflight  # noqa: E402  (shared Markdown table parsing: tables, cells, review_items, find_parts)

STEP_ID = r"(?:ai-\d+[a-z]?|p\d+-s\d+[a-z]?)"
MERGE = re.compile(r"^Merge pull request #(\d+) from [^/\s]+/(\S+)$")
STEP_BRANCH = re.compile(rf"^step/({STEP_ID})(?:-|$)")
OTHER_BRANCH = re.compile(rf"^[a-z]+/({STEP_ID})(?:-|$)")
DATE = re.compile(r"\d{4}-\d{2}-\d{2}")


def spec_re(step):
    return re.compile(rf"^{re.escape(step)}: (test spec|tests first)$")


def correction_re(step):
    return re.compile(rf"^{re.escape(step)}: (spec correction|tests correction)$")


class Repo:
    def __init__(self, root, ref):
        self.root, self.ref = root, ref

    def git(self, *args):
        out = subprocess.run(["git", "-C", self.root, *args], capture_output=True, text=True)
        if out.returncode != 0:
            sys.exit(f"metrics: git {' '.join(args)} failed: {out.stderr.strip()}")
        return out.stdout

    def merges(self):
        """Every pull request merged into --ref: (number, branch, merge sha, merge date, first parent, head)."""
        out = self.git("log", "--first-parent", "--merges", "--format=%H%x00%P%x00%cI%x00%s", self.ref)
        for line in out.splitlines():
            sha, parents, date, subject = line.split("\x00")
            m = MERGE.match(subject)
            p = parents.split()
            if m and len(p) == 2:
                yield int(m.group(1)), m.group(2), sha, parse(date), p[0], p[1]

    def commits(self, base, head):
        """Non-merge commits in base..head, oldest first: (sha, author date, subject)."""
        out = self.git("log", "--reverse", "--topo-order", "--no-merges", "--format=%H%x00%aI%x00%s",
                       f"{base}..{head}")
        return [(s, parse(d), subj) for s, d, subj in (l.split("\x00") for l in out.splitlines())]

    def row_added(self, path, item):
        """The first commit (author date) whose diff of `path` touches the row `| <item> |`."""
        out = self.git("log", "--reverse", "--format=%h%x00%aI", "-G", rf"^\| `?{re.escape(item)}`? \|",
                       self.ref, "--", path)
        first = out.splitlines()[:1]
        if not first:
            return None, None
        sha, date = first[0].split("\x00")
        return sha, parse(date)

    def show(self, path):
        return self.git("show", f"{self.ref}:{path}")


def parse(iso):
    return dt.datetime.fromisoformat(iso)


def hours(a, b):
    return (b - a).total_seconds() / 3600


def fmt_span(h):
    if h is None:
        return "n/a"
    return f"{h:.1f} h" if h < 48 else f"{h / 24:.1f} d"


def steps_from_plans(repo, plans_dir, pattern):
    """{step: status} from the Parts tables of the plans at --ref; the step plan's row wins over a phase plan's."""
    names = [n for n in repo.git("ls-tree", "--name-only", f"{repo.ref}:{plans_dir}").split() if n.endswith(".md")]
    found = {}
    for name in names:
        path = f"{plans_dir}/{name}"
        for _, header, rows in tables_of(repo.show(path)):
            if not header or header[0] != "Part":
                continue
            for row in rows:
                pid = preflight.strip_ticks(row.get("Part", ""))
                if re.fullmatch(STEP_ID, pid) and fnmatch.fnmatch(pid, pattern):
                    found.setdefault(pid, []).append((path, row))
    return {pid: preflight.canonical(rows)[0][1].get("Status", "") for pid, rows in sorted(found.items())}


def tables_of(text):
    """preflight.tables() reads a file; this reads the text of one at --ref."""
    import tempfile
    with tempfile.NamedTemporaryFile("w", suffix=".md", delete=False, encoding="utf-8") as f:
        f.write(text)
    try:
        return list(preflight.tables(f.name))
    finally:
        os.unlink(f.name)


def review_items(repo, plans_dir, steps):
    """[(step, item, path, decision cell)] for the review-items rows that belong to the given steps."""
    names = [n for n in repo.git("ls-tree", "--name-only", f"{repo.ref}:{plans_dir}").split() if n.endswith(".md")]
    out = []
    for name in names:
        path = f"{plans_dir}/{name}"
        for heading, header, rows in tables_of(repo.show(path)):
            if not header or header[0] not in ("#", "ID"):
                continue
            if not (any(h.startswith("Decision") for h in header) or re.search(r"for review|review items", heading, re.I)):
                continue
            for row in rows:
                item = preflight.strip_ticks(row.get(header[0], ""))
                if not re.fullmatch(r"[A-Z]\d+", item):
                    continue
                owners = re.findall(STEP_ID, preflight.strip_ticks(row["Part"] if "Part" in row else heading))
                for step in owners:
                    if step in steps:
                        out.append((step, item, path, row.get("Decision", "")))
    return out


def decision_of(cell):
    """(state, date): state is decided, open, or information; date is the one in the cell, if any."""
    text = preflight.strip_ticks(cell or "")
    m = DATE.search(text)
    date = dt.date.fromisoformat(m.group(0)) if m else None
    if re.match(r"information", text, re.I):
        return "information", None
    if re.match(r"(keep|change)", text, re.I):
        return "decided", date
    return "open", None


def collect(repo, plans_dir, pattern, as_of):
    statuses = steps_from_plans(repo, plans_dir, pattern)
    prs = {s: [] for s in statuses}
    for number, branch, sha, merged, base, head in repo.merges():
        m = STEP_BRANCH.match(branch) or OTHER_BRANCH.match(branch)
        if m and m.group(1) in prs:
            prs[m.group(1)].append({"number": number, "branch": branch, "merge": sha[:7], "merged": merged,
                                    "base": base, "head": head, "is_step": bool(STEP_BRANCH.match(branch))})
    steps = []
    for step, status in statuses.items():
        own = sorted(prs[step], key=lambda p: p["merged"])
        first = next((p for p in own if p["is_step"]), None)
        rec = {"step": step, "status": preflight.strip_ticks(status).split(" (")[0].split(":")[0],
               "prs": [f"#{p['number']}" for p in own], "first_commit": None, "merged": None, "lead_time_h": None,
               "spec_commit": None, "gate_wait_h": None, "spec_corrections": []}
        all_commits = []
        for p in own:
            all_commits += repo.commits(p["base"], p["head"])
        if first:
            commits = repo.commits(first["base"], first["head"])
            if commits:
                rec["first_commit"] = min(c[1] for c in commits)
                rec["merged"] = first["merged"]
                rec["lead_time_h"] = hours(rec["first_commit"], first["merged"])
        spec, corr = spec_re(step), correction_re(step)
        for i, (sha, date, subject) in enumerate(all_commits):
            if spec.match(subject) and rec["spec_commit"] is None:
                rec["spec_commit"] = sha[:7]
                after = next((c for c in all_commits[i + 1:] if not (spec.match(c[2]) or corr.match(c[2]))), None)
                if after:
                    last_reviewed = max(c[1] for c in all_commits[i:all_commits.index(after)])
                    rec["gate_wait_h"] = hours(last_reviewed, after[1])
            if corr.match(subject):
                rec["spec_corrections"].append(f"{sha[:7]} {subject}")
        steps.append(rec)

    items = []
    for step, item, path, cell in review_items(repo, plans_dir, set(statuses)):
        state, decided = decision_of(cell)
        if state == "information":
            continue
        sha, opened = repo.row_added(path, item)
        # Calendar days: a Decision cell holds a date, and the commit's date is read in its author's time zone.
        end = decided if state == "decided" else as_of.date()
        days = (end - opened.date()).days if opened and end else None
        items.append({"step": step, "item": item, "plan": path, "added_in": sha, "opened": opened,
                      "state": state, "decided": decided, "days_open": days})
    return steps, items


def day(d):
    if not d:
        return "—"
    return (d.date() if isinstance(d, dt.datetime) else d).isoformat()


def markdown(steps, items, as_of, ref):
    out = [f"### Factory metrics (`metrics.py`, `{ref}`, as of {as_of.date().isoformat()})", "",
           "| Step | Status | PRs | First commit | Merged | Lead time | Spec commit | Gate wait | Spec corrections | "
           "Review items (open / decided) | Days open (max) |",
           "|---|---|---|---|---|---|---|---|---|---|---|"]
    for s in steps:
        mine = [i for i in items if i["step"] == s["step"]]
        opened = sum(1 for i in mine if i["state"] == "open")
        days = [i["days_open"] for i in mine if i["days_open"] is not None]
        out.append(" | ".join([
            f"| `{s['step']}`", s["status"] or "—", ", ".join(s["prs"]) or "—", day(s["first_commit"]),
            day(s["merged"]), fmt_span(s["lead_time_h"]), f"`{s['spec_commit']}`" if s["spec_commit"] else "none",
            fmt_span(s["gate_wait_h"]), str(len(s["spec_corrections"])),
            f"{opened} / {len(mine) - opened}" if mine else "none", str(max(days)) if days else "—"]) + " |")
    if items:
        out += ["", "| Item | Step | Added in | Opened | Decision | Days open |", "|---|---|---|---|---|---|"]
        for i in items:
            decision = f"decided {day(i['decided'])}" if i["state"] == "decided" else "open"
            if i["state"] == "decided" and i["decided"] is None:
                decision = "decided (no date in the cell)"
            dopen = str(i["days_open"]) if i["days_open"] is not None else "—"
            out.append(f"| {i['item']} | `{i['step']}` | `{i['added_in'] or '—'}` | {day(i['opened'])} | {decision} | {dopen} |")
    out += ["", "Lead time runs from the first commit on the step's first `step/` branch to its merge. Gate wait runs "
            "from the spec commit (or its last correction before implementation) to the next commit. Spec corrections "
            "are the only agent stops git records; stops reported in handoffs and pull request descriptions are not "
            "counted. An open item's days run to the as-of date."]
    return "\n".join(out)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--step", default="*", help="glob of step IDs, for example 'p1-s01*' (default: every step)")
    ap.add_argument("--as-of", help="date open review items are measured to (default: today, UTC)")
    ap.add_argument("--ref", default="HEAD", help="the commit whose plans and history are read (default HEAD)")
    ap.add_argument("--plans-dir", default=".ai/plans")
    ap.add_argument("--repo", default=None, help="repository root (default: the one containing this script)")
    ap.add_argument("--json", action="store_true", help="print JSON instead of Markdown")
    a = ap.parse_args(argv)
    root = a.repo or subprocess.run(["git", "-C", HERE, "rev-parse", "--show-toplevel"], capture_output=True,
                                    text=True, check=True).stdout.strip()
    as_of = (dt.datetime.fromisoformat(a.as_of) if a.as_of else dt.datetime.now(dt.timezone.utc))
    as_of = as_of if as_of.tzinfo else as_of.replace(tzinfo=dt.timezone.utc)
    repo = Repo(root, a.ref)
    steps, items = collect(repo, a.plans_dir, a.step, as_of)
    if not steps:
        sys.exit(f"metrics: no step in {a.plans_dir} at {a.ref} matches {a.step!r}")
    if a.json:
        print(json.dumps({"as_of": as_of.isoformat(), "steps": steps, "review_items": items}, default=str, indent=2))
    else:
        print(markdown(steps, items, as_of, a.ref))


if __name__ == "__main__":
    main()
