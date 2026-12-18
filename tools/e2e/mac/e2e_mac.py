"""Testable core of the Mac E2E runner (start.sh, watch.sh, restore.sh --live). Python 3 standard library only.

Mirrors the plugin: request fields of E2eRequest, state.json as E2eStateStore writes it (PascalCase keys,
kebab-case Phase), the EKTEST line format of E2eLogFormat.
"""
import argparse
import json
import os
import re
import select
import shutil
import subprocess
import sys
import time

from restore import RestoreError, map_windows_path

# Only what is Mac-specific; every other stage and ui part runs on the Windows gaming PC (tools/e2e/start.sh).
DEFAULT_STAGES = ["preconditions", "backup", "reset", "first-time", "ui:host-platform", "restore"]
DEFAULT_RELOAD_WAIT = 300
RELOAD_WAIT_MIN = 30
RELOAD_WAIT_MAX = 900
ENGINE_PORT = 8765
CLOSED_PHASES = ("finished", "aborted")
RELOAD_PROMPT = "reload Echokraut now"
GAME_CHECK_SECONDS = 5
ID_PATTERN = re.compile(r"^[A-Za-z0-9_-]+$")
PLUGIN_DLL = "Echokraut.dll"


def build_request(id_, remote_url=None, stages=None, reload_wait=DEFAULT_RELOAD_WAIT):
    if not ID_PATTERN.match(id_ or ""):
        raise ValueError(f"run id {id_!r} may only contain A-Z, a-z, 0-9, _ and -")
    if isinstance(reload_wait, bool) or not isinstance(reload_wait, int):
        raise ValueError(f"reloadWaitSeconds must be an integer, got {reload_wait!r}")
    if not RELOAD_WAIT_MIN <= reload_wait <= RELOAD_WAIT_MAX:
        raise ValueError(f"reloadWaitSeconds must be {RELOAD_WAIT_MIN}-{RELOAD_WAIT_MAX}, got {reload_wait}")
    stage_list = list(DEFAULT_STAGES) if stages is None else [s.strip() for s in stages if s.strip()]
    if not stage_list:
        raise ValueError("the stage list is empty")
    request = {"id": id_}
    if remote_url:
        request["remoteUrl"] = remote_url
    request["stages"] = stage_list
    request["reloadWaitSeconds"] = reload_wait
    return request


def parse_stages(text):
    return None if text is None else text.split(",")


def remote_url_from_config(config_path):
    try:
        with open(config_path, encoding="utf-8-sig") as f:
            return (json.load(f).get("remoteUrl") or "").strip()
    except (OSError, ValueError, AttributeError):
        return ""


def port_listener(lsof_output):
    """Process name of the first listener in `lsof -nP -iTCP:<port> -sTCP:LISTEN` output, else None."""
    for line in (lsof_output or "").splitlines():
        parts = line.split()
        if parts and parts[0] != "COMMAND":
            return parts[0]
    return None


def read_phase(e2e_dir):
    """(phase, error): phase None when there is no state.json."""
    path = os.path.join(e2e_dir, "state.json")
    if not os.path.exists(path):
        return None, None
    try:
        with open(path, encoding="utf-8-sig") as f:
            return str(json.load(f).get("Phase", "")), None
    except (OSError, ValueError, AttributeError) as ex:
        return None, f"state.json is unreadable ({ex})"


def refusal(e2e_dir, game_running, remote_url, port_busy, require_remote=True):
    """Why no request may be written now, or None. port_busy = the listener's process name or None."""
    if not game_running:
        return "the game is not running (start FFXIV through XIV on Mac and log in first)"
    phase, error = read_phase(e2e_dir)
    if error:
        return error
    if phase is not None and phase not in CLOSED_PHASES:
        return f"an E2E run is still open (state.json phase {phase}); follow it or restore first"
    if os.path.exists(os.path.join(e2e_dir, "request.json")):
        return "request.json is still pending: the plugin has not picked up the last request"
    if require_remote and not remote_url:
        return "remoteUrl is missing (EKE2E_CONFIG, key remoteUrl): the Mac run needs a remote engine"
    if port_busy:
        return f"port {ENGINE_PORT} is taken by {port_busy} on this Mac (Wine shares the loopback); stop it first"
    return None


