# Shared by the Mac runner scripts (start.sh / watch.sh / fetch-report.sh / restore.sh). Sourced, not run.
# EKE2E_MAC_DATA: the XIV on Mac data folder (default $HOME/Library/Application Support/XIV on Mac).
# EKE2E_CONFIG: same file and key as tools/e2e/lib.sh ({ "remoteUrl": "https://..." }, in no repo).
set -euo pipefail
EKE2E_MAC_TOOLS="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
EKE2E_MAC_DATA="${EKE2E_MAC_DATA:-$HOME/Library/Application Support/XIV on Mac}"
EKE2E_MAC_E2E_DIR="$EKE2E_MAC_DATA/pluginConfigs/Echokraut-e2e"
EKE2E_MAC_LOG="$EKE2E_MAC_DATA/logs/dalamud.log"
EKE2E_CONFIG="${EKE2E_CONFIG:-$HOME/.config/echokraut-e2e.json}"
EKE2E_PORT=8765

eke2e_py() { python3 -B "$EKE2E_MAC_TOOLS/e2e_mac.py" "$@"; }

# The plain process name also matches Dalamud's crash handler (measured); the game's own command line has " //".
game_running() { pgrep -f 'ffxiv_dx11\.exe //' >/dev/null; }

eke2e_require_data() {
  [[ -d "$EKE2E_MAC_DATA" ]] || { echo "refused: XIV on Mac data folder not found: $EKE2E_MAC_DATA (set EKE2E_MAC_DATA)" >&2; exit 65; }
}

# eke2e_check [--no-remote-needed]: refuses (exit 1) unless a request may be written now.
eke2e_check() {
  local running=0 listeners
  game_running && running=1
  listeners="$(lsof -nP -iTCP:"$EKE2E_PORT" -sTCP:LISTEN 2>/dev/null || true)"
  eke2e_py check --e2e-dir "$EKE2E_MAC_E2E_DIR" --game-running "$running" \
    --remote-url "${EKE2E_REMOTE_URL:-}" --lsof-output "$listeners" "$@"
}

# eke2e_submit <request file>: the plugin polls request.json, so it only ever sees a complete file.
eke2e_submit() {
  mkdir -p "$EKE2E_MAC_E2E_DIR"
  cp "$1" "$EKE2E_MAC_E2E_DIR/request.json.upload"
  mv "$EKE2E_MAC_E2E_DIR/request.json.upload" "$EKE2E_MAC_E2E_DIR/request.json"
}
