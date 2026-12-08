"""Contract checks for state-specific memory, without accessing a model."""

import io
import json
import unittest
from unittest.mock import patch

from praystation_explore_policy import AttemptMemory, SurveyMemory, choose_action, observed_affordances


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

    @patch("praystation_explore_policy.build_opener")
    def test_grounded_prompt_does_not_change_observations_or_available_actions(self, build_opener):
        request = {
            "step": 0, "observation": {"position": {"x": 0, "y": 0}, "lightOn": None},
            "sceneObjects": {"lightFixture": None, "adjacentTiles": {"east": "floor"}},
            "actions": ["move_east", "flip_light_switch"],
            "actionDescriptions": {"move_east": "Move east", "flip_light_switch": "Toggle switch"},
        }
        opener = build_opener.return_value
        opener.open.side_effect = lambda *args, **kwargs: io.BytesIO(
            json.dumps({"response": '{"action":"move_east"}'}).encode("utf-8"))
        self.assertEqual(choose_action(request), "move_east")
        self.assertEqual(choose_action(request, grounded_navigation=True), "move_east")
        plain, grounded = [json.loads(c.args[0].data) for c in opener.open.call_args_list]
        self.assertIn("withinReach true", grounded.pop("system"))
        plain.pop("system")
        self.assertEqual(plain, grounded)

    def test_affordances_do_not_select_a_repair_or_consult_hidden_state(self):
        request = {
            "actions": ["move_north", "move_east", "flip_light_switch", "install_bulb", "eject_bulb", "wait"],
            "observation": {"installedBulb": "broken", "hands": "empty"},
            "sceneObjects": {
                "adjacentTiles": {"east": "floor", "north": "blocked"},
                "lightFixture": {"withinReach": True, "lit": False},
                "lightSwitch": None,
            },
        }
        self.assertEqual(observed_affordances(request), ["move_east", "install_bulb", "eject_bulb", "wait"])
        request["observation"].update({"installedBulb": "working", "hands": "holding bulb"})
        self.assertEqual(observed_affordances(request), ["move_east", "install_bulb", "eject_bulb", "wait"])

    def test_survey_marks_only_own_observations(self):
        survey = SurveyMemory()
        visits = {(0, 0): 1}
        self.assertEqual(survey.record((0, 0), {"north":"floor", "east":"blocked"}, visits), [".?", "@#"])
        visits[(0, 1)] = 1
        self.assertEqual(survey.record((0, 1), {"north":"blocked", "east":"floor", "south":"floor"}, visits),
                         ["#?", "@.", "+#"])
        self.assertNotIn((1, 2), survey.terrain)

    @patch("praystation_explore_policy.build_opener")
    def test_map_mode_never_chooses_or_adds_an_action(self, build_opener):
        request = {
            "step": 0, "observation": {"position": {"x": 0, "y": 0}, "lightOn": None},
            "sceneObjects": {"lightFixture": None, "adjacentTiles": {"east":"floor","north":"blocked"}},
            "actions": ["move_east", "move_north", "wait"],
            "actionDescriptions": {"move_east":"Move east", "move_north":"Move north", "wait":"Wait"},
        }
        opener = build_opener.return_value
        opener.open.side_effect = lambda *args, **kwargs: io.BytesIO(
            json.dumps({"response": '{"action":"wait"}'}).encode("utf-8"))
        self.assertEqual(choose_action(request, grounded_navigation=True, visible_affordances=True, survey_map=True), "wait")
        payload = json.loads(opener.open.call_args.args[0].data)
        prompt = json.loads(payload["prompt"])
        self.assertEqual(prompt["observedMap"], ["#?", "@."])
        self.assertEqual(prompt["untriedActions"], ["move_east","wait"])
        self.assertEqual(prompt["sceneObjects"], request["sceneObjects"])
        self.assertNotIn("observedMap", request)

    def test_exhaustion_does_not_invent_new_actions(self):
        memory = AttemptMemory()
        request = {"observation": {}, "actions": ["a", "b"]}
        state, actions = memory.candidates(request)
        for action in actions:
            memory.record(state, action)
        self.assertEqual(memory.candidates(request)[1], [])


if __name__ == "__main__":
    unittest.main()
