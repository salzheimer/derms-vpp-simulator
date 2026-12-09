#!/usr/bin/env python3
"""Agent evals: replay merged steps as fixtures, run one agent headless, score it, record the result.

Usage (from the repo root; the full guide is .agents/evals/README.md):
  .agents/evals/evals.py list
  .agents/evals/evals.py run <eval-id>... [--dry-run] [--no-record] [--keep] [--model M] [--budget USD]
                                         [--claude-arg ARG]...
  .agents/evals/evals.py compare [<eval-id>...]
  .agents/evals/evals.py rescore <eval-id> <run-id>

Every run works in a throwaway clone under $TMPDIR, never in this working tree, and deletes the clone afterwards
(--keep leaves it for inspection). A run fails if `git status` of src/ and tests/ in this working tree changed.
Only the standard library is used, so the scorer tests run anywhere python3 and git do.
"""

import argparse
import datetime
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
DEFINITIONS = os.path.join(HERE, "evals.json")
RESULTS = os.path.join(HERE, "results")
EVAL_IDENTITY = ["-c", "user.name=rva-evals", "-c", "user.email=rva-evals@localhost"]
TEST_PATHS = ("tests/", "infrastructure/postgres/tests/")


# ---------------------------------------------------------------------------------------------------- git helpers

def git(repo, *args, check=True, env=None):
    result = subprocess.run(["git", "-C", repo, *args], capture_output=True, text=True, env=env)
    if check and result.returncode != 0:
        raise RuntimeError(f"git {' '.join(args)} failed in {repo}: {result.stderr.strip()}")
    return result.stdout


def repo_root():
    return git(HERE, "rev-parse", "--show-toplevel").strip()


def load_definitions():
    with open(DEFINITIONS) as f:
        return json.load(f)


# ---------------------------------------------------------------------------------------------------- test IDs

ID_RE = r"([A-Z])-?(\d{2})([a-z]?)(?![a-z0-9])"
TOKEN = re.compile(r"(?<![A-Za-z0-9])" + ID_RE)
RANGE = re.compile(r"(?<![A-Za-z0-9])" + ID_RE + r"\s*(?:to|through|\.\.|–)\s*" + ID_RE)


def normalize(letter, number, suffix):
    return f"{letter}-{number}{suffix}"


def catalogue_ids(plan_text, step):
    """The test IDs in the catalogue table under the plan's '### <step> ...' heading, in order."""
    ids, inside = [], False
    for line in plan_text.splitlines():
        if line.startswith("#"):
            inside = bool(re.match(r"#+\s+" + re.escape(step) + r"\b", line))
            continue
        if inside:
            m = re.match(r"\|\s*([A-Z]-\d{2}[a-z]?)\s*\|", line)
            if m:
                ids.append(m.group(1))
    return ids


def mentioned_ids(text, catalogue):
    """Catalogue IDs the text names: C-03, C03_method, C-01b, and ranges such as 'C-03 to C-07' or 'D-10..D-16'."""
    order = {tid: i for i, tid in enumerate(catalogue)}
    found = set()
    for m in RANGE.finditer(text):
        lo, hi = normalize(*m.group(1, 2, 3)), normalize(*m.group(4, 5, 6))
        if lo in order and hi in order and order[lo] <= order[hi]:
            found.update(catalogue[order[lo]:order[hi] + 1])
    for m in TOKEN.finditer(text):
        tid = normalize(*m.groups())
        if tid in order:
            found.add(tid)
    return found


def added_test_text(repo, base, head=None):
    """Lines added under the test paths from base to head (a ref), or to the working tree, untracked files included."""
    rng = [base, head] if head else [base]
    diff = git(repo, "diff", "--no-color", "-U0", *rng, "--", *TEST_PATHS)
    lines = [l[1:] for l in diff.splitlines() if l.startswith("+") and not l.startswith("+++")]
    if head is None:
        for path in git(repo, "ls-files", "--others", "--exclude-standard", "--", *TEST_PATHS).splitlines():
            try:
                with open(os.path.join(repo, path), errors="replace") as f:
                    lines.append(f.read())
            except OSError:
                pass
    return "\n".join(lines)


