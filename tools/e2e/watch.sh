#!/usr/bin/env bash
# Follows one E2E run: prints every "EKTEST <id> ..." line from dalamud.log, ends after "... done".
# Usage: tools/e2e/watch.sh <id> [timeoutMinutes] [--root 'E:\EkE2E'] [--since <time>]
#   (one line per event - suits the Monitor tool). --since: run start when the log has no line of <id> yet.
# Exit 0 = done, 2 = watch-timeout, 4 = the game crashed (processes under --root killed).
source "$(dirname "$0")/lib.sh"
id="${1:?usage: watch.sh <id> [timeoutMinutes] [--root <dir>] [--since <time>]}"
shift
timeout=600
if [[ $# -gt 0 && "$1" != --* ]]; then timeout="$1"; shift; fi
root='E:\EkE2E'
since=''
while [[ $# -gt 0 ]]; do
  case "$1" in
    --root) root="$2"; shift 2 ;;
    --since) since="$2"; shift 2 ;;
    *) echo "unknown option $1" >&2; exit 64 ;;
  esac
done

args=(-Id "$id" -TimeoutMinutes "$timeout" -InstallRoot "'$root'")
[[ -n "$since" ]] && args+=(-Since "'$since'")

eke2e_upload_tools
rc=0
# The PC's ssh shell is PowerShell and reports only 0/1 for a failed native command: pass the real code on.
ssh -o ConnectTimeout=10 "$EKE2E_HOST" "powershell -NoProfile -ExecutionPolicy Bypass -File $EKE2E_REMOTE_TOOLS\\tail-ektest.ps1 ${args[*]}; exit \$LASTEXITCODE" || rc=$?
if [[ $rc -eq 4 ]]; then
  echo "watch: the game crashed during run $id; processes under $root were killed, the config is still the E2E one" >&2
  exit 4
fi
exit "$rc"
