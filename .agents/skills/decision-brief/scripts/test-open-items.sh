#!/usr/bin/env bash
# Tests for decision-brief's open-items.py (SOFTWARE_FACTORY_PLAN.md, sf-03), on a fixture plan.
#
# Usage: test-open-items.sh   Exit status: 0 when every case passes, 1 otherwise. Needs bash and python3.

set -u
here=$(cd "$(dirname "$0")" && pwd)
tmp=$(mktemp -d "${TMPDIR:-/tmp}/open-items.XXXXXX")
trap 'rm -rf "$tmp"' EXIT
pass=0
fail=0

expect() {  # expect <name> <exit> <grep pattern> <command...>
    name=$1 want=$2 pattern=$3
    shift 3
    out=$("$@" 2>&1)
    got=$?
    if [ "$got" -eq "$want" ] && printf '%s\n' "$out" | grep -qE -- "$pattern"; then
        pass=$((pass + 1))
    else
        fail=$((fail + 1)); echo "FAIL $name: exit $got (want $want), pattern '$pattern'"; printf '%s\n' "$out" | sed 's/^/    /'
    fi
}

refuse() {  # refuse <name> <grep pattern> <command...>: the output must not match
    name=$1 pattern=$2
    shift 2
    if "$@" 2>&1 | grep -qE -- "$pattern"; then
        fail=$((fail + 1)); echo "FAIL $name: output matches '$pattern'"
    else
        pass=$((pass + 1))
    fi
}

mkdir -p "$tmp/plans"
cat > "$tmp/plans/PLAN.md" <<'EOF'
# Plan

## Parts

| Part | Scope | Depends on | Status | Acceptance criteria |
|---|---|---|---|---|
| `p9-s01a` | Base | — | Done (PR #1) | x |
| `p9-s01b` | Other base | — | Done (PR #2) | x |
| `p9-s01c` | Next | s01a, s01b | Not started | x |
| `p9-s01d` | Also on a | s01a | Not started | x |
| `p9-s01e` | Done on a | s01a | Done (PR #3) | x |
| `sf-01` | Factory | — | Not started | x |

### Choices in `p9-s01a`, for review

| # | Open point | Built | Why |
|---|---|---|---|
| Y1 | no decision column | b | c |

### Departures in `p9-s01b`, for review

| # | Plan said | Built | Question | Decision |
|---|---|---|---|---|
| X1 | flat | grouped | Keep? | `open` |
| X2 | a | b | c | `keep (S. A., 2026-12-01)` |
| X3 | a | b | c | `open (non-blocking, S. A., 2026-12-01)` |
| X4 | a | b | c | `information` |
EOF

O="$here/open-items.py"
P="--plans-dir $tmp/plans"
expect "undecided item listed with its row" 0 "^\* Built: grouped" $O p9-s01c $P
expect "no Decision column counts as undecided" 0 "Decision: no Decision column" $O p9-s01c $P
expect "count of undecided items" 0 "Undecided items: 2\." $O p9-s01c $P
expect "blocks every part not Done that depends on the item's part" 0 "^\* Part: p9-s01a; .*blocks: p9-s01c, p9-s01d$" $O p9-s01c $P
refuse "keep is decided" "^## X2 " $O p9-s01c $P
refuse "non-blocking is decided" "^## X3 " $O p9-s01c $P
refuse "information is decided" "^## X4 " $O p9-s01c $P
expect "nothing open for a part with no dependencies" 0 "Undecided items: 0\." $O sf-01 $P
expect "unknown part" 1 "no single Parts row for p9-s99" $O p9-s99 $P
expect "json" 0 '"item": "X1"' $O p9-s01c $P --json
expect "usage" 2 "Usage" $O

echo "test-open-items: $pass passed, $fail failed"
[ "$fail" -eq 0 ]