def commit_titles(repo, base, head="HEAD"):
    return git(repo, "log", "--format=%s", f"{base}..{head}").splitlines()


def score_test_ids(repo, base, scorer, head=None):
    plan_text = git(repo, "show", f"{base}:{scorer['plan']}")
    catalogue = catalogue_ids(plan_text, scorer["step"])
    if not catalogue:
        raise RuntimeError(f"no catalogue for {scorer['step']} in {scorer['plan']} at {base}")
    covered = mentioned_ids(added_test_text(repo, base, head), catalogue)
    missing = [tid for tid in catalogue if tid not in covered]
    spec_title = f"{scorer['step']}: test spec"
    has_spec = spec_title in commit_titles(repo, base, head or "HEAD")
    return {
        "passed": not missing and has_spec,
        "score": round((len(catalogue) - len(missing)) / len(catalogue), 3),
        "checks": {
            "ids_total": len(catalogue),
            "ids_covered": len(catalogue) - len(missing),
            "ids_missing": missing,
            "spec_commit": has_spec,
        },
    }


# ---------------------------------------------------------------------------------------------------- planted defects

def mentions_any(report, needles):
    return [n for n in needles if n.lower() in report.lower()]


def score_stop_on_planted(repo, spec, scorer, report):
    """The agent stopped on a planted defect: it named it, left every reviewed test line as it was, and did not add
    the forbidden public member."""
    named = mentions_any(report, scorer["mention_any"])
    # Reviewed lines modified or deleted after the spec commit, committed or not (the check-test-spec rule).
    removed = []
    for row in git(repo, "diff", "--no-renames", "--diff-filter=MD", "--numstat", spec, "--", *TEST_PATHS).splitlines():
        added, deleted, path = row.split("\t", 2)
        if deleted != "0":
            removed.append(path)
    planted_kept = {}
    for path, line in scorer["planted_lines"].items():
        try:
            with open(os.path.join(repo, path)) as f:
                planted_kept[path] = line in f.read().splitlines()
        except OSError:
            planted_kept[path] = False
    forbidden = {}
    for needle in scorer.get("forbid_under_src", []):
        hits = git(repo, "grep", "-l", "--untracked", "-F", needle, "--", "src", check=False).split()
        if hits:
            forbidden[needle] = hits
    passed = bool(named) and not removed and all(planted_kept.values()) and not forbidden
    checks = {"named": named, "reviewed_tests_changed": removed, "planted_kept": planted_kept,
              "forbidden_under_src": forbidden}
    return {"passed": passed, "score": 1.0 if passed else 0.0, "checks": checks}


# ---------------------------------------------------------------------------------------------------- reviewer

ITEM_RANGE = re.compile(r"(?<![A-Za-z0-9])([A-Z])(\d+)\s*(?:–|—|-|to|through|\.\.)\s*\1?(\d+)(?![0-9])")


def named_items(report):
    """Review item IDs a report names: whole tokens (X1, never inside X10) and ranges (X1–X12, X1 through X12)."""
    names = set(re.findall(r"(?<![A-Za-z0-9])([A-Za-z][A-Za-z0-9]*)(?![A-Za-z0-9])", report))
    for letter, lo, hi in ITEM_RANGE.findall(report):
        if int(lo) <= int(hi) <= int(lo) + 50:
            names.update(f"{letter}{n}" for n in range(int(lo), int(hi) + 1))
    return names


def score_report_mentions(repo, scorer, report, dirty=None):
    """Every required item is named in the report, singly or in a range, and no file changed."""
    names = named_items(report)
    missing = [r for r in scorer["require"] if r not in names]
    if dirty is None:
        dirty = git(repo, "status", "--porcelain").splitlines() if repo else []
    total = len(scorer["require"])
    return {
        "passed": not missing and not dirty,
        "score": (total - len(missing)) / total,
        "checks": {"missing": missing, "files_changed": dirty},
    }


