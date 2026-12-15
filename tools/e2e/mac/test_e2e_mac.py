import contextlib
import io
import json
import os
import shutil
import tempfile
import unittest
from unittest import mock
from contextlib import redirect_stderr, redirect_stdout

import e2e_mac

LOG_PREFIX = "2026-12-15 10:00:00.000 +01:00 [INF] [Echokraut] "
LSOF_BUSY = (
    "COMMAND   PID USER   FD   TYPE DEVICE SIZE/OFF NODE NAME\n"
    "python3.1 4242 user    5u  IPv4 0x1234      0t0  TCP 127.0.0.1:8765 (LISTEN)\n"
)


class BuildRequestTests(unittest.TestCase):
    def test_defaults(self):
        req = e2e_mac.build_request("20261215-100000", "https://remote.example.org")
        self.assertEqual(req, {
            "id": "20261215-100000",
            "remoteUrl": "https://remote.example.org",
            "stages": ["preconditions", "backup", "reset", "first-time", "ui", "remote", "checks:remote", "restore"],
            "reloadWaitSeconds": 300,
        })
        self.assertNotIn("installRoot", req)

    def test_custom_stages_and_wait(self):
        req = e2e_mac.build_request("r1", "https://remote.example.org", e2e_mac.parse_stages("ui, remote,,"), 30)
        self.assertEqual(req["stages"], ["ui", "remote"])
        self.assertEqual(req["reloadWaitSeconds"], 30)

    def test_restore_request_has_no_remote(self):
        req = e2e_mac.build_request("restore-20261215-100000", None, ["restore"], 300)
        self.assertEqual(req, {"id": "restore-20261215-100000", "stages": ["restore"], "reloadWaitSeconds": 300})

    def test_wait_bounds(self):
        self.assertEqual(e2e_mac.build_request("r", None, None, 900)["reloadWaitSeconds"], 900)
        for bad in (29, 901, "abc", 60.5, True):
            with self.subTest(bad=bad), self.assertRaisesRegex(ValueError, "reloadWaitSeconds"):
                e2e_mac.build_request("r", None, None, bad)

    def test_empty_stage_list_refused(self):
        with self.assertRaisesRegex(ValueError, "stage list is empty"):
            e2e_mac.build_request("r", None, e2e_mac.parse_stages(","), 300)

    def test_bad_id_refused(self):
        for bad in ("", "a b", 'x"; rm', "../x"):
            with self.subTest(bad=bad), self.assertRaisesRegex(ValueError, "run id"):
                e2e_mac.build_request(bad, None, None, 300)

    def test_cli_writes_request_and_rejects_bad_wait(self):
        with tempfile.TemporaryDirectory() as d:
            out = os.path.join(d, "req.json")
            with redirect_stderr(io.StringIO()):
                code = e2e_mac.main(["request", "--out", out, "--id", "r2", "--remote-url", "https://remote.example.org",
                                     "--stages", "restore", "--reload-wait", "120"])
            self.assertEqual(code, 0)
            with open(out) as f:
                self.assertEqual(json.load(f), {"id": "r2", "remoteUrl": "https://remote.example.org",
                                                "stages": ["restore"], "reloadWaitSeconds": 120})
            err = io.StringIO()
            with redirect_stderr(err):
                self.assertEqual(e2e_mac.main(["request", "--out", out, "--id", "r2", "--reload-wait", "abc"]), 64)
            self.assertEqual(err.getvalue(), "refused: reloadWaitSeconds must be an integer, got 'abc'\n")


class RemoteUrlTests(unittest.TestCase):
    def test_reads_key_and_missing_file(self):
        with tempfile.TemporaryDirectory() as d:
            path = os.path.join(d, "cfg.json")
            with open(path, "w") as f:
                json.dump({"remoteUrl": " https://remote.example.org "}, f)
            self.assertEqual(e2e_mac.remote_url_from_config(path), "https://remote.example.org")
            self.assertEqual(e2e_mac.remote_url_from_config(os.path.join(d, "missing.json")), "")
            with open(path, "w") as f:
                f.write("[]")
            self.assertEqual(e2e_mac.remote_url_from_config(path), "")


