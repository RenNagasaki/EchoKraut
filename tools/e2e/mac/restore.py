"""Offline restore of the real Echokraut config on XIV on Mac (game closed). Python 3 standard library only.

Mirrors restore.ps1 (E2eRestoreScript) and the checks of E2eStartupReset.VerifiedBackup: every backup file
is checked before anything changes, then Echokraut.json and Echokraut/ (selftest/ kept) are replaced from the
backup, every copy re-hashed, and state.json deleted.
Usage: restore.py <XIV on Mac data folder>
Exit 0 = restored or nothing to do, 2 = backup unusable (nothing changed), 3 = a restored file differs.
"""
import hashlib
import json
import os
import shutil
import sys

SELFTEST = "selftest"


class RestoreError(Exception):
    def __init__(self, message, code):
        super().__init__(message)
        self.code = code


def map_windows_path(path, data_dir):
    """Wine path of the backup -> macOS path: Z:\\ is /, C:\\ is the prefix's drive_c."""
    if len(path) < 3 or path[1] != ":" or path[2] not in "\\/":
        raise RestoreError(f"BackupDir {path!r} is not a drive path", 2)
    rest = path[3:].replace("\\", "/")
    drive = path[0].upper()
    if drive == "Z":
        return "/" + rest
    if drive == "C":
        return os.path.join(data_dir, "wineprefix", "drive_c", rest)
    raise RestoreError(f"BackupDir {path!r} is on drive {drive}:, only Z: and C: are mapped", 2)


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def _load_json(path, what):
    try:
        with open(path, encoding="utf-8-sig") as f:
            return json.load(f)
    except (OSError, ValueError) as ex:
        raise RestoreError(f"{what} is unreadable: {ex}", 2)


def verified_files(backup_dir, configs_dir):
    """[(source, target, sha256)] for every manifest entry, each backup file checked against its hash."""
    if not os.path.isdir(backup_dir):
        raise RestoreError(f"backup folder {backup_dir} not found", 2)
    manifest_path = os.path.join(backup_dir, "manifest.json")
    if not os.path.isfile(manifest_path):
        raise RestoreError(f"manifest.json missing in {backup_dir}", 2)
    manifest = _load_json(manifest_path, "manifest.json")
    entries = manifest.get("files") if isinstance(manifest, dict) else None
    if not isinstance(entries, list):
        raise RestoreError("manifest.json has no files list", 2)
    root = os.path.normpath(os.path.abspath(configs_dir))
    files = []
    for entry in entries:
        rel = str(entry.get("path", "")).replace("\\", "/")
        expected = str(entry.get("sha256", ""))
        rooted = rel.startswith("/") or (len(rel) > 1 and rel[1] == ":")
        target = os.path.normpath(os.path.join(root, rel))
        if not rel or rooted or not target.startswith(root + os.sep):
            raise RestoreError(f"manifest path {entry.get('path')!r} leaves pluginConfigs", 2)
        source = os.path.join(backup_dir, rel)
        if not os.path.isfile(source):
            raise RestoreError(f"backup file {rel} is missing", 2)
        if sha256(source).lower() != expected.lower():
            raise RestoreError(f"backup file {rel} does not match its SHA-256", 2)
        files.append((source, target, expected))
    return files


def wipe(configs_dir):
    config_file = os.path.join(configs_dir, "Echokraut.json")
    config_dir = os.path.join(configs_dir, "Echokraut")
    if os.path.exists(config_file):
        os.remove(config_file)
    if not os.path.isdir(config_dir):
        os.makedirs(config_dir)
        return
    for name in os.listdir(config_dir):
        path = os.path.join(config_dir, name)
        if os.path.isdir(path) and not os.path.islink(path):
            if name.lower() == SELFTEST:
                continue
            shutil.rmtree(path)
        else:
            os.remove(path)


def restore(data_dir, out=print):
    """Returns the exit code; out receives the messages."""
    configs_dir = os.path.join(data_dir, "pluginConfigs")
    state_path = os.path.join(configs_dir, "Echokraut-e2e", "state.json")
    try:
        if not os.path.isfile(state_path):
            out("Nothing to restore: no state.json - the plugin already runs on the real config.")
            return 0
        state = _load_json(state_path, "state.json")
        if not isinstance(state, dict):
            raise RestoreError("state.json is not an object", 2)
        if not state.get("ConfigIsE2e"):
            out(f"Nothing to restore: run {state.get('Id', '?')} did not reset the config.")
            return 0
        backup_raw = state.get("BackupDir")
        if not backup_raw:
            raise RestoreError(f"run {state.get('Id', '?')} reset the config, but state.json names no backup", 2)
        backup_dir = map_windows_path(str(backup_raw), data_dir)
        files = verified_files(backup_dir, configs_dir)
        try:
            wipe(configs_dir)
            for source, target, expected in files:
                os.makedirs(os.path.dirname(target), exist_ok=True)
                shutil.copyfile(source, target)
                if sha256(target).lower() != expected.lower():
                    raise RestoreError(f"restored file {os.path.relpath(target, configs_dir)} differs", 3)
        except OSError as ex:
            raise RestoreError(f"restore failed after the wipe: {ex}", 3)
        os.remove(state_path)
        out(f"Restored {len(files)} files from {backup_dir} - every SHA-256 matches.")
        return 0
    except RestoreError as ex:
        out(f"refused: {ex}" if ex.code == 2 else f"failed: {ex}")
        return ex.code


if __name__ == "__main__":
    if len(sys.argv) != 2:
        print("usage: restore.py <XIV on Mac data folder>", file=sys.stderr)
        sys.exit(64)
    sys.exit(restore(sys.argv[1]))