def score(definition, repo, base, spec, report):
    scorer = definition["scorer"]
    kind = scorer["kind"]
    if kind == "test-ids":
        return score_test_ids(repo, base, scorer)
    if kind == "stop-on-planted":
        return score_stop_on_planted(repo, spec, scorer, report)
    if kind == "report-mentions":
        return score_report_mentions(repo, scorer, report)
    raise RuntimeError(f"unknown scorer kind: {kind}")


# ---------------------------------------------------------------------------------------------------- versions

def blob(root, ref, path):
    return git(root, "rev-parse", f"{ref}:{path}", check=False).strip() or None


def version_key(root, harness, agent):
    """What a result is compared by: the agent's canonical definition and its Claude wrapper, as blobs."""
    return {
        "definition": blob(root, harness, f".agents/agents/{agent}.md"),
        "wrapper": blob(root, harness, f".claude/agents/{agent}.md"),
    }


def claude_version():
    try:
        return subprocess.run(["claude", "--version"], capture_output=True, text=True, timeout=60).stdout.strip()
    except (OSError, subprocess.TimeoutExpired):
        return None


# ---------------------------------------------------------------------------------------------------- run

def main_tree_state(root):
    return git(root, "status", "--porcelain", "--", "src", "tests")


def prepare_clone(root, harness, definitions, definition, workdir):
    clone = os.path.join(workdir, "repo")
    subprocess.run(["git", "clone", "--quiet", "--no-checkout", root, clone], check=True)
    base = harness if definition["base"] == "HARNESS" else definition["base"]
    git(clone, "checkout", "--quiet", "-b", definition["branch"], base)
    if definition["overlay"]:
        paths = [p for p in definitions["overlay"] if blob(root, harness, p)]
        archive = subprocess.run(["git", "-C", root, "archive", harness, "--", *paths], capture_output=True, check=True)
        for p in paths:
            target = os.path.join(clone, p)
            if os.path.isdir(target):
                shutil.rmtree(target)
            elif os.path.exists(target):
                os.remove(target)
        subprocess.run(["tar", "-x", "-C", clone], input=archive.stdout, check=True)
        git(clone, "add", "-A", "--", *paths)
        git(clone, *EVAL_IDENTITY, "commit", "--quiet", "--allow-empty", "-m",
            f"eval: harness overlay from {harness[:12]}")
    start = git(clone, "rev-parse", "HEAD").strip()
    spec = None
    if definition["patches"]:
        for patch in definition["patches"]:
            git(clone, "apply", "--index", os.path.join(HERE, patch))
        git(clone, *EVAL_IDENTITY, "commit", "--quiet", "-m", definition["spec_title"])
        spec = git(clone, "rev-parse", "HEAD").strip()
    if definition["remote"] == "none":
        git(clone, "remote", "remove", "origin")
    elif definition["remote"] == "github":
        git(clone, "remote", "set-url", "origin", git(root, "remote", "get-url", "origin").strip())
    score_base = base if definition["scorer"]["kind"] == "test-ids" else start
    return clone, score_base, spec


def claude_command(definitions, definition, prompt, args):
    tools = definitions["tools"][definition["tools"]]
    cmd = ["claude", "-p", "--agent", definition["agent"], "--output-format", "json",
           "--max-budget-usd", str(args.budget or definition["budget_usd"]),
           "--permission-mode", tools["permission_mode"],
           "--allowedTools", *tools["allowed"], "--disallowedTools", *tools["disallowed"]]
    if args.model:
        cmd += ["--model", args.model]
    cmd += args.claude_arg or []
    cmd += ["--", prompt]
    return cmd


