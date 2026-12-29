# Shows commands that take a while in Finishbell. Loaded from ~/.bashrc; switch it off in Finishbell > Settings > Connections.
# It passes each command line you run to one small helper, on this PC only. Set FINISHBELL_NO_TRACK=1 to skip a window.
case $- in *i*) ;; *) return 0 ;; esac
if [ -z "$__mw_exe" ] && [ -z "$FINISHBELL_NO_TRACK" ] && [ -t 0 ] && [ -t 1 ] && [ "${BASH_VERSINFO[0]}" -ge 5 ]; then
  __mw_exe="$(cd "$(dirname "${BASH_SOURCE[0]}")/../bin" 2>/dev/null && pwd)/finishbell.exe"
  if [ -x "$__mw_exe" ]; then
    __mw_ran=0; __mw_none=
    exec {__mw_fd}> >(exec "$__mw_exe" shell "$(cat "/proc/$$/winpid" 2>/dev/null)" >/dev/null 2>&1)
    # Writing happens in a subshell: if the helper is gone, the broken pipe ends that and not your shell.
    __mw_pre() { local c; c="$(HISTTIMEFORMAT= history 1)"; printf 'D %s\nR %s\n' "$PWD" "${c//$'\n'/ }" >&"$__mw_fd"; } 2>/dev/null
    __mw_post() { local c=$?; if [ "$__mw_ran" = 1 ]; then __mw_ran=0; (printf 'E %s\n' "$c" >&"$__mw_fd") 2>/dev/null; fi; return "$c"; }
    PS0="${PS0}"'$(__mw_pre)${__mw_none:$((__mw_ran=1,0)):0}'
    if [[ "$(declare -p PROMPT_COMMAND 2>/dev/null)" == "declare -a"* ]]; then PROMPT_COMMAND=(__mw_post "${PROMPT_COMMAND[@]}")
    else PROMPT_COMMAND="__mw_post${PROMPT_COMMAND:+; $PROMPT_COMMAND}"; fi
    if [ -n "$FINISHBELL_AGAIN" ]; then
      # You chose to run this again after a restart: it runs once, before the first prompt, and lands in the history.
      __mw_line="$(printf %s "$FINISHBELL_AGAIN" | base64 -d)"; unset FINISHBELL_AGAIN
      __mw_again() { [ -n "$__mw_line" ] || return 0; local l="$__mw_line"; __mw_line=; history -s -- "$l"; printf '$ %s\n' "$l"; __mw_pre; eval "$l"; local c=$?; __mw_ran=1; return "$c"; }
      if [[ "$(declare -p PROMPT_COMMAND)" == "declare -a"* ]]; then PROMPT_COMMAND=(__mw_again "${PROMPT_COMMAND[@]}"); else PROMPT_COMMAND="__mw_again; $PROMPT_COMMAND"; fi
    fi
  fi
fi