class RefusalTests(unittest.TestCase):
    def setUp(self):
        self._tmp = tempfile.TemporaryDirectory()
        self.dir = self._tmp.name

    def tearDown(self):
        self._tmp.cleanup()

    def write_state(self, phase):
        with open(os.path.join(self.dir, "state.json"), "w") as f:
            json.dump({"Id": "old", "Phase": phase, "ConfigIsE2e": False}, f)

    def refuse(self, game=True, remote="https://remote.example.org", port=None, **kw):
        return e2e_mac.refusal(self.dir, game, remote, port, **kw)

    def test_all_clear(self):
        self.assertIsNone(self.refuse())

    def test_missing_dir_is_clear(self):
        self.assertIsNone(e2e_mac.refusal(os.path.join(self.dir, "none"), True, "https://remote.example.org", None))

    def test_game_not_running(self):
        self.assertIn("game is not running", self.refuse(game=False))

    def test_open_run(self):
        for phase in ("requested", "stages", "reset-pending", "restore-started"):
            with self.subTest(phase=phase):
                self.write_state(phase)
                self.assertIn(f"phase {phase}", self.refuse())

    def test_finished_and_aborted_allowed(self):
        for phase in ("finished", "aborted"):
            with self.subTest(phase=phase):
                self.write_state(phase)
                self.assertIsNone(self.refuse())

    def test_unreadable_state(self):
        with open(os.path.join(self.dir, "state.json"), "w") as f:
            f.write("{broken")
        self.assertIn("state.json is unreadable", self.refuse())

    def test_pending_request(self):
        open(os.path.join(self.dir, "request.json"), "w").close()
        self.assertIn("request.json is still pending", self.refuse())

    def test_missing_remote(self):
        self.assertIn("remoteUrl is missing", self.refuse(remote=""))
        self.assertIsNone(self.refuse(remote="", require_remote=False))

    def test_port_busy_names_process(self):
        reason = self.refuse(port=e2e_mac.port_listener(LSOF_BUSY))
        self.assertEqual(reason, "port 8765 is taken by python3.1 on this Mac (Wine shares the loopback); stop it first")

    def test_port_listener_parse(self):
        self.assertIsNone(e2e_mac.port_listener(""))
        self.assertIsNone(e2e_mac.port_listener("COMMAND PID USER\n"))
        self.assertEqual(e2e_mac.port_listener(LSOF_BUSY), "python3.1")

    def test_cli_check_exit_codes(self):
        base = ["check", "--e2e-dir", self.dir, "--remote-url", "https://remote.example.org"]
        err = io.StringIO()
        with redirect_stderr(err):
            self.assertEqual(e2e_mac.main(base + ["--game-running", "1"]), 0)
            self.assertEqual(e2e_mac.main(base + ["--game-running", "0"]), 1)
            self.assertEqual(e2e_mac.main(base + ["--game-running", "1", "--lsof-output", LSOF_BUSY]), 1)
        self.assertEqual(err.getvalue().splitlines(), [
            "refused: the game is not running (start FFXIV through XIV on Mac and log in first)",
            "refused: port 8765 is taken by python3.1 on this Mac (Wine shares the loopback); stop it first",
        ])


