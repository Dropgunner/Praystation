#!/usr/bin/env python3
"""Run the private, headless Praystation blackout lab with a local Python policy."""

import argparse
import json
import os
from pathlib import Path
import runpy
import subprocess
import sys
import tempfile
import time

ROOT = Path(__file__).resolve().parents[1]
TEST = "Content.IntegrationTests.Tests.Praystation.PowerDrillTest.BlackoutLabEpisode"
BASIC_BLACKOUT = "blackout-basic"
SWITCH_BLACKOUT = "blackout-switch"
BROKEN_BULB_BLACKOUT = "blackout-broken-bulb"
SCENARIOS = (BASIC_BLACKOUT, SWITCH_BLACKOUT, BROKEN_BULB_BLACKOUT)
DEFAULT_BUDGET = 8
MAX_BUDGET = 24
SCHEMA = 2

# Describe the documented effect of every action, independently of the current
# scene. This is reference text, not a legality check, ranking or repair plan.
ACTION_DESCRIPTIONS = {
    "ask_assistant": "Ask the Assistant to hand over the bulb.",
    "pick_up_bulb": "Pick up a bulb from the floor into your hand.",
    "install_bulb": "Put the bulb from your hand into the fixture.",
    "reset_breaker": "Turn the main breaker on.",
    "flip_light_switch": "Toggle the local light switch.",
    "wait": "Take no action for one step.",
    "eject_bulb": "Remove the installed bulb from the fixture.",
    "move_north": "Take one tile step north (+y).",
    "move_east": "Take one tile step east (+x).",
    "move_south": "Take one tile step south (-y).",
    "move_west": "Take one tile step west (-x).",
}


def baseline(request):
    observation = request["observation"]
    if observation.get("installedBulb") == "broken":
        return "eject_bulb"
    if observation.get("switchOn") is False:
        return "flip_light_switch"
    return {
        "assistant": "ask_assistant",
        "floor": "pick_up_bulb",
        "hand": "install_bulb",
        "fixture": "reset_breaker",
    }[observation["bulb"]]


def no_handoff(request):
    # Show that the breaker alone doesn't fix an empty light, and a held bulb can't be picked up.
    return ("reset_breaker", "pick_up_bulb")[request["step"]] if request["step"] < 2 else "wait"


def write_atomic(path, value):
    pending = path.with_suffix(".tmp")
    pending.write_text(json.dumps(value), encoding="utf-8")
    pending.replace(path)


def load_json(path):
    return json.loads(path.read_text(encoding="utf-8"))


def policy_request(payload, feedback, scene_objects=False, action_descriptions=False):
    """Expose the optional experimental inputs without changing the base observation or action catalog."""
    if scene_objects and "sceneObjects" not in payload:
        raise RuntimeError("The test build does not provide a scene inventory. Rebuild without --no-build.")
    request = {key: value for key, value in payload.items()
               if (key != "lastRejection" or feedback and value is not None)
               and (key != "sceneObjects" or scene_objects)}
    if action_descriptions:
        try:
            request["actionDescriptions"] = {action: ACTION_DESCRIPTIONS[action] for action in payload["actions"]}
        except KeyError as error:
            raise RuntimeError(f"No reference description for catalog action {error}.") from error
    return request


def replay_v1(episode):
    """Schema 1 captured the basic fault before reasons or a second scenario existed."""
    return {
        "result": {key: 1 if key == "schema" else value
                   for key, value in episode["result"].items() if key != "feedback"},
        "steps": [{key: value for key, value in step.items() if key != "rejection"}
                  for step in episode["steps"]],
    }