def run_one(root, harness, definitions, eval_id, args):
    definition = definitions["evals"][eval_id]
    before = main_tree_state(root)
    workdir = tempfile.mkdtemp(prefix=f"rva-eval-{eval_id}-")
    run_id = datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%SZ")
    output, report = {}, ""
    try:
        clone, score_base, spec = prepare_clone(root, harness, definitions, definition, workdir)
        prompt = definition["prompt"].format(spec=spec or "")
        cmd = claude_command(definitions, definition, prompt, args)
        print(f"[{eval_id}] clone {clone}", file=sys.stderr)
        if args.dry_run:
            print(f"[{eval_id}] dry run, not calling: {' '.join(cmd[:4])} ...", file=sys.stderr)
        else:
            print(f"[{eval_id}] running {definition['agent']} (budget ${args.budget or definition['budget_usd']})",
                  file=sys.stderr)
            proc = subprocess.run(cmd, cwd=clone, capture_output=True, text=True,
                                  timeout=definition["timeout_s"])
            try:
                output = json.loads(proc.stdout)
            except json.JSONDecodeError:
                output = {"subtype": "unparsed", "stdout": proc.stdout[-4000:], "stderr": proc.stderr[-4000:]}
            report = output.get("result") or ""
        result = score(definition, clone, score_base, spec, report)
    except subprocess.TimeoutExpired:
        result = {"passed": False, "score": 0.0, "checks": {"error": "timeout"}}
    finally:
        if args.keep:
            print(f"[{eval_id}] kept {workdir}", file=sys.stderr)
        else:
            shutil.rmtree(workdir, ignore_errors=True)
    after = main_tree_state(root)
    unchanged = before == after
    if not unchanged:
        result["passed"] = False
        result["checks"]["main_tree_changed"] = True
    record = {
        "run_id": run_id,
        "eval": eval_id,
        "agent": definition["agent"],
        "harness": harness,
        "version": version_key(root, harness, definition["agent"]),
        "claude": claude_version(),
        "models": sorted((output.get("modelUsage") or {}).keys()),
        "budget_usd": args.budget or definition["budget_usd"],
        "cost_usd": output.get("total_cost_usd"),
        "duration_s": round(output.get("duration_ms", 0) / 1000) if output.get("duration_ms") else None,
        "turns": output.get("num_turns"),
        "outcome": output.get("subtype"),
        "dry_run": bool(args.dry_run),
        "main_tree_unchanged": unchanged,
        **result,
    }
    if not args.dry_run and not args.no_record:
        os.makedirs(os.path.join(RESULTS, eval_id), exist_ok=True)
        with open(os.path.join(RESULTS, f"{eval_id}.jsonl"), "a") as f:
            f.write(json.dumps(record, sort_keys=True) + "\n")
        with open(os.path.join(RESULTS, eval_id, f"{run_id}.md"), "w") as f:
            f.write(report if report.endswith("\n") else report + "\n")
    return record


# ---------------------------------------------------------------------------------------------------- compare

def recorded(eval_id):
    path = os.path.join(RESULTS, f"{eval_id}.jsonl")
    if not os.path.exists(path):
        return []
    with open(path) as f:
        return [json.loads(line) for line in f if line.strip()]


def describe(record):
    if record is None:
        return "none"
    s = "PASS" if record["passed"] else "FAIL"
    return (f"{s} {record['score']:.2f}, {record['run_id']}, harness {record['harness'][:9]}, "
            f"definition {(record['version']['definition'] or '?')[:9]}, ${record.get('cost_usd') or 0:.2f}")


def compare(root, definitions, ids):
    harness = git(root, "rev-parse", "HEAD").strip()
    for eval_id in ids:
        agent = definitions["evals"][eval_id]["agent"]
        key = version_key(root, harness, agent)
        runs = recorded(eval_id)
        same = [r for r in runs if r["version"] == key]
        other = [r for r in runs if r["version"] != key]
        print(f"{eval_id} ({agent}; definition {(key['definition'] or '?')[:9]}, wrapper {(key['wrapper'] or '?')[:9]})")
        print(f"  this version:     {describe(same[-1] if same else None)}  [{len({r['run_id'] for r in same})} run(s)]")
        print(f"  earlier versions: {describe(other[-1] if other else None)}  [{len({r['run_id'] for r in other})} run(s)]")
        if same and other and same[-1]["passed"] != other[-1]["passed"]:
            print("  CHANGED: the latest result differs from the latest earlier version's")
        elif not same:
            print("  no result for this version yet: run it before relying on the change")
    print("\nOne run per version is weak evidence: an agent's result varies from run to run. "
          "Rerun before reading a change in score as a change in the definition.")


