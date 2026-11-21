#!/usr/bin/env bash
# Restores the real Echokraut config on the gaming PC after an E2E run (runs restore-latest.ps1 there).
# The game, the launcher and Dalamud must be closed - the PC-side script refuses otherwise.
# Usage: tools/e2e/restore.sh [--install-shortcut]   (--install-shortcut: only (re)create the Start-menu entry)
source "$(dirname "$0")/lib.sh"

eke2e_upload_tools
if [[ "${1:-}" == "--install-shortcut" ]]; then
  eke2e_ps install-restore-shortcut.ps1
else
  eke2e_ps restore-latest.ps1 -NoPause
fi