def match(line, id_):
    """The EKTEST part of a log line of run id_, else None."""
    needle = f"EKTEST {id_} "
    i = line.find(needle)
    return None if i < 0 else line[i:].rstrip()


def is_done(line, id_):
    return re.search(rf"EKTEST {re.escape(id_)} done \d+/\d+/\d+(\s|$)", line) is not None


def is_reload_prompt(line):
    return RELOAD_PROMPT in line


def scan(lines, id_):
    """Catch-up over existing log lines: (matched EKTEST lines, done seen)."""
    found = []
    for line in lines:
        m = match(line, id_)
        if m is None:
            continue
        found.append(m)
        if is_done(m, id_):
            return found, True
    return found, False


def pending_reload(found):
    """True when the catch-up ends on a reload prompt: the run waits for a reload nobody answered yet."""
    return bool(found) and is_reload_prompt(found[-1])


def dev_dll_path(data_dir):
    """macOS path of the enabled Echokraut dev load location in dalamudConfig.json, or None."""
    try:
        with open(os.path.join(data_dir, "dalamudConfig.json"), encoding="utf-8-sig") as f:
            config = json.load(f)
    except (OSError, ValueError):
        return None
    locations = (config.get("DevPluginLoadLocations") or {}).get("$values") or []
    for loc in locations:
        path = loc.get("Path") or ""
        if loc.get("IsEnabled") and path.replace("/", "\\").lower().endswith("\\" + PLUGIN_DLL.lower()):
            try:
                return map_windows_path(path, data_dir)
            except RestoreError:
                return None
    return None


def recreate(path):
    """Deletes the DLL and writes it as a new file: the only change Dalamud's dev watcher sees under
    XIV on Mac (measured 2026-12-15; a touch, an overwrite or a rename back do not reload)."""
    tmp = path + ".e2e-reload"
    shutil.copy2(path, tmp)
    try:
        os.unlink(path)
    except OSError:
        os.unlink(tmp)
        raise
    try:
        shutil.copy2(tmp, path)
    except OSError:
        os.replace(tmp, path)
        raise
    os.unlink(tmp)


def on_reload_prompt(id_, dll):
    """Answers a reload prompt: recreate the DLL when its path is known, else ask the user."""
    if dll:
        try:
            recreate(dll)
            print(f"EKTEST {id_} watch reloaded {os.path.basename(dll)} (deleted + written as a new file)", flush=True)
            return
        except OSError as ex:
            print(f"EKTEST {id_} watch could not recreate the DLL ({ex}); reload Echokraut by hand", flush=True)
    notify(id_)


def notify(id_):
    script = f'display notification "Run {id_}: reload Echokraut now" with title "Echokraut E2E"'
    try:
        subprocess.run(["osascript", "-e", script], capture_output=True, timeout=10, check=False)
    except (OSError, subprocess.SubprocessError):
        pass  # a missing notification permission must not stop the watch


def game_running():
    return subprocess.run(["pgrep", "-f", r"ffxiv_dx11\.exe //"], capture_output=True, check=False).returncode == 0