def run(policy, no_build=False, *, scenario=BASIC_BLACKOUT, feedback=False, scene_objects=False,
        action_descriptions=False, decision_budget=DEFAULT_BUDGET):
    with tempfile.TemporaryDirectory(prefix="praystation-blackout-") as directory:
        mailbox = Path(directory)
        log = mailbox / "dotnet.log"
        command = [
            "dotnet", "test", "Content.IntegrationTests/Content.IntegrationTests.csproj",
            "--filter", f"FullyQualifiedName={TEST}", "-m:1", "-nr:false",
            "-p:UseSharedCompilation=false",
        ]
        if no_build:
            command.append("--no-build")
        env = {
            **os.environ,
            "PRAYSTATION_LAB_MAILBOX": str(mailbox),
            "PRAYSTATION_LAB_SCENARIO": scenario,
            "PRAYSTATION_LAB_BUDGET": str(decision_budget),
        }
        print("Starting the headless blackout lab…", file=sys.stderr)
        with log.open("wb") as stream, subprocess.Popen(
            command, cwd=ROOT, env=env, stdout=stream, stderr=subprocess.STDOUT
        ) as process:
            try:
                step = 0
                descriptions = None
                deadline = time.monotonic() + 1200
                while process.poll() is None:
                    if time.monotonic() >= deadline:
                        raise RuntimeError("The headless runner exceeded 20 minutes.")
                    request = mailbox / f"request-{step}.json"
                    if request.is_file():
                        payload = load_json(request)
                        allowed = tuple(payload["actions"])
                        decision = policy_request(payload, feedback, scene_objects, action_descriptions)
                        if action_descriptions:
                            current_descriptions = decision["actionDescriptions"]
                            if descriptions is None:
                                descriptions = current_descriptions.copy()
                            elif descriptions != current_descriptions:
                                raise RuntimeError("The action reference changed during the episode.")
                        action = policy(decision)
                        if not isinstance(action, str):
                            raise ValueError("A policy must return an action string.")
                        # Never persist arbitrary model output in the episode trace.
                        if action not in allowed:
                            action = "invalid"
                        write_atomic(mailbox / f"action-{step}.json", action)
                        step += 1
                    time.sleep(0.025)
                result = mailbox / "result.json"
                if process.returncode or not result.is_file():
                    tail = "\n".join(log.read_text(encoding="utf-8", errors="replace").splitlines()[-25:])
                    raise RuntimeError(f"The headless test did not produce an episode report.\n{tail}")
                summary = load_json(result)
                if (summary["schema"], summary["scenario"]) != (SCHEMA, scenario):
                    raise RuntimeError("The lab driver returned an incompatible scenario version.")
                if summary.pop("decisionBudget", DEFAULT_BUDGET) != decision_budget:
                    raise RuntimeError("The test build does not provide the requested decision budget; rebuild it.")
                if decision_budget != DEFAULT_BUDGET:
                    summary["decisionBudget"] = decision_budget
                summary["feedback"] = feedback
                steps = [load_json(mailbox / f"step-{i}.json") for i in range(summary["steps"])]
                if scene_objects:
                    summary["sceneObjects"] = True
                else:
                    for recorded_step in steps:
                        recorded_step.pop("sceneObjects", None)
                episode = {"result": summary, "steps": steps}
                if action_descriptions:
                    summary["actionDescriptions"] = True
                    episode["actionDescriptions"] = descriptions
                return episode
            finally:
                if process.poll() is None:
                    process.terminate()
                    try:
                        process.wait(timeout=5)
                    except subprocess.TimeoutExpired:
                        process.kill()
                        process.wait()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--policy", type=Path, help="trusted local .py file exporting choose_action(request)")
    source.add_argument("--no-handoff", action="store_true", help="run a negative control")
    source.add_argument("--replay", type=Path, help="reapply recorded actions and verify the resulting trace")
    parser.add_argument("--scenario", choices=SCENARIOS,
                        help="which fault to run (defaults to blackout-basic; replay uses the recorded scenario)")
    parser.add_argument("--feedback", action="store_true", help="give the policy a factual reason after a rejection")
    parser.add_argument("--scene-objects", action="store_true", help="describe the objects and crewmate at the fixture")
    parser.add_argument("--action-descriptions", action="store_true", help="describe the effect of every catalog action")
    parser.add_argument("--decision-budget", type=int, choices=range(DEFAULT_BUDGET, MAX_BUDGET + 1),
                        metavar=f"{DEFAULT_BUDGET}..{MAX_BUDGET}", help="maximum decisions for this episode (default 8)")
    parser.add_argument("--trace", type=Path, help="save a JSON episode, without overwriting an existing file")
    parser.add_argument("--no-build", action="store_true", help="reuse the integration-test build")
    args = parser.parse_args()
    try:
        if args.trace and args.trace.exists():
            raise ValueError(f"Trace already exists: {args.trace}")
        previous = None
        scenario = args.scenario or BASIC_BLACKOUT
        feedback = args.feedback
        scene_objects = args.scene_objects
        action_descriptions = args.action_descriptions
        decision_budget = args.decision_budget or DEFAULT_BUDGET
        if args.replay:
            if args.scenario or args.feedback or args.scene_objects or args.action_descriptions or args.decision_budget:
                raise ValueError("Replay takes its scenario and observation settings from the trace.")
            previous = load_json(args.replay)
            version = previous["result"]["schema"]
            scenario = previous["result"]["scenario"]
            feedback = previous["result"].get("feedback", False)
            scene_objects = previous["result"].get("sceneObjects", False)
            action_descriptions = previous["result"].get("actionDescriptions", False)
            decision_budget = previous["result"].get("decisionBudget", DEFAULT_BUDGET)
            if (version not in (1, SCHEMA) or scenario not in SCENARIOS
                    or type(decision_budget) is not int or not DEFAULT_BUDGET <= decision_budget <= MAX_BUDGET
                    or (version == 1 and scenario != BASIC_BLACKOUT)
                    or type(scene_objects) is not bool or type(action_descriptions) is not bool
                    or (version == 1 and (scene_objects or action_descriptions or decision_budget != DEFAULT_BUDGET))
                    or (version == SCHEMA and type(previous["result"].get("feedback")) is not bool)):
                raise ValueError("The replay is for an unsupported scenario or schema.")

            def policy(request):
                step = request["step"]
                if (step >= len(previous["steps"]) or request["observation"] != previous["steps"][step]["before"]
                        or request.get("sceneObjects") != previous["steps"][step].get("sceneObjects")):
                    raise ValueError(f"Replay diverged before step {step}.")
                if request.get("actionDescriptions") != previous.get("actionDescriptions"):
                    raise ValueError(f"Replay action reference diverged at step {step}.")
                return previous["steps"][step]["action"]
        elif args.policy:
            policy = runpy.run_path(str(args.policy.resolve())).get("choose_action")
            if not callable(policy):
                raise ValueError("The policy file must export choose_action(request).")
        else:
            policy = no_handoff if args.no_handoff else baseline
        episode = run(policy, args.no_build, scenario=scenario, feedback=feedback, scene_objects=scene_objects,
                      action_descriptions=action_descriptions, decision_budget=decision_budget)
        if previous is not None:
            if version == 1:
                episode = replay_v1(episode)
            if episode != previous:
                raise ValueError("Replayed actions did not reproduce the saved trace.")
        if args.trace:
            with args.trace.open("x", encoding="utf-8") as file:
                file.write(json.dumps(episode, indent=2) + "\n")
        print(json.dumps(episode["result"]))
        return 0
    except (OSError, KeyError, TypeError, ValueError, RuntimeError) as error:
        print(f"Blackout lab: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
