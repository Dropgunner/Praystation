from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import tempfile
import time
import unittest
from unittest.mock import patch

from praystation_blackout import write_atomic
from praystation_jev_policy import choose_action, make_question, read_choice


class JevPolicyTest(unittest.TestCase):
    def test_choice_contains_only_simulator_state_and_untried_candidates(self):
        req = {"step": 7, "observation": {"lightOn": False}, "sceneObjects": {},
               "actions": ["a", "b"], "actionDescriptions": {"a": "Take A", "b": "Take B"},
               "unrelated": "never sent"}
        result = make_question("jev-latest", req, ["b"])
        self.assertEqual(result["state"], {"observation": {"lightOn": False}, "sceneObjects": {}})
        self.assertEqual(result["questions"]["next_action"]["criteria"], {"b": "Take B"})
        self.assertEqual(result["questions"]["next_action"]["type"], "choice")

    def test_valid_answer(self):
        self.assertEqual(read_choice({"answers": {"next_action": {"type": "choice", "choice": "a"}}}, ["a"]), "a")

    def test_mailbox_roundtrip_and_memory_with_mock_broker(self):
        request = {"step": 0, "observation": {"lightOn": False}, "sceneObjects": {},
                   "actions": ["a", "b"], "actionDescriptions": {"a": "Take A", "b": "Take B"}}
        with tempfile.TemporaryDirectory() as directory, patch.dict("os.environ", {"PRAY_JEV_MAILBOX": directory}):
            root = Path(directory)
            def broker():
                pending = root / "request-0.json"
                deadline = time.monotonic() + 2
                while not pending.exists() and time.monotonic() < deadline:
                    time.sleep(0.01)
                body = json.loads(pending.read_text())
                self.assertEqual(list(body["questions"]["next_action"]["criteria"]), ["a", "b"])
                write_atomic(root / "answer-0.json", {"answers": {"next_action": {"type": "choice", "choice": "a"}}})
            with ThreadPoolExecutor(1) as pool:
                proof = pool.submit(broker)
                self.assertEqual(choose_action(request), "a")
                proof.result()
            self.assertEqual(choose_action({**request, "step": 1}), "b")
            self.assertFalse((root / "request-1.json").exists())
            self.assertEqual(choose_action({**request, "step": 2}), "wait")

    def test_bad_answers_do_not_reach_game(self):
        for response in ({}, {"answers": {"next_action": {"type": "choice", "choice": "unknown"}}},
                         {"answers": {"next_action": {"type": "noul", "choice": "a"}}},
                         {"answers": {"next_action": {"type": "choice", "choice": ["a"]}}}):
            with self.subTest(response=response), self.assertRaises(RuntimeError):
                read_choice(response, ["a"])


if __name__ == "__main__":
    unittest.main()
