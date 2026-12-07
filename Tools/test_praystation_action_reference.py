"""Contract checks for the optional Blackout Lab action reference."""

import unittest

from praystation_blackout import ACTION_DESCRIPTIONS, policy_request


class ActionReferenceTest(unittest.TestCase):
    def setUp(self):
        self.payload = {
            "step": 0,
            "observation": {"bulb": "assistant", "breakerOn": False, "lightOn": False},
            "sceneObjects": {"lightSwitch": {"present": False}},
            "actions": list(ACTION_DESCRIPTIONS),
            "lastRejection": {"action": "flip_light_switch", "reason": "There is no local light switch."},
        }

    def test_action_reference_is_opt_in(self):
        self.assertEqual(policy_request(self.payload, False), {
            key: self.payload[key] for key in ("step", "observation", "actions")
        })
        scene_request = policy_request(self.payload, False, scene_objects=True)
        self.assertIn("sceneObjects", scene_request)
        self.assertNotIn("actionDescriptions", scene_request)

    def test_every_action_is_described_even_when_its_object_is_absent(self):
        request = policy_request(self.payload, False, scene_objects=True, action_descriptions=True)
        self.assertEqual(request["actions"], self.payload["actions"])
        self.assertEqual(request["actionDescriptions"], ACTION_DESCRIPTIONS)
        self.assertIn("flip_light_switch", request["actionDescriptions"])
        self.assertNotIn("lastRejection", request)
        self.assertNotIn("actionDescriptions", self.payload)

    def test_catalog_changes_cannot_silently_leave_new_actions_undocumented(self):
        self.payload["actions"].append("unknown_action")
        with self.assertRaisesRegex(RuntimeError, "No reference description"):
            policy_request(self.payload, False, action_descriptions=True)


if __name__ == "__main__":
    unittest.main()
