#!/usr/bin/env bash
# Tests for the agent identity environment (AI_HARNESS_PLAN.md, ai-08 and ai-24): .agents/identity/shell-env.sh,
# which ~/.zshenv sources for Codex, and .agents/hooks/agent-identity.sh, the Claude Code SessionStart hook whose
# logic shell-env.sh shares (--print).
#
# Both scripts are copied into a throwaway clone with the same layout, so this clone's git config (a recorded
# rva.codex.authorName, say) cannot leak in, and every shell starts from `env -i`. shell-env.sh is sourced by bash
# and, when it is installed, by zsh (the shell that reads ~/.zshenv).
#
# Usage: test-agent-identity.sh   Exit status: 0 when every case passes, 1 otherwise. Needs bash and git; zsh optional.

set -u
here=$(cd "$(dirname "$0")" && pwd)
src=$(cd "$here/../../.." && pwd)
tmp=$(mktemp -d "${TMPDIR:-/tmp}/agent-identity.XXXXXX")
trap 'rm -rf "$tmp"' EXIT
tmp=$(cd "$tmp" && pwd -P)

repo="$tmp/repo"
mkdir -p "$repo/.agents/hooks" "$repo/.agents/identity/bin" "$tmp/outside" "$tmp/home"
cp "$src/.agents/hooks/agent-identity.sh" "$repo/.agents/hooks/"
cp "$src/.agents/identity/shell-env.sh" "$repo/.agents/identity/"
cp "$src/.agents/identity/bin/gh" "$repo/.agents/identity/bin/"
git init -q "$repo"
bare="$tmp/bare"          # a clone with no setup.sh run: no author recorded, no credential helper
cp -R "$repo" "$bare"
git -C "$repo" config rva.codex.authorName 'rva-codex-bot[bot]'
git -C "$repo" config rva.codex.authorEmail '1+rva-codex-bot[bot]@users.noreply.github.com'
git -C "$repo" config rva.claude.authorName 'rva-claude-bot[bot]'
git -C "$repo" config rva.claude.authorEmail '2+rva-claude-bot[bot]@users.noreply.github.com'
git -C "$repo" config rva.fallbackHelper osxkeychain

cfg="$tmp/cfg"            # stands in for ~/.config/rva-agent
mkdir -p "$cfg" "$tmp/nocfg"
touch "$cfg/codex.env" "$cfg/claude.env"

shells=(bash)
if command -v zsh > /dev/null 2>&1; then shells+=(zsh); else echo "note: zsh not installed; shell-env.sh tested in bash only"; fi
base_path=/usr/bin:/bin

pass=0
fail=0
check() {  # check <name> <expected> <actual>
    if [ "$2" = "$3" ]; then
        pass=$((pass + 1))
    else
        fail=$((fail + 1))
        printf 'FAIL %s\n  expected: %s\n  actual:   %s\n' "$1" "$2" "$3"
    fi
}

# source_env <shell> <clone> <config dir> <thread id or ""> [times to source], run in the current directory.
# Prints what sourcing printed, then RVA_AGENT, PATH, and the git author and committer, one per line.
source_env() {
    sh=$1 clone=$2 dir=$3 thread=$4 times=${5:-1}
    flag=; [ "$sh" = zsh ] && flag=-f
    env -i HOME="$tmp/home" PATH="$base_path" RVA_AGENT_CONFIG_DIR="$dir" ${thread:+CODEX_THREAD_ID=$thread} \
        "$sh" $flag -c '
            out=$(for i in $(seq '"$times"'); do . "$1/.agents/identity/shell-env.sh"; done 2>&1)
            # sourced again outside the subshell, so the exports reach this shell
            for i in $(seq '"$times"'); do . "$1/.agents/identity/shell-env.sh" > /dev/null 2>&1; done
            printf "output=%s\n" "$out"
            printf "RVA_AGENT=%s\n" "${RVA_AGENT-unset}"
            printf "PATH=%s\n" "$PATH"
            printf "AUTHOR=%s <%s>\n" "${GIT_AUTHOR_NAME-unset}" "${GIT_AUTHOR_EMAIL-unset}"
            printf "COMMITTER=%s <%s>\n" "${GIT_COMMITTER_NAME-unset}" "${GIT_COMMITTER_EMAIL-unset}"
        ' _ "$clone" 2>&1
}
run_in() {  # run_in <cwd> <args for source_env...>: shell-env.sh reads the working directory
    (cd "$1" && shift && source_env "$@")
}