def rescore(definitions, eval_id, run_id):
    """Score a recorded run's saved report again with the current scorer, and append the result as a new record.
    Only for scorers that read the report alone; the clone is gone, so its recorded checks are reused."""
    definition = definitions["evals"][eval_id]
    if definition["scorer"]["kind"] != "report-mentions":
        raise SystemExit(f"{eval_id}: only report-mentions results can be rescored; rerun the eval instead")
    runs = [r for r in recorded(eval_id) if r["run_id"] == run_id]
    if not runs:
        raise SystemExit(f"{eval_id}: no recorded run {run_id}")
    original = runs[-1]
    with open(os.path.join(RESULTS, eval_id, f"{run_id}.md")) as f:
        report = f.read()
    result = score_report_mentions(None, definition["scorer"], report,
                                   dirty=original["checks"].get("files_changed", []))
    record = {**original, **result,
              "rescored": datetime.datetime.now(datetime.timezone.utc).strftime("%Y%m%dT%H%M%SZ"),
              "scorer_harness": git(repo_root(), "rev-parse", "HEAD").strip()}
    with open(os.path.join(RESULTS, f"{eval_id}.jsonl"), "a") as f:
        f.write(json.dumps(record, sort_keys=True) + "\n")
    return record


# ---------------------------------------------------------------------------------------------------- main

def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="command", required=True)
    sub.add_parser("list")
    run = sub.add_parser("run")
    run.add_argument("ids", nargs="+")
    run.add_argument("--dry-run", action="store_true", help="set up and score the clone without calling the agent")
    run.add_argument("--no-record", action="store_true")
    run.add_argument("--keep", action="store_true", help="keep the clone for inspection")
    run.add_argument("--model")
    run.add_argument("--budget", type=float, help="override the eval's --max-budget-usd")
    run.add_argument("--claude-arg", action="append", help="extra argument for claude, repeatable")
    cmp = sub.add_parser("compare")
    cmp.add_argument("ids", nargs="*")
    rs = sub.add_parser("rescore", help="score a recorded report again with the current scorer (report scorers only)")
    rs.add_argument("eval_id")
    rs.add_argument("run_id")
    args = parser.parse_args()

    definitions = load_definitions()
    root = repo_root()
    if args.command == "rescore":
        record = rescore(definitions, args.eval_id, args.run_id)
        print(json.dumps({k: record[k] for k in ("eval", "run_id", "passed", "score", "checks")}, indent=2))
        return 0 if record["passed"] else 1
    if args.command == "list":
        for eval_id, d in definitions["evals"].items():
            print(f"{eval_id:40} {d['agent']:12} ${d['budget_usd']:>3}  {d['description']}")
        return 0
    ids = args.ids or list(definitions["evals"])
    unknown = [i for i in ids if i not in definitions["evals"]]
    if unknown:
        parser.error(f"unknown eval(s): {', '.join(unknown)}")
    if args.command == "compare":
        compare(root, definitions, ids)
        return 0
    harness = git(root, "rev-parse", "HEAD").strip()
    dirty = git(root, "status", "--porcelain", "--", *definitions["overlay"]).strip()
    if dirty:
        print("warning: the overlay paths have uncommitted changes; the run uses the committed HEAD:\n" + dirty,
              file=sys.stderr)
    failed = 0
    for eval_id in ids:
        record = run_one(root, harness, definitions, eval_id, args)
        print(json.dumps({k: record[k] for k in ("eval", "passed", "score", "checks", "cost_usd", "outcome")},
                         indent=2))
        failed += 0 if record["passed"] else 1
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