def follow(stream, id_, timeout_minutes, dll=None, already=()):
    """Prints EKTEST lines of id_ from stream (tail -F). Exit code: 0 done, 2 timeout, 4 game gone.

    already: lines the catch-up printed; the tail starts before it, so its first lines may repeat them.
    """
    overlap = set(already)
    deadline = time.monotonic() + timeout_minutes * 60
    next_check = time.monotonic() + GAME_CHECK_SECONDS
    buf = b""
    fd = stream.fileno()
    while True:
        now = time.monotonic()
        if now >= deadline:
            print(f"EKTEST {id_} watch-timeout after {timeout_minutes} min", flush=True)
            return 2
        if now >= next_check:
            if not game_running():
                print(f"EKTEST {id_} game-gone: the game process ended; restore with tools/e2e/mac/restore.sh", flush=True)
                return 4
            next_check = now + GAME_CHECK_SECONDS
        ready, _, _ = select.select([fd], [], [], max(0.0, min(next_check, deadline) - now))
        if not ready:
            continue
        chunk = os.read(fd, 65536)
        if not chunk:
            print(f"EKTEST {id_} watch: the log tail ended", file=sys.stderr, flush=True)
            return 2
        buf += chunk
        *lines, buf = buf.split(b"\n")
        for raw in lines:
            m = match(raw.decode("utf-8", errors="replace"), id_)
            if m is None:
                continue
            if m in overlap:
                continue
            overlap = set()
            print(m, flush=True)
            if is_done(m, id_):
                return 0
            if is_reload_prompt(m):
                on_reload_prompt(id_, dll)


def _read_lines(path):
    try:
        with open(path, encoding="utf-8", errors="replace") as f:
            return f.read().splitlines()
    except OSError:
        return []


def main(argv=None):
    p = argparse.ArgumentParser(prog="e2e_mac.py")
    sub = p.add_subparsers(dest="cmd", required=True)

    c = sub.add_parser("check")
    c.add_argument("--e2e-dir", required=True)
    c.add_argument("--game-running", type=int, choices=(0, 1), required=True)
    c.add_argument("--remote-url", default="")
    c.add_argument("--lsof-output", default="")
    c.add_argument("--no-remote-needed", action="store_true")

    r = sub.add_parser("request")
    r.add_argument("--out", required=True)
    r.add_argument("--id", required=True)
    r.add_argument("--remote-url", default="")
    r.add_argument("--stages")
    r.add_argument("--reload-wait", default=str(DEFAULT_RELOAD_WAIT))

    u = sub.add_parser("remote-url")
    u.add_argument("--config", required=True)

    f = sub.add_parser("follow")
    f.add_argument("--id", required=True)
    f.add_argument("--timeout-minutes", type=int, default=600)
    f.add_argument("--since-log")
    f.add_argument("--dll")

    d = sub.add_parser("dev-dll")
    d.add_argument("--data", required=True)

    rl = sub.add_parser("reload")
    rl.add_argument("--data", required=True)

    a = p.parse_args(argv)
    if a.cmd == "check":
        reason = refusal(a.e2e_dir, a.game_running == 1, a.remote_url, port_listener(a.lsof_output),
                         require_remote=not a.no_remote_needed)
        if reason:
            print(f"refused: {reason}", file=sys.stderr)
            return 1
        return 0
    if a.cmd == "request":
        try:
            wait = int(a.reload_wait) if re.fullmatch(r"-?\d+", a.reload_wait) else a.reload_wait
            req = build_request(a.id, a.remote_url or None, parse_stages(a.stages), wait)
        except ValueError as ex:
            print(f"refused: {ex}", file=sys.stderr)
            return 64
        with open(a.out, "w", encoding="utf-8") as fh:
            json.dump(req, fh, indent=2)
        return 0
    if a.cmd == "remote-url":
        print(remote_url_from_config(a.config))
        return 0
    if a.cmd == "dev-dll":
        path = dev_dll_path(a.data)
        if not path:
            print("refused: no enabled Echokraut dev load location in dalamudConfig.json", file=sys.stderr)
            return 1
        print(path)
        return 0
    if a.cmd == "reload":
        path = dev_dll_path(a.data)
        if not path or not os.path.isfile(path):
            print(f"refused: dev DLL not found ({path})", file=sys.stderr)
            return 1
        recreate(path)
        print(f"reloaded {path} (deleted + written as a new file)")
        return 0
    found = []
    if a.since_log:
        found, done = scan(_read_lines(a.since_log), a.id)
        for line in found:
            print(line, flush=True)
        if done:
            return 0
        if pending_reload(found):
            on_reload_prompt(a.id, a.dll)
    return follow(sys.stdin, a.id, a.timeout_minutes, a.dll, found)


if __name__ == "__main__":
    sys.exit(main())
