import json
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import time
import unittest

from praystation_blackout import load_json, write_atomic
from praystation_live_blackout import drive, server_command


class FakeProcess:
    returncode = None

    def poll(self):
        return self.returncode


class LiveBlackoutTest(unittest.TestCase):
    def test_only_loopback_and_no_advertisement(self):
        command = server_command("dotnet", Path("/fixture/data"), Path("/fixture/server.toml"), 12127, "fixture")
        cvars = {command[i + 1] for i, arg in enumerate(command) if arg == "--cvar"}
        self.assertTrue({
            "net.port=12127", "net.bindto=127.0.0.1", "status.bind=127.0.0.1:12127",
            "net.upnp=false", "hub.advertise=false", "console.loginlocal=false",
        }.issubset(cvars))

    def test_hosted_opt_in_and_budget_are_enforced_before_startup(self):
        runner = Path(__file__).with_name("praystation_live_blackout.py")
        with tempfile.TemporaryDirectory() as directory:
            trace = Path(directory) / "trace.json"
            log = Path(directory) / "server.log"
            base = [sys.executable, str(runner), "--policy", "jev", "--trace", str(trace), "--log", str(log)]
            for options in ([], ["--allow-hosted", "--decision-budget", "9"]):
                with self.subTest(options=options):
                    result = subprocess.run(base + options, capture_output=True, text=True, timeout=5)
                    self.assertEqual(result.returncode, 2)
                    self.assertIn("capped at eight decisions", result.stderr)
                    self.assertFalse(trace.exists())
                    self.assertFalse(log.exists())

    def test_driver_requires_actual_state_and_sanitizes_unknown_model_output(self):
        for invalid, wrong_trace in [(False, False), (True, False), (False, True)]:
            with self.subTest(invalid=invalid, wrong_trace=wrong_trace), tempfile.TemporaryDirectory() as directory:
                box = Path(directory)
                before = {"lightOn": False}
                write_atomic(box / "request-0.json", {"step": 0, "observation": before,
                             "sceneObjects": {}, "actions": ["wait"], "lastRejection": None})
                result = {}

                def virtual_server():
                    action_file = box / "action-0.json"
                    deadline = time.monotonic() + 2
                    while not action_file.is_file() and time.monotonic() < deadline:
                        time.sleep(0.01)
                    if not action_file.is_file():
                        return
                    result["action"] = action = load_json(action_file)
                    write_atomic(box / "step-0.json", {
                        "step": 0, "action": "different" if wrong_trace else action,
                        "before": before, "after": before,
                    })
                    write_atomic(box / "result.json", {
                        "schema": 2, "backend": "standalone", "decisionBudget": 8, "steps": 1,
                        "restored": False,
                    })

                with_result = threading.Thread(target=virtual_server)
                with_result.start()
                try:
                    driving = lambda: drive(FakeProcess(), box, lambda _: "untrusted text" if invalid else "wait",
                                            8, 0, time.monotonic() + 2)
                    if wrong_trace:
                        with self.assertRaisesRegex(RuntimeError, "recorded actions"):
                            driving()
                    else:
                        self.assertFalse(driving()["result"]["restored"])
                finally:
                    with_result.join()
                self.assertEqual(result["action"], "invalid" if invalid else "wait")

    def test_driver_stops_on_server_error(self):
        with tempfile.TemporaryDirectory() as directory:
            mailbox = Path(directory)
            (mailbox / "error.json").write_text(json.dumps({"reason": "guard failed"}))
            with self.assertRaisesRegex(RuntimeError, "guard failed"):
                drive(FakeProcess(), mailbox, lambda _: "wait", 8, 0, time.monotonic() + 2)