unchanged="output=
RVA_AGENT=unset
PATH=$base_path
AUTHOR=unset <unset>
COMMITTER=unset <unset>"
codex="output=
RVA_AGENT=codex
PATH=$repo/.agents/identity/bin:$base_path
AUTHOR=rva-codex-bot[bot] <1+rva-codex-bot[bot]@users.noreply.github.com>
COMMITTER=rva-codex-bot[bot] <1+rva-codex-bot[bot]@users.noreply.github.com>"

for sh in "${shells[@]}"; do
    check "$sh: CODEX_THREAD_ID unset" "$unchanged" "$(run_in "$repo" "$sh" "$repo" "$cfg" "")"
    check "$sh: codex.env missing" "$unchanged" "$(run_in "$repo" "$sh" "$repo" "$tmp/nocfg" t1)"
    check "$sh: outside the clone" "$unchanged" "$(run_in "$tmp/outside" "$sh" "$repo" "$cfg" t1)"
    check "$sh: all three hold, at the root" "$codex" "$(run_in "$repo" "$sh" "$repo" "$cfg" t1)"
    check "$sh: all three hold, in a subdirectory" "$codex" \
        "$(run_in "$repo/.agents/identity" "$sh" "$repo" "$cfg" t1)"
    check "$sh: sourced twice, PATH once" "$codex" "$(run_in "$repo" "$sh" "$repo" "$cfg" t1 2)"
    check "$sh: no author recorded, prints nothing and keeps the human's author" "output=
RVA_AGENT=codex
PATH=$bare/.agents/identity/bin:$base_path
AUTHOR=unset <unset>
COMMITTER=unset <unset>" "$(run_in "$bare" "$sh" "$bare" "$cfg" t1)"
done

# The Claude Code hook writes the same lines to $CLAUDE_ENV_FILE as before ai-24, and its notes go to stdout.
hook() {  # hook <clone> <config dir> <env file or ""> -> stdout, then the env file's contents
    (cd "$1" && env -i HOME="$tmp/home" PATH="$base_path" RVA_AGENT_CONFIG_DIR="$2" ${3:+CLAUDE_ENV_FILE=$3} \
        bash .agents/hooks/agent-identity.sh claude <<< '{}')
    [ -n "$3" ] && [ -f "$3" ] && cat "$3"
    true
}
rm -f "$tmp/env1"
check "hook: claude, set up" "export RVA_AGENT=claude
export PATH=$repo/.agents/identity/bin:\"\$PATH\"
export GIT_AUTHOR_NAME=rva-claude-bot\\[bot\\] GIT_AUTHOR_EMAIL=2+rva-claude-bot\\[bot\\]@users.noreply.github.com GIT_COMMITTER_NAME=rva-claude-bot\\[bot\\] GIT_COMMITTER_EMAIL=2+rva-claude-bot\\[bot\\]@users.noreply.github.com" \
    "$(hook "$repo" "$cfg" "$tmp/env1")"
rm -f "$tmp/env2"
out=$(hook "$bare" "$cfg" "$tmp/env2")
check "hook: claude, no setup.sh: two notes on stdout" "2" "$(grep -c '^Agent identity:' <<< "$out")"
check "hook: no claude.env writes nothing" "" "$(hook "$repo" "$tmp/nocfg" "$tmp/env3")"
check "hook: no CLAUDE_ENV_FILE writes nothing" "" "$(hook "$repo" "$cfg" "")"
check "print: lines on stdout, notes on stderr" "export RVA_AGENT=codex" \
    "$(cd "$bare" && env -i HOME="$tmp/home" PATH="$base_path" RVA_AGENT_CONFIG_DIR="$cfg" \
        bash .agents/hooks/agent-identity.sh --print codex 2> /dev/null | head -1)"

echo "agent identity: $pass passed, $fail failed"
[ "$fail" -eq 0 ]
