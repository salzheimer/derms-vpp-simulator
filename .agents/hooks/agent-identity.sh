#!/usr/bin/env bash
# SessionStart hook: an agent session runs gh and pushes to GitHub as the tool's GitHub App, not as the human
# (.agents/identity/README.md).
#
# Usage: agent-identity.sh <agent>     registered by .claude/settings.json as `agent-identity.sh claude`
#
# When ~/.config/rva-agent/<agent>.env exists, appends to $CLAUDE_ENV_FILE (read before each of the session's shell
# commands): RVA_AGENT=<agent>, and .agents/identity/bin first on PATH, so `gh` is the wrapper. On a machine
# without that config it does nothing, and the session keeps the human's identity. Always exits 0.

agent=${1:-}
cat > /dev/null 2>&1 || true   # the hook input is not needed
[ -n "$agent" ] || exit 0
[ -r "${RVA_AGENT_CONFIG_DIR:-$HOME/.config/rva-agent}/$agent.env" ] || exit 0
[ -n "${CLAUDE_ENV_FILE:-}" ] || exit 0

bin_dir=$(cd "$(dirname "$0")/../identity/bin" && pwd) || exit 0
printf 'export RVA_AGENT=%q\nexport PATH=%q:"$PATH"\n' "$agent" "$bin_dir" >> "$CLAUDE_ENV_FILE"

if ! git config --get rva.fallbackHelper > /dev/null 2>&1; then
    echo "Agent identity: gh runs as the $agent GitHub App, but git pushes still use the human's login until" \
         "a human runs .agents/identity/setup.sh $agent."
fi
exit 0