class LineTests(unittest.TestCase):
    def test_match(self):
        line = LOG_PREFIX + "EKTEST 20261215-100000 backup pass phase B done  \n"
        self.assertEqual(e2e_mac.match(line, "20261215-100000"), "EKTEST 20261215-100000 backup pass phase B done")
        self.assertIsNone(e2e_mac.match(LOG_PREFIX + "EKTEST 20261215-1000001 backup pass", "20261215-100000"))
        self.assertIsNone(e2e_mac.match(LOG_PREFIX + "something else", "20261215-100000"))

    def test_is_done(self):
        rid = "20261215-100000"
        self.assertTrue(e2e_mac.is_done(f"EKTEST {rid} done 7/0/2 C:\\x\\e2e-{rid}.json", rid))
        self.assertTrue(e2e_mac.is_done(f"EKTEST {rid} done 0/1/0", rid))
        self.assertFalse(e2e_mac.is_done(f"EKTEST {rid} done-ish 7/0/2", rid))
        self.assertFalse(e2e_mac.is_done(f"EKTEST {rid} ui progress done 7/0/2", rid))
        self.assertFalse(e2e_mac.is_done(f"EKTEST other done 7/0/2 x", rid))

    def test_reload_prompt(self):
        line = ("EKTEST r backup progress reload requested (backup): reload Echokraut now if Dalamud does not "
                "reload it by itself (waiting 300 s)")
        self.assertTrue(e2e_mac.is_reload_prompt(line))
        self.assertFalse(e2e_mac.is_reload_prompt("EKTEST r backup progress reload-requested"))

    def test_scan_catch_up_done(self):
        rid = "r1"
        lines = [LOG_PREFIX + "noise", LOG_PREFIX + f"EKTEST {rid} backup start",
                 LOG_PREFIX + f"EKTEST {rid} done 3/0/0 e2e-{rid}.json", LOG_PREFIX + f"EKTEST {rid} after"]
        found, done = e2e_mac.scan(lines, rid)
        self.assertTrue(done)
        self.assertEqual(found, [f"EKTEST {rid} backup start", f"EKTEST {rid} done 3/0/0 e2e-{rid}.json"])

    def test_scan_without_done(self):
        found, done = e2e_mac.scan([LOG_PREFIX + "EKTEST r1 backup start"], "r1")
        self.assertFalse(done)
        self.assertEqual(found, ["EKTEST r1 backup start"])

    def test_cli_since_exits_on_existing_done(self):
        with tempfile.TemporaryDirectory() as d:
            log = os.path.join(d, "dalamud.log")
            with open(log, "w") as f:
                f.write(LOG_PREFIX + "EKTEST r1 ui pass ok\n" + LOG_PREFIX + "EKTEST r1 done 1/0/0 e2e-r1.json\n")
            out = io.StringIO()
            with redirect_stdout(out):
                code = e2e_mac.main(["follow", "--id", "r1", "--since-log", log])
            self.assertEqual(code, 0)
            self.assertEqual(out.getvalue(), "EKTEST r1 ui pass ok\nEKTEST r1 done 1/0/0 e2e-r1.json\n")


    PROMPT = "EKTEST r1 backup progress reload requested (backup): reload Echokraut now (waiting 300 s)"

    def _since_run(self, log_lines, tail_lines):
        """main follow --since over log_lines with tail_lines on stdin; returns (code, stdout, reload calls)."""
        with tempfile.TemporaryDirectory() as d:
            log = os.path.join(d, "dalamud.log")
            with open(log, "w") as f:
                f.write("".join(LOG_PREFIX + line + "\n" for line in log_lines))
            r, w = os.pipe()
            os.write(w, "".join(LOG_PREFIX + line + "\n" for line in tail_lines).encode())
            os.close(w)
            out = io.StringIO()
            with os.fdopen(r) as stdin, mock.patch.object(e2e_mac.sys, "stdin", stdin), \
                    mock.patch.object(e2e_mac, "on_reload_prompt") as reload, \
                    mock.patch.object(e2e_mac, "game_running", return_value=True), redirect_stdout(out):
                code = e2e_mac.main(["follow", "--id", "r1", "--since-log", log, "--dll", "x.dll"])
            return code, out.getvalue(), reload.call_args_list

    def test_cli_since_answers_a_prompt_the_catch_up_ends_on_once(self):
        start = "EKTEST r1 backup start"
        code, out, calls = self._since_run(
            [start, self.PROMPT],
            [start, self.PROMPT, "EKTEST r1 run resume backup", "EKTEST r1 done 1/0/0 e2e-r1.json"])
        self.assertEqual(code, 0)
        self.assertEqual(calls, [mock.call("r1", "x.dll")])
        self.assertEqual(out, f"{start}\n{self.PROMPT}\nEKTEST r1 run resume backup\nEKTEST r1 done 1/0/0 e2e-r1.json\n")

    def test_cli_since_answers_a_prompt_the_tail_never_repeats(self):
        code, _, calls = self._since_run(
            ["EKTEST r1 backup start", self.PROMPT], ["EKTEST r1 run resume backup", "EKTEST r1 done 1/0/0 e2e-r1.json"])
        self.assertEqual(code, 0)
        self.assertEqual(calls, [mock.call("r1", "x.dll")])

    def test_cli_since_leaves_an_answered_prompt_alone(self):
        code, _, calls = self._since_run(
            [self.PROMPT, "EKTEST r1 run resume backup"], ["EKTEST r1 done 1/0/0 e2e-r1.json"])
        self.assertEqual(code, 0)
        self.assertEqual(calls, [])

    def test_follow_answers_a_repeated_prompt_after_new_lines(self):
        code, _, calls = self._since_run(
            [self.PROMPT], [self.PROMPT, "EKTEST r1 run resume ui", self.PROMPT, "EKTEST r1 done 1/0/0 e2e-r1.json"])
        self.assertEqual(code, 0)
        self.assertEqual(len(calls), 2)


