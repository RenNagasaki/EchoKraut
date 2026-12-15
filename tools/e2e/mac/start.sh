#!/usr/bin/env bash
# Starts an in-game E2E run on XIV on Mac (plan docs/plans/ingame-e2e.md): local refusals, then the request.
# Usage: tools/e2e/mac/start.sh [--id ID] [--stages a,b] [--reload-wait S]
#   --stages      default preconditions,backup,reset,first-time,ui:host-platform,restore: only the Mac-specific
#                 checks; the rest runs on the Windows gaming PC (tools/e2e/start.sh). Any stage or ui:<part> may be
#                 listed; plain ui runs every ui part.
#   --reload-wait seconds the plugin waits for each reload (30-900, default 300); watch.sh answers
#                 every "reload Echokraut now" by recreating the dev DLL (reload.sh does it by hand).
# Refuses when the game is not running, a run is open, request.json is pending, remoteUrl is missing
# ($EKE2E_CONFIG) or port 8765 is taken on this Mac. Prints the run id on the last line;
# follow it with tools/e2e/mac/watch.sh <id>.
source "$(dirname "$0")/lib.sh"

id="$(date +%Y%m%d-%H%M%S)"; stages=""; reload_wait=300
while [[ $# -gt 0 ]]; do
  case "$1" in
    --id) id="$2"; shift 2 ;;
    --stages) stages="$2"; shift 2 ;;
    --reload-wait) reload_wait="$2"; shift 2 ;;
    *) echo "unknown option $1" >&2; exit 64 ;;
  esac
done

eke2e_require_data
EKE2E_REMOTE_URL="$(eke2e_py remote-url --config "$EKE2E_CONFIG")"
eke2e_check || exit 1

tmp="$(mktemp)"
trap 'rm -f "$tmp"' EXIT
args=(--out "$tmp" --id "$id" --remote-url "$EKE2E_REMOTE_URL" --reload-wait "$reload_wait")
[[ -n "$stages" ]] && args+=(--stages "$stages")
eke2e_py request "${args[@]}"
eke2e_submit "$tmp"
echo "$id"
