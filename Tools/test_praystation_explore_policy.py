"""Contract checks for state-specific memory, without accessing a model."""

import unittest

from praystation_explore_policy import AttemptMemory


class AttemptMemoryTest(unittest.TestCase):
    def test_only_previously_attempted_pair_is_removed(self):
        memory = AttemptMemory()
        first = {"step": 0, "observation": {"status": "dark"}, "actions": ["a", "b", "c"]}
        state, candidates = memory.candidates(first)
        self.assertEqual(candidates, first["actions"])
        memory.record(state, "b")
        self.assertEqual(memory.candidates({**first, "step": 1})[1], ["a", "c"])
        changed = {**first, "step": 2, "observation": {"status": "changed"}}
        self.assertEqual(memory.candidates(changed)[1], first["actions"])
        self.assertEqual(memory.candidates({**first, "step": 3})[1], ["a", "c"])

    def test_exhaustion_does_not_invent_new_actions(self):
        memory = AttemptMemory()
        request = {"observation": {}, "actions": ["a", "b"]}
        state, actions = memory.candidates(request)
        for action in actions:
            memory.record(state, action)
        self.assertEqual(memory.candidates(request)[1], [])


if __name__ == "__main__":
    unittest.main()