class DevDllTests(unittest.TestCase):
    def setUp(self):
        self.data = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.data)

    def write_config(self, locations):
        with open(os.path.join(self.data, "dalamudConfig.json"), "w", encoding="utf-8") as f:
            json.dump({"DevPluginLoadLocations": {"$values": locations}}, f)

    def test_picks_the_enabled_echokraut_location_and_maps_z(self):
        self.write_config([
            {"Path": "Z:\\repo\\Other\\bin\\Other.dll", "IsEnabled": True},
            {"Path": "Z:\\old\\Echokraut.dll", "IsEnabled": False},
            {"Path": "Z:\\repo\\Echokraut\\bin\\x64\\Debug\\Echokraut.dll", "IsEnabled": True},
        ])
        self.assertEqual(e2e_mac.dev_dll_path(self.data), "/repo/Echokraut/bin/x64/Debug/Echokraut.dll")

    def test_c_drive_maps_into_the_prefix(self):
        self.write_config([{"Path": "C:\\plugins\\Echokraut.dll", "IsEnabled": True}])
        self.assertEqual(e2e_mac.dev_dll_path(self.data),
                         os.path.join(self.data, "wineprefix", "drive_c", "plugins", "Echokraut.dll"))

    def test_none_without_config_or_entry(self):
        self.assertIsNone(e2e_mac.dev_dll_path(self.data))
        self.write_config([{"Path": "Z:\\repo\\Echokrauts.dll", "IsEnabled": True}])
        self.assertIsNone(e2e_mac.dev_dll_path(self.data))
        self.write_config([{"Path": "D:\\repo\\Echokraut.dll", "IsEnabled": True}])
        self.assertIsNone(e2e_mac.dev_dll_path(self.data))


class RecreateTests(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir)
        self.dll = os.path.join(self.dir, "Echokraut.dll")
        with open(self.dll, "wb") as f:
            f.write(b"\x4d\x5a payload")

    def test_delete_refused_leaves_dll_and_no_temp(self):
        with mock.patch.object(e2e_mac.os, "unlink", side_effect=[PermissionError("locked"), None]) as unlink:
            with self.assertRaises(PermissionError):
                e2e_mac.recreate(self.dll)
        self.assertEqual(unlink.call_args_list[1], mock.call(self.dll + ".e2e-reload"))

    def test_same_bytes_new_file_no_leftover(self):
        before = os.stat(self.dll).st_ino
        e2e_mac.recreate(self.dll)
        with open(self.dll, "rb") as f:
            self.assertEqual(f.read(), b"\x4d\x5a payload")
        self.assertNotEqual(os.stat(self.dll).st_ino, before)
        self.assertEqual(os.listdir(self.dir), ["Echokraut.dll"])

    def test_reload_prompt_recreates_and_reports(self):
        before = os.stat(self.dll).st_ino
        out = io.StringIO()
        with contextlib.redirect_stdout(out), mock.patch.object(e2e_mac, "notify") as notify:
            e2e_mac.on_reload_prompt("r1", self.dll)
        self.assertNotEqual(os.stat(self.dll).st_ino, before)
        self.assertEqual(out.getvalue(), "EKTEST r1 watch reloaded Echokraut.dll (deleted + written as a new file)\n")
        notify.assert_not_called()

    def test_reload_prompt_without_dll_notifies(self):
        with mock.patch.object(e2e_mac, "notify") as notify:
            e2e_mac.on_reload_prompt("r1", None)
        notify.assert_called_once_with("r1")

    def test_reload_prompt_with_missing_dll_falls_back_to_notify(self):
        out = io.StringIO()
        with contextlib.redirect_stdout(out), mock.patch.object(e2e_mac, "notify") as notify:
            e2e_mac.on_reload_prompt("r1", os.path.join(self.dir, "gone.dll"))
        self.assertIn("EKTEST r1 watch could not recreate the DLL", out.getvalue())
        notify.assert_called_once_with("r1")


if __name__ == "__main__":
    unittest.main()
