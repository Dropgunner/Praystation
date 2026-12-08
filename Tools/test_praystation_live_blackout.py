import io
import json
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import threading
import time
import unittest
from unittest.mock import patch

from praystation_blackout import load_json, write_atomic
from praystation_live_blackout import FrontierPolicy, compare_replay, drive, search_control, server_command, valid_live_budget, wait_ready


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

    def test_scripted_search_backtracks_from_a_dead_end(self):
        choose = search_control()

        def view(x, y, *open_directions):
            return {
                "observation": {"position": {"x": x, "y": y}, "installedBulb": None},
                "sceneObjects": {"adjacentTiles": {
                    d: "floor" if d in open_directions else "blocked"
                    for d in ("north", "east", "south", "west")
                }},
            }

        self.assertEqual(choose(view(0, 0, "north", "east")), "move_north")
        self.assertEqual(choose(view(0, 1, "south")), "move_south")
        self.assertEqual(choose(view(0, 0, "north", "east")), "move_east")
        reached = view(1, 0, "west")
        reached["sceneObjects"]["lightSwitch"] = {"withinReach": True, "on": False}
        self.assertEqual(choose(reached), "flip_light_switch")

    @patch("praystation_live_blackout.time.sleep")
    @patch("praystation_live_blackout.build_opener")
    def test_status_probe_retries_socket_timeouts_during_server_startup(self, build_opener, sleep):
        opener = build_opener.return_value
        opener.open.side_effect = [socket.timeout("timed out"), io.BytesIO(b'{"name":"lab","run_level":1}')]
        wait_ready(FakeProcess(), 12127, "lab")
        self.assertEqual(opener.open.call_count, 2)

    def test_frontier_backtracks_using_only_previously_observed_cells(self):
        requests = []
        def model(request):
            requests.append(request)
            return "flip_light_switch"
        controller = FrontierPolicy(model)

        def view(x, y, *open_directions):
            actions = ["move_north", "move_south", "move_east", "move_west", "flip_light_switch", "wait"]
            return {
                "actions": actions,
                "actionDescriptions": {action: action for action in actions},
                "observation": {"position": {"x": x, "y": y}, "installedBulb": None},
                "sceneObjects": {"adjacentTiles": {
                    d: "floor" if d in open_directions else "blocked"
                    for d in ("north", "east", "south", "west")
                }},
            }

        self.assertEqual(controller.choose(view(0, 0, "north", "east")), "move_north")
        self.assertEqual(controller.choose(view(0, 1, "south")), "move_south")
        self.assertEqual(controller.choose(view(0, 0, "north", "east")), "move_east")
        self.assertEqual(requests, [])
        reached = view(1, 0, "west")
        reached["sceneObjects"]["lightSwitch"] = {"withinReach": True, "on": False}
        reached["sceneObjects"]["lightFixture"] = {"withinReach": True, "lit": False}
        self.assertEqual(controller.choose(reached), "flip_light_switch")
        self.assertEqual(requests[0]["actions"], ["flip_light_switch", "wait"])
        self.assertEqual((controller.controller_decisions, controller.repair_policy_decisions), (3, 1))

        too_far = view(0, 0, "east")
        too_far["sceneObjects"]["lightSwitch"] = {"withinReach": True, "on": False}
        too_far["sceneObjects"]["lightFixture"] = {"withinReach": False, "lit": False}
        second = FrontierPolicy(model)
        self.assertEqual(second.choose(too_far), "move_east")
        self.assertEqual((second.controller_decisions, second.repair_policy_decisions), (1, 0))

        unreachable_breaker = view(0, 0, "east")
        unreachable_breaker["sceneObjects"].update({
            "lightFixture": {"withinReach": True, "lit": False},
            "breaker": {"withinReach": False, "on": False},
        })
        third = FrontierPolicy(model)
        self.assertEqual(third.choose(unreachable_breaker), "move_east")
        self.assertEqual((third.controller_decisions, third.repair_policy_decisions), (1, 0))

    def test_frontier_uses_an_alternate_route_after_two_failed_steps(self):
        controller = FrontierPolicy(lambda _: self.fail("Search must not call the model"))
        def view(x, y, *opens):
            return {"observation": {"position": {"x": x, "y": y}},
                    "sceneObjects": {"adjacentTiles": {
                        d: "floor" if d in opens else "blocked"
                        for d in ("north", "east", "south", "west")}}}
        start = view(0, 0, "north", "east")
        self.assertEqual(controller.choose(start), "move_north")
        self.assertEqual(controller.choose(start), "move_north")
        self.assertEqual(controller.choose(start), "move_east")
        self.assertEqual(controller.choose(view(1, 0, "north", "west")), "move_north")
        self.assertEqual(controller.choose(view(1, 1, "south", "west")), "move_west")
        self.assertEqual(controller.choose(view(0, 1, "east", "south")), "wait")
        self.assertEqual(controller.failed_edges, {((0, 0), (0, 1)): 2})

    def test_extended_search_does_not_increase_model_repair_allowance(self):
        calls = []
        controller = FrontierPolicy(lambda request: calls.append(request) or "flip_light_switch", repair_limit=2)
        req = {"observation":{"position":{"x":0,"y":0}}, "actions":["flip_light_switch","wait"],
               "actionDescriptions":{"flip_light_switch":"toggle", "wait":"wait"},
               "sceneObjects":{"lightFixture":{"withinReach":True}}}
        self.assertEqual([controller.choose(req) for _ in range(5)],
                         ["flip_light_switch","flip_light_switch","wait","wait","wait"])
        self.assertEqual(len(calls), 2)
        self.assertEqual(controller.budget_waits, 3)
        self.assertTrue(valid_live_budget("blackout-search", "qwen-frontier", 72))
        self.assertFalse(valid_live_budget("blackout-search", "qwen-frontier", 73))
        self.assertFalse(valid_live_budget("blackout-search", "qwen-map", 48))
        self.assertFalse(valid_live_budget("blackout-basic", "scripted", 48))
        self.assertFalse(valid_live_budget("blackout-basic", "jev", 24))
        self.assertTrue(valid_live_budget("blackout-basic", "jev", 8))

    def test_replay_diagnostic_names_first_mismatch_or_missing_step(self):
        expected = {"result": {"restored": False, "model": "qwen", "policy": "qwen"},
                    "steps": ["north", "south"]}
        actual = {"result": {"restored": False}, "steps": ["north", "south"]}
        self.assertIsNone(compare_replay(actual, expected))
        actual["steps"] = ["north", "wait"]
        self.assertEqual(compare_replay(actual, expected)["firstDifferentStep"], 1)
        actual["steps"] = ["north"]
        self.assertEqual(compare_replay(actual, expected)["firstDifferentStep"], 1)
        actual = {"result": {"restored": True}, "steps": expected["steps"]}
        self.assertFalse(compare_replay(actual, expected)["resultMatches"])
        self.assertIsNone(compare_replay(actual, expected)["firstDifferentStep"])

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
