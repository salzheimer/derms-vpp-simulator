#!/usr/bin/env bash
# An agent session runs gh and pushes to GitHub as the tool's GitHub App, not as the human
# (.agents/identity/README.md).
#
# Usage: agent-identity.sh <agent>           SessionStart hook; .claude/settings.json registers `agent-identity.sh claude`
#        agent-identity.sh --print <agent>   print the same export lines on stdout instead (.agents/identity/shell-env.sh
#                                            evals them for Codex, which has no session-start environment)
#
# When ~/.config/rva-agent/<agent>.env exists, it writes the export lines: RVA_AGENT=<agent>, .agents/identity/bin
# first on PATH, so `gh` is the wrapper, and the app's bot as the commit author and committer (GIT_AUTHOR_* and
# GIT_COMMITTER_*, from rva.<agent>.authorName and authorEmail, which setup.sh records). .githooks/commit-msg then
# adds the human as a Co-Authored-By trailer. As a hook, the lines are appended to $CLAUDE_ENV_FILE (read before each
# of the session's shell commands) and notes about a missing setup go to stdout, which the session sees. With
# --print, the lines go to stdout and the notes to stderr. On a machine without that config it writes nothing, and
# the session keeps the human's identity. Always exits 0.

mode=hook
if [ "${1:-}" = "--print" ]; then
    mode=print
    shift
fi
agent=${1:-}
[ "$mode" = hook ] && { cat > /dev/null 2>&1 || true; }   # the hook input is not needed
[ -n "$agent" ] || exit 0
[ -r "${RVA_AGENT_CONFIG_DIR:-$HOME/.config/rva-agent}/$agent.env" ] || exit 0
[ "$mode" = print ] || [ -n "${CLAUDE_ENV_FILE:-}" ] || exit 0

emit() {
    if [ "$mode" = print ]; then cat; else cat >> "$CLAUDE_ENV_FILE"; fi
}
note() {
    if [ "$mode" = print ]; then echo "$*" >&2; else echo "$*"; fi
}

bin_dir=$(cd "$(dirname "$0")/../identity/bin" && pwd) || exit 0
printf 'export RVA_AGENT=%q\nexport PATH=%q:"$PATH"\n' "$agent" "$bin_dir" | emit

author_name=$(git config --get "rva.$agent.authorName" 2>/dev/null) || author_name=''
author_email=$(git config --get "rva.$agent.authorEmail" 2>/dev/null) || author_email=''
if [ -n "$author_name" ] && [ -n "$author_email" ]; then
    printf 'export GIT_AUTHOR_NAME=%q GIT_AUTHOR_EMAIL=%q GIT_COMMITTER_NAME=%q GIT_COMMITTER_EMAIL=%q\n' \
        "$author_name" "$author_email" "$author_name" "$author_email" | emit
else
    note "Agent identity: commits are still authored as the human until a human runs" \
         ".agents/identity/setup.sh $agent, which records the $agent app's bot as the commit author."
fi

if ! git config --get rva.fallbackHelper > /dev/null 2>&1; then
    note "Agent identity: gh runs as the $agent GitHub App, but git pushes still use the human's login until" \
         "a human runs .agents/identity/setup.sh $agent."
fi
exit 0
