# Agent identity for Codex (.agents/identity/README.md). Sourced, never run: the human adds this line to ~/.zshenv,
# which zsh reads for every shell, including each command Codex runs, sandboxed or escalated:
#
#   [ -r <this clone>/.agents/identity/shell-env.sh ] && . <this clone>/.agents/identity/shell-env.sh
#
# When all three hold, it exports what .agents/hooks/agent-identity.sh gives a Claude Code session (RVA_AGENT=codex,
# .agents/identity/bin first on PATH, the rva-codex-bot app's bot as commit author and committer):
#   * CODEX_THREAD_ID is set (Codex sets it in every command it runs);
#   * ${RVA_AGENT_CONFIG_DIR:-~/.config/rva-agent}/codex.env exists;
#   * the working directory is inside this clone.
# Otherwise it changes nothing and prints nothing. Works when sourced by zsh or bash.

[ -n "${CODEX_THREAD_ID:-}" ] || return 0
[ -r "${RVA_AGENT_CONFIG_DIR:-$HOME/.config/rva-agent}/codex.env" ] || return 0

if [ -n "${ZSH_VERSION:-}" ]; then
    _rva_src=${(%):-%x}
else
    _rva_src=${BASH_SOURCE[0]:-}
fi
_rva_root=$(cd "$(dirname "$_rva_src")/../.." 2>/dev/null && pwd -P) || _rva_root=''
_rva_pwd=$(pwd -P 2>/dev/null) || _rva_pwd=$PWD

if [ -n "$_rva_root" ]; then
    case "$_rva_pwd/" in
        "$_rva_root"/*)
            # A nested shell inherits the exports; adding them again would only grow PATH.
            case "${RVA_AGENT:-}::$PATH:" in
                "codex:"*":$_rva_root/.agents/identity/bin:"*) ;;
                *) eval "$(cd "$_rva_root" && bash .agents/hooks/agent-identity.sh --print codex 2>/dev/null)" ;;
            esac
            ;;
    esac
fi
unset _rva_src _rva_root _rva_pwd
return 0
