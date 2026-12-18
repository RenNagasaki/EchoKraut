#!/usr/bin/env bash
# Copies e2e-<id>.json from the XIV on Mac E2E folder to .claude/e2e-reports/ (local, gitignored) and prints a summary.
# Usage: tools/e2e/mac/fetch-report.sh <id>
source "$(dirname "$0")/lib.sh"
id="${1:?usage: fetch-report.sh <id>}"
src="$EKE2E_MAC_E2E_DIR/e2e-$id.json"
[[ -f "$src" ]] || { echo "no report: $src" >&2; exit 1; }
out_dir="$(cd "$EKE2E_MAC_TOOLS/../../.." && pwd)/.claude/e2e-reports"
mkdir -p "$out_dir"
out="$out_dir/e2e-$id.json"
cp "$src" "$out"
python3 "$EKE2E_MAC_TOOLS/../report_summary.py" "$out"
