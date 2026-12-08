import json
from pathlib import Path
import tempfile
import time
import unittest
from unittest.mock import patch

from praystation_live_batch import Deadline, ReplayMismatch, call_case, checked_trace, options, read_plan, run_cases, stop_child


class LiveBatchTest(unittest.TestCase):
    def setUp(self):
        self.case = options({"name": "case-1", "scenario": "blackout-search",
                             "layout": "generated-12", "motion": "physics"})

    def test_manifest_rejects_reserved_duplicate_and_hosted_cases(self):
        for attrs in [{"name": "summary"}, {"name": "../x"}, {"policy": "jev"}, {"seed": True}]:
            with self.subTest(attrs=attrs), self.assertRaises(ValueError):
                options({**self.case, **attrs})
        with tempfile.TemporaryDirectory() as output:
            file = Path(output) / "manifest.json"
            file.write_text(json.dumps([self.case, self.case]))
            with self.assertRaisesRegex(ValueError, "Duplicate"):
                read_plan(file)

    def test_cached_result_checks_game_state_and_model(self):
        with tempfile.TemporaryDirectory() as output:
            path = Path(output) / "case-1.json"
            data = {"result": {"scenario": "blackout-search", "backend": "standalone",
                               "policy": "qwen", "decisionBudget": 24, "seed": 101,
                               "model": "qwen2.5:3b-instruct", "layout": "generated-12",
                               "motion": "physics", "steps": 1, "restored": True},
                    "steps": [{"before": {"lightOn": None}, "after": {"lightOn": True}}]}
            path.write_text(json.dumps(data))
            with patch("praystation_live_batch.subprocess.Popen") as popen:
                self.assertEqual(call_case(self.case, Path(output), 12127, time.monotonic() - 10, {}), data)
                popen.assert_not_called()
            with self.assertRaisesRegex(RuntimeError, "pinned case"):
                checked_trace(path, self.case, model="different")
            data["steps"][0]["after"]["lightOn"] = False
            path.write_text(json.dumps(data))
            with self.assertRaisesRegex(RuntimeError, "inconsistent"):
                checked_trace(path, self.case)

    def test_replay_preserves_independent_witness_requirement(self):
        case = {**self.case, "witness": True}
        with tempfile.TemporaryDirectory() as output:
            path = Path(output) / "sample.json"
            data = {"result": {"scenario": "blackout-search", "backend": "standalone",
                               "policy": "replay", "decisionBudget": 24, "layout": "generated-12",
                               "motion": "physics", "steps": 1, "restored": True},
                    "steps": [{"before": {"lightOn": None}, "after": {"lightOn": True}}]}
            path.write_text(json.dumps(data))
            with self.assertRaisesRegex(RuntimeError, "missing or mismatched witness"):
                checked_trace(path, case, is_replay=True)
            data["witness"] = {"clientLightStates": [True, False, True]}
            path.write_text(json.dumps(data))
            self.assertEqual(checked_trace(path, case, is_replay=True), data)
            with patch("praystation_live_batch.subprocess.Popen") as popen:
                popen.return_value.wait.return_value = 1
                popen.return_value.poll.return_value = 1
                with self.assertRaisesRegex(RuntimeError, "runner failed"):
                    call_case(case, Path(output), 12127, time.monotonic() + 30, {}, path)
                cli = popen.call_args[0][0]
                self.assertEqual(cli[cli.index("--witness") + 1], "headless")
                self.assertEqual(cli[cli.index("--replay") + 1], str(path))

    def test_one_divergent_replay_does_not_abandon_other_cases(self):
        cases = [self.case, {**self.case, "name": "case-2"}]
        disagreement = ReplayMismatch(Path("replay.diverged.json"), {"firstDifferentStep": 1})
        ok = {"result": {"restored": True}, "steps": ["same"]}
        dark = {"result": {"restored": False}, "steps": ["different"]}
        with tempfile.TemporaryDirectory() as output:
            root = Path(output)
            with patch("praystation_live_batch.call_case", side_effect=[dark, disagreement, ok, ok]):
                done, divergent = run_cases(cases, root, 12127, time.monotonic() + 30, {})
            self.assertEqual(list(done), ["case-2"])
            self.assertEqual(divergent["case-1"], {"trace": "replay.diverged.json", "firstDifferentStep": 1,
                            "observedRestored": False, "exactReplay": False})
            self.assertEqual(json.loads((root / "summary.json").read_text())["completed"], done)

    def test_diagnostic_replay_is_not_a_certified_trace(self):
        with tempfile.TemporaryDirectory() as output:
            item = Path(output) / "replay.json"
            item.write_text(json.dumps({"result": {}, "replayMismatch": {"firstDifferentStep": 1}}))
            with self.assertRaisesRegex(RuntimeError, "cannot be used"):
                checked_trace(item, self.case, is_replay=True)

    def test_deadline_does_not_start_new_cases(self):
        with tempfile.TemporaryDirectory() as output, patch("praystation_live_batch.subprocess.Popen") as popen:
            with self.assertRaises(Deadline):
                call_case(self.case, Path(output), 12127, time.monotonic() - 1, {})
            popen.assert_not_called()
