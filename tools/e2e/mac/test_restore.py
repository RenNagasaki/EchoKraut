import hashlib
import json
import os
import tempfile
import unittest

import restore

BACKUP = "backup-20261215T100000Z"


def sha(data):
    return hashlib.sha256(data).hexdigest()


class RestoreTests(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.data = self._tmp.name
        self.configs = os.path.join(self.data, "pluginConfigs")
        self.e2e = os.path.join(self.configs, "Echokraut-e2e")
        self.backup = os.path.join(self.e2e, BACKUP)
        os.makedirs(os.path.join(self.configs, "Echokraut", "selftest"))
        os.makedirs(os.path.join(self.configs, "Echokraut", "voices"))
        self.write(os.path.join(self.configs, "Echokraut.json"), b'{"e2e": true}')
        self.write(os.path.join(self.configs, "Echokraut", "echokraut.db"), b"e2e-db")
        self.write(os.path.join(self.configs, "Echokraut", "voices", "e2e.wav"), b"e2e-wav")
        self.write(os.path.join(self.configs, "Echokraut", "selftest", "selftest-latest.json"), b"keep")
        self.originals = {
            "Echokraut.json": b'{"real": true}',
            "Echokraut/echokraut.db": b"real-db",
            "Echokraut/sub/notes.txt": b"real-notes",
        }
        for rel, data in self.originals.items():
            self.write(os.path.join(self.backup, rel), data)
        self.messages = []

    def tearDown(self):
        self._tmp.cleanup()

    @staticmethod
    def write(path, data):
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "wb") as f:
            f.write(data)

    @staticmethod
    def read(path):
        with open(path, "rb") as f:
            return f.read()

    def manifest(self, entries=None, upper=True):
        if entries is None:
            entries = [{"path": rel.replace("/", "\\"), "sha256": sha(data).upper() if upper else sha(data),
                        "size": len(data)} for rel, data in self.originals.items()]
        self.write(os.path.join(self.backup, "manifest.json"),
                   json.dumps({"id": "r1", "createdUtc": "2026-12-15T10:00:00Z", "files": entries}).encode())

    def state(self, backup_dir=None, config_is_e2e=True):
        if backup_dir is None:
            backup_dir = "Z:" + self.backup.replace("/", "\\")
        self.write(os.path.join(self.e2e, "state.json"), json.dumps(
            {"Id": "r1", "Phase": "finished", "BackupDir": backup_dir, "ConfigIsE2e": config_is_e2e}).encode())

    def run_restore(self):
        return restore.restore(self.data, out=self.messages.append)

    def snapshot(self):
        result = {}
        for base, _, files in os.walk(self.configs):
            for name in files:
                path = os.path.join(base, name)
                result[os.path.relpath(path, self.configs)] = self.read(path)
        return result

    def assert_restored(self):
        self.assertEqual(self.read(os.path.join(self.configs, "Echokraut.json")), b'{"real": true}')
        self.assertEqual(self.read(os.path.join(self.configs, "Echokraut", "echokraut.db")), b"real-db")
        self.assertEqual(self.read(os.path.join(self.configs, "Echokraut", "sub", "notes.txt")), b"real-notes")
        self.assertEqual(self.read(os.path.join(self.configs, "Echokraut", "selftest", "selftest-latest.json")), b"keep")
        self.assertFalse(os.path.exists(os.path.join(self.configs, "Echokraut", "voices")))
        self.assertFalse(os.path.exists(os.path.join(self.e2e, "state.json")))
        self.assertTrue(os.path.isfile(os.path.join(self.backup, "manifest.json")))

    def test_happy_path_upper_case_hashes_and_backslash_paths(self):
        self.manifest(upper=True)
        self.state()
        self.assertEqual(self.run_restore(), 0)
        self.assert_restored()
        self.assertEqual(self.messages, [f"Restored 3 files from {self.backup} - every SHA-256 matches."])

    def test_lower_case_hashes(self):
        self.manifest(upper=False)
        self.state()
        self.assertEqual(self.run_restore(), 0)
        self.assert_restored()

    def test_missing_config_folder_is_created(self):
        import shutil
        shutil.rmtree(os.path.join(self.configs, "Echokraut"))
        self.manifest()
        self.state()
        self.assertEqual(self.run_restore(), 0)
        self.assertEqual(self.read(os.path.join(self.configs, "Echokraut", "echokraut.db")), b"real-db")

    def test_bad_hash_changes_nothing(self):
        self.manifest()
        self.write(os.path.join(self.backup, "Echokraut", "echokraut.db"), b"tampered")
        self.state()
        before = self.snapshot()
        self.assertEqual(self.run_restore(), 2)
        self.assertEqual(self.snapshot(), before)
        self.assertEqual(self.messages, ["refused: backup file Echokraut/echokraut.db does not match its SHA-256"])

    def test_missing_backup_file_changes_nothing(self):
        self.manifest()
        os.remove(os.path.join(self.backup, "Echokraut", "sub", "notes.txt"))
        self.state()
        before = self.snapshot()
        self.assertEqual(self.run_restore(), 2)
        self.assertEqual(self.snapshot(), before)
        self.assertEqual(self.messages, ["refused: backup file Echokraut/sub/notes.txt is missing"])

    def test_missing_manifest(self):
        self.state()
        before = self.snapshot()
        self.assertEqual(self.run_restore(), 2)
        self.assertEqual(self.snapshot(), before)
        self.assertEqual(self.messages, [f"refused: manifest.json missing in {self.backup}"])

    def test_no_state_is_nothing_to_do(self):
        self.manifest()
        before = self.snapshot()
        self.assertEqual(self.run_restore(), 0)
        self.assertEqual(self.snapshot(), before)
        self.assertEqual(self.messages, ["Nothing to restore: no state.json - the plugin already runs on the real config."])

    def test_config_not_e2e_is_nothing_to_do(self):
        self.manifest()
        self.state(config_is_e2e=False)
        before = self.snapshot()
        self.assertEqual(self.run_restore(), 0)
        self.assertEqual(self.snapshot(), before)
        self.assertEqual(self.messages, ["Nothing to restore: run r1 did not reset the config."])

    def test_dotdot_entry_refused(self):
        evil = b"outside"
        self.write(os.path.join(self.backup, "..", "..", "..", "evil.txt"), evil)
        self.manifest([{"path": "..\\evil.txt", "sha256": sha(evil), "size": len(evil)}])
        self.state()
        before = self.snapshot()
        self.assertEqual(self.run_restore(), 2)
        self.assertEqual(self.snapshot(), before)
        self.assertEqual(self.messages, ["refused: manifest path '..\\\\evil.txt' leaves pluginConfigs"])

    def test_rooted_entry_refused(self):
        self.manifest([{"path": "C:\\Echokraut.json", "sha256": sha(b"x"), "size": 1}])
        self.state()
        self.assertEqual(self.run_restore(), 2)
        self.assertIn("leaves pluginConfigs", self.messages[0])

    def test_unknown_drive_refused(self):
        self.manifest()
        self.state(backup_dir="E:\\EkE2E\\backup")
        before = self.snapshot()
        self.assertEqual(self.run_restore(), 2)
        self.assertEqual(self.snapshot(), before)
        self.assertEqual(self.messages, ["refused: BackupDir 'E:\\\\EkE2E\\\\backup' is on drive E:, only Z: and C: are mapped"])


class MapPathTests(unittest.TestCase):
    def test_z_drive_is_root(self):
        self.assertEqual(restore.map_windows_path("Z:\\Users\\someone\\x y\\backup-1", "/data"), "/Users/someone/x y/backup-1")
        self.assertEqual(restore.map_windows_path("z:\\tmp", "/data"), "/tmp")

    def test_c_drive_is_wineprefix(self):
        self.assertEqual(restore.map_windows_path("C:\\users\\someone\\AppData\\b", "/data"),
                         "/data/wineprefix/drive_c/users/someone/AppData/b")

    def test_unknown_drive_and_no_drive(self):
        for bad in ("E:\\x", "D:\\x", "relative\\x", "\\\\server\\share"):
            with self.subTest(bad=bad), self.assertRaises(restore.RestoreError) as ctx:
                restore.map_windows_path(bad, "/data")
            self.assertEqual(ctx.exception.code, 2)


if __name__ == "__main__":
    unittest.main()
