#!/usr/bin/env bash
# Restores the real Echokraut config on XIV on Mac after an E2E run.
# Usage: tools/e2e/mac/restore.sh [--live]
#   (none)  game closed: restore.py checks every backup file against manifest.json, then puts
#           Echokraut.json and Echokraut/ back (selftest/ kept) and deletes state.json.
#   --live  game keeps running: submits a request with only the opt-in stage "restore" (the plugin checks
#           the backup and reloads itself onto the real config; the watch answers the reload prompt), then follows
#           it until "done". If it fails, close the game and use the plain form.
source "$(dirname "$0")/lib.sh"
eke2e_require_data

case "${1:-}" in
  --live)
    id="restore-$(date +%Y%m%d-%H%M%S)"
    eke2e_check --no-remote-needed || exit 1
    tmp="$(mktemp)"
    trap 'rm -f "$tmp"' EXIT
    eke2e_py request --out "$tmp" --id "$id" --stages restore --reload-wait 300
    eke2e_submit "$tmp"
    echo "$id"
    "$EKE2E_MAC_TOOLS/watch.sh" "$id" 15
    ;;
  "")
    if game_running; then echo "refused: the game is running - close it first, or use --live" >&2; exit 1; fi
    python3 -B "$EKE2E_MAC_TOOLS/restore.py" "$EKE2E_MAC_DATA"
    ;;
  *) echo "unknown option $1" >&2; exit 64 ;;
esac
