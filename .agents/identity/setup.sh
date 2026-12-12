#!/usr/bin/env bash
# One-time setup of an agent tool's GitHub App identity in this clone (.agents/identity/README.md).
#
# Usage: .agents/identity/setup.sh <agent>     (claude, codex, copilot, ...)
#
#   1. Checks ~/.config/rva-agent/<agent>.env and mints a token with it (app-token).
#   2. Makes .agents/identity/git-credential-rva this repo's only credential helper (local git config), recording
#      the helper it replaces in rva.fallbackHelper. Pushes from a human's shell still use that helper.
#   3. Looks up the app's bot user and records it as the agent's commit author (rva.<agent>.authorName and
#      rva.<agent>.authorEmail, local git config), which .agents/hooks/agent-identity.sh reads.
#   4. Shows who gh is as the agent, and how a session gets the identity: for Codex, the ~/.zshenv line that sources
#      .agents/identity/shell-env.sh; for tools without a SessionStart hook, the variables to start them with
#      (Claude Code gets them from .agents/hooks/agent-identity.sh).
# Safe to run again.

set -euo pipefail

agent=${1:?usage: setup.sh <agent>}
root=$(git rev-parse --show-toplevel)
dir="$root/.agents/identity"
helper='!"$(git rev-parse --show-toplevel)/.agents/identity/git-credential-rva"'

echo "1. App token for $agent"
"$dir/app-token" "$agent" > /dev/null
echo "   ok"

echo "2. Credential helper"
if ! git config --local --get rva.fallbackHelper > /dev/null 2>&1; then
    previous=''
    while IFS= read -r h; do
        [ -n "$h" ] && [ "$h" != "$helper" ] && previous=$h
    done < <(git config --get-all credential.helper 2>/dev/null || true)
    git config --local rva.fallbackHelper "${previous:-osxkeychain}"
fi
git config --local --unset-all credential.helper 2>/dev/null || true
git config --local --add credential.helper ''
git config --local --add credential.helper "$helper"
echo "   credential.helper -> git-credential-rva; fallback: $(git config --local --get rva.fallbackHelper)"

echo "3. Commit author"
# The app's bot user (login and numeric ID) from the token, with curl: gh cannot verify TLS in the Claude Code sandbox.
bot=$("$dir/app-token" "$agent" | sed 's/^/Authorization: Bearer /' | curl -sS --max-time 20 -X POST -H @- \
    -d '{"query":"{viewer{login databaseId}}"}' https://api.github.com/graphql |
    python3 -c 'import json, sys; v = json.load(sys.stdin)["data"]["viewer"]; print(v["login"]); print(v["databaseId"])') \
    || { echo "   could not look up the app's bot user" >&2; exit 1; }
bot_login=${bot%%$'\n'*}
bot_id=${bot#*$'\n'}
git config --local "rva.$agent.authorName" "$bot_login"
git config --local "rva.$agent.authorEmail" "$bot_id+$bot_login@users.noreply.github.com"
echo "   $agent commits: $(git config --local "rva.$agent.authorName") <$(git config --local "rva.$agent.authorEmail")>"

echo "4. Check"
login=$(RVA_AGENT=$agent PATH="$dir/bin:$PATH" gh api graphql -f query='{viewer{login}}' --jq .data.viewer.login \
    2>/dev/null || true)
echo "   gh as $agent is: ${login:-unknown (gh failed; inside the Claude Code sandbox gh cannot verify TLS)}"
echo
if [ "$agent" = codex ]; then
    echo "For Codex, add this line to ~/.zshenv and start a new Codex session:"
    echo "   [ -r '$dir/shell-env.sh' ] && . '$dir/shell-env.sh'"
    exit 0
fi
echo "For tools without a SessionStart hook, start them with:"
echo "   RVA_AGENT=$agent PATH=\"$dir/bin:\$PATH\" \\"
echo "   GIT_AUTHOR_NAME='$bot_login' GIT_AUTHOR_EMAIL='$bot_id+$bot_login@users.noreply.github.com' \\"
echo "   GIT_COMMITTER_NAME='$bot_login' GIT_COMMITTER_EMAIL='$bot_id+$bot_login@users.noreply.github.com'"
