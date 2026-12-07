from contextlib import redirect_stderr, redirect_stdout
import io
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import Mock, patch

import praystation_agent as agent


class AgentTest(unittest.TestCase):
    def setUp(self):
        self.base = tempfile.TemporaryDirectory()
        self.addCleanup(self.base.cleanup)
        self.trace = Path(self.base.name) / "trace.json"
        self.flags = ["--trace", str(self.trace), "--no-build"]

    def test_default_does_not_spend_by_default(self):
        with patch.object(agent, "hosted_policy") as build, patch.object(agent, "run") as run:
            with redirect_stderr(io.StringIO()), self.assertRaises(SystemExit) as error:
                agent.main(self.flags)
            self.assertEqual(error.exception.code, 2)
            build.assert_not_called()
            run.assert_not_called()

    def test_default_is_jev_with_opt_in(self):
        with patch.dict("os.environ", {"TYPESAFE_API_KEY": "fixture"}), patch.object(agent, "hosted_policy") as build, \
                patch.object(agent, "run", return_value={"result": {}}) as run, redirect_stdout(io.StringIO()):
            self.assertEqual(agent.main(self.flags + ["--allow-hosted"]), 0)
            build.assert_called_once_with("fixture")
            self.assertIs(run.call_args.args[0], build.return_value)
            self.assertEqual(run.call_args.kwargs["decision_budget"], 8)
            self.assertTrue(self.trace.is_file())

    def test_qwen_never_constructs_hosted_client(self):
        with patch.object(agent, "hosted_policy") as build, \
                patch.object(agent, "run", return_value={"result": {}}) as run, redirect_stdout(io.StringIO()):
            self.assertEqual(agent.main(self.flags + ["--provider", "qwen"]), 0)
            build.assert_not_called()
            self.assertIs(run.call_args.args[0], agent.qwen)

    def test_request_uses_fixed_endpoint_and_only_simulated_context(self):
        opener = Mock()
        response = b'{"answers":{"next_action":{"type":"choice","choice":"b"}}}'
        opener.open.return_value = io.BytesIO(response)
        choose = agent.hosted_policy("test-key", opener)
        req = {"step": 0, "observation": {"lightOn": False}, "sceneObjects": {},
               "actions": ["a", "b"], "actionDescriptions": {"a": "Take A", "b": "Take B"},
               "unrelated": "not transmitted"}
        self.assertEqual(choose(req), "b")
        call = opener.open.call_args.args[0]
        self.assertEqual(call.full_url, agent.JEV_URL)
        self.assertEqual(call.get_header("Authorization"), "Bearer test-key")
        body = json.loads(call.data)
        self.assertEqual(body["state"], {"observation": {"lightOn": False}, "sceneObjects": {}})
        self.assertEqual(choose({**req, "step": 1}), "a")  # Last candidate, no new call.
        self.assertEqual(opener.open.call_count, 1)


if __name__ == "__main__":
    unittest.main()
