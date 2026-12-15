#!/usr/bin/env bash
# Follows one E2E run on XIV on Mac: prints every "EKTEST <id> ..." line of dalamud.log, ends after "... done".
# Usage: tools/e2e/mac/watch.sh <id> [timeoutMinutes] [--since]
#   (one line per event - suits the Monitor tool). --since: scan the existing log first (catch-up), exit 0
#   when the run is already done. A reload prompt is answered by deleting the dev DLL and writing it as a new
#   file (Dalamud's watcher sees nothing else under XIV on Mac); without a dev load location it notifies instead.
#   A game restart rotates dalamud.log: start a new watch with --since afterwards.
# Exit 0 = done, 2 = watch-timeout, 4 = the game process ended (restore with tools/e2e/mac/restore.sh).
source "$(dirname "$0")/lib.sh"
id="${1:?usage: watch.sh <id> [timeoutMinutes] [--since]}"
shift
timeout=600
if [[ $# -gt 0 && "$1" != --* ]]; then timeout="$1"; shift; fi
since=0
while [[ $# -gt 0 ]]; do
  case "$1" in
    --since) since=1; shift ;;
    *) echo "unknown option $1" >&2; exit 64 ;;
  esac
done

eke2e_require_data
tmp="$(mktemp -d)"
mkfifo "$tmp/log"
tail -n0 -F "$EKE2E_MAC_LOG" >"$tmp/log" 2>/dev/null &
tail_pid=$!
trap 'kill "$tail_pid" 2>/dev/null || true; wait "$tail_pid" 2>/dev/null || true; rm -rf "$tmp"' EXIT

args=(follow --id "$id" --timeout-minutes "$timeout")
dll="$(eke2e_py dev-dll --data "$EKE2E_MAC_DATA" 2>/dev/null || true)"
[[ -n "$dll" ]] && args+=(--dll "$dll")
[[ $since == 1 ]] && args+=(--since-log "$EKE2E_MAC_LOG")
rc=0
eke2e_py "${args[@]}" <"$tmp/log" || rc=$?
exit "$rc"
