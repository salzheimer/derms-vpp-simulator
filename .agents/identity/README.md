# Agent identity

Agents push branches and open pull requests as a GitHub App, one per tool, never as the human. GitHub never lets an author approve their own pull request, and the `main` ruleset (`.github/rulesets/main.json`) requires one approval from a code owner (`.github/CODEOWNERS`, the human), so nothing an agent opens can merge until the human approves it. The rules this serves are in `.ai/rules/agent-workflow.md`, "Validation and Enforcement".

| Tool | GitHub App | Status |
|---|---|---|
| Claude Code | `rva-claude-bot` (author `rva-claude-bot[bot]`) | Set up: the SessionStart hook in `.claude/settings.json` |
| Codex | `rva-codex-bot` (author `rva-codex-bot[bot]`) | Set up: `.agents/identity/shell-env.sh`, sourced from the human's `~/.zshenv` |
| Copilot agent mode (local) | — | Not set up. The cloud Copilot coding agent has its own GitHub identity and needs no app |

## How it works

- `.agents/identity/app-token <agent>` prints an installation token for the tool's app. It reads `~/.config/rva-agent/<agent>.env` (outside the repo), signs a JWT with the app's private key, exchanges it at `api.github.com`, and caches the token in `.git/rva-agent/` until 5 minutes before it expires (tokens last an hour).
- `.agents/identity/bin/gh` is a `gh` wrapper. With `RVA_AGENT` set it runs the real `gh` with `GH_TOKEN` set to the app's token; with it unset it runs the real `gh` unchanged. If there is no token it stops with an error: it never falls back to the human's login.
- `.agents/identity/git-credential-rva` is the repo's git credential helper. With `RVA_AGENT` set it answers for `https://github.com` with the app's token (or `quit=1` when there is none) and never stores the token in the keychain. Otherwise it passes the request to the helper it replaced (`git config rva.fallbackHelper`).
- `.agents/hooks/agent-identity.sh` is a SessionStart hook. In a Claude Code session on a machine with the config, it sets `RVA_AGENT=claude`, puts `.agents/identity/bin` first on `PATH`, and sets the app's bot as commit author and committer (`GIT_AUTHOR_*`, `GIT_COMMITTER_*`) for the session's shell commands. Elsewhere it does nothing. It takes effect in sessions started after it is registered.
- `.agents/identity/shell-env.sh` does the same for Codex, which has no session-start environment: its SessionStart hook output is model context only, and `shell_environment_policy.set` in `config.toml` takes literal values. The human sources it from `~/.zshenv`, which zsh reads for every shell, including each command Codex runs, sandboxed or escalated. When `CODEX_THREAD_ID` is set (Codex sets it in every command), `~/.config/rva-agent/codex.env` exists, and the working directory is inside this clone, it evals `agent-identity.sh --print codex`: the hook's own export lines. Otherwise it changes nothing and prints nothing, so the human's terminal and Claude Code sessions are unchanged. Nothing goes in `.codex/config.toml`, which every clone reads.
- `.githooks/commit-msg` adds the human (`git config user.name` and `user.email`) as a `Co-Authored-By` trailer when `RVA_AGENT` is set and the author is not the human.

## Commit authors

A commit's author is whoever wrote the change. A human's own commits keep the human's git author, unchanged. An agent's commits are authored and committed by its app's bot, `<bot user ID>+<app>[bot]@users.noreply.github.com`, with the human as a `Co-Authored-By` trailer; for Claude Code, `rva-claude-bot[bot]`. `setup.sh` looks up the bot user and records it in local git config (`rva.<agent>.authorName`, `rva.<agent>.authorEmail`). Pushes and GitHub actions (pull requests, comments) are the app's too. GitHub lists a bot as the pull request's author but never under Participants, which holds user accounts only.

## Setting up a tool

1. Create a GitHub App on the human's account (Settings, Developer settings, GitHub Apps): webhook off; repository permissions Contents, Pull requests, and Workflows read and write, Actions and Checks read-only; installable only on this account. Install it on this repository only.
2. Generate a private key. Keep it outside the repo with mode 600, for example in `~/.config/rva-agent/`.
3. Write `~/.config/rva-agent/<agent>.env`:

   ```
   APP_ID=<the app's ID>
   INSTALLATION_ID=<from the installation's settings URL>
   PRIVATE_KEY=~/.config/rva-agent/<key file>.pem
   ```

4. Run `.agents/identity/setup.sh <agent>` once per clone. It checks the token, registers the credential helper, records the app's bot as the agent's commit author, and shows the app `gh` reaches. `git config core.hooksPath .githooks` must be set too, for the co-author trailer.
5. Start the tool's sessions with `RVA_AGENT=<agent>` and `.agents/identity/bin` first on `PATH`. Claude Code: the SessionStart hook does it. Codex: add `[ -r <clone>/.agents/identity/shell-env.sh ] && . <clone>/.agents/identity/shell-env.sh` to `~/.zshenv`, with the clone's absolute path, and start a new Codex session. In a session, `gh api graphql -f query='{viewer{login}}'` prints the app's bot login.

## Limits

- This is about which identity GitHub sees, not a sandbox between agents and the human. The app keys and the human's own credentials are on the same machine, and an agent that goes looking can use either. The ruleset is the gate: with the admin role's pull-request-only bypass, the human can merge their own pull requests, and the agent hook (`.agents/hooks/guard-git.py`) blocks agents from merging or approving.
- The app token can approve a pull request. A code owner's approval is required, so an app approval never counts, and the agent hook blocks approvals.
- Inside the Claude Code sandbox, `gh` itself fails TLS verification; the `gh pr` commands excluded from the sandbox in `.claude/settings.json` run outside it. Minting runs with `curl`, which works in the sandbox with `api.github.com` allowed.
