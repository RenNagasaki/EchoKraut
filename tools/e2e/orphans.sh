#!/usr/bin/env bash
# Lists processes still running from the E2E install root on the gaming PC (read-only without --kill).
# Usage: tools/e2e/orphans.sh [--root 'E:\EkE2E'] [--kill]   exit 0 = none left, 1 = some left (listed).
# --kill ends the listed process trees (nothing outside them) and waits up to 10 s.
source "$(dirname "$0")/lib.sh"

root='E:\EkE2E'
kill=''
while [[ $# -gt 0 ]]; do
  case "$1" in
    --root) root="$2"; shift 2 ;;
    --kill) kill='-Kill'; shift ;;
    *) echo "unknown option $1" >&2; exit 64 ;;
  esac
done

eke2e_upload_tools
eke2e_ps orphans.ps1 -InstallRoot "'$root'" $kill
