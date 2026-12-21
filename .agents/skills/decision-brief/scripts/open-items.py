#!/usr/bin/env python3
"""The undecided review items that hold one part (SOFTWARE_FACTORY_PLAN.md, sf-03; the decision-brief skill).

The decision gate (.ai/rules/agent-workflow.md, "Review items") holds a part while any review item of a part it
depends on is undecided. This lists those items with their whole table row, and for each one every part that is not
Done and depends on the item's part, so the brief can say what a decision unblocks. It reads the plans through
preflight.py, the gate's own reader, so the two never disagree about what is undecided.

It changes nothing. Recording a decision is the record-decision skill's job, after a human gives one.

Usage: open-items.py <part-id> [--plans-dir .ai/plans] [--json]
Exit status: 0 when the part was found (whether or not items are open), 1 when it was not, 2 on usage errors.
"""

import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "..", "run-step", "scripts"))
import preflight  # noqa: E402  (tables, Parts rows, review rows, the Decision rule)

SKIP = ("#", "ID", "Part", "Decision")


def collect(part, plans_dir):
    """(deps, items) for the part, or None when it has no single canonical row."""
    parts = preflight.find_parts(plans_dir)
    rows = preflight.canonical(parts.get(part, []))
    if len(rows) != 1:
        return None
    deps = preflight.expand_deps(rows[0][1].get("Depends on", ""), part)

    holds = {}  # part id -> parts not Done whose "Depends on" names it
    for pid, prows in parts.items():
        chosen = preflight.canonical(prows)
        if len(chosen) != 1 or preflight.strip_ticks(chosen[0][1].get("Status", "")).startswith("Done"):
            continue
        for dep in preflight.expand_deps(chosen[0][1].get("Depends on", ""), pid):
            holds.setdefault(dep, set()).add(pid)

    items = []
    for path, heading, row, item, owners, decision in preflight.review_rows(plans_dir):
        if not any(o in deps for o in owners) or preflight.decided(decision):
            continue
        items.append({
            "item": item,
            "plan": os.path.basename(path),
            "table": heading,
            "parts": owners,
            "decision": None if decision is None else preflight.strip_ticks(decision),
            "row": {k: v for k, v in row.items() if k not in SKIP},
            "blocks": sorted({b for o in owners for b in holds.get(o, ())}),
        })
    return deps, items


def main(argv):
    if not argv or argv[0].startswith("-"):
        print(__doc__.strip().splitlines()[-2], file=sys.stderr)
        return 2
    part = argv[0]
    plans_dir = argv[argv.index("--plans-dir") + 1] if "--plans-dir" in argv else ".ai/plans"
    found = collect(part, plans_dir)
    if found is None:
        print(f"open-items: no single Parts row for {part}", file=sys.stderr)
        return 1
    deps, items = found
    if "--json" in argv:
        print(json.dumps({"part": part, "depends_on": deps, "items": items}, indent=2))
        return 0
    print(f"# Open items holding {part}\n")
    print(f"Depends on: {', '.join(deps) or 'nothing'}. Undecided items: {len(items)}.\n")
    for i in items:
        shown = "no Decision column" if i["decision"] is None else f"`{i['decision']}`"
        print(f"## {i['item']} ({i['plan']}, \"{i['table']}\")\n")
        print(f"* Part: {', '.join(i['parts'])}; Decision: {shown}; blocks: {', '.join(i['blocks']) or 'nothing not Done'}")
        for k, v in i["row"].items():
            print(f"* {k}: {v}")
        print()
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
