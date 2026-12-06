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
SCENARIO = "blackout-basic"
SCHEMA = 1


def baseline(request):
    observation = request["observation"]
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


def run(policy, no_build=False):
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
        env = {**os.environ, "PRAYSTATION_LAB_MAILBOX": str(mailbox)}
        print("Starting the headless blackout lab…", file=sys.stderr)
        with log.open("wb") as stream, subprocess.Popen(
            command, cwd=ROOT, env=env, stdout=stream, stderr=subprocess.STDOUT
        ) as process:
            try:
                step = 0
                deadline = time.monotonic() + 1200
                while process.poll() is None:
                    if time.monotonic() >= deadline:
                        raise RuntimeError("The headless runner exceeded 20 minutes.")
                    request = mailbox / f"request-{step}.json"
                    if request.is_file():
                        payload = load_json(request)
                        allowed = tuple(payload["actions"])
                        action = policy(payload)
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
                if (summary["schema"], summary["scenario"]) != (SCHEMA, SCENARIO):
                    raise RuntimeError("The lab driver returned an incompatible scenario version.")
                steps = [load_json(mailbox / f"step-{i}.json") for i in range(summary["steps"])]
                return {"result": summary, "steps": steps}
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
    parser.add_argument("--trace", type=Path, help="save a JSON episode, without overwriting an existing file")
    parser.add_argument("--no-build", action="store_true", help="reuse the integration-test build")
    args = parser.parse_args()
    try:
        if args.trace and args.trace.exists():
            raise ValueError(f"Trace already exists: {args.trace}")
        previous = None
        if args.replay:
            previous = load_json(args.replay)
            if (previous["result"]["schema"], previous["result"]["scenario"]) != (SCHEMA, SCENARIO):
                raise ValueError("The replay is for a different scenario or schema.")

            def policy(request):
                step = request["step"]
                if step >= len(previous["steps"]) or request["observation"] != previous["steps"][step]["before"]:
                    raise ValueError(f"Replay diverged before step {step}.")
                return previous["steps"][step]["action"]
        elif args.policy:
            policy = runpy.run_path(str(args.policy.resolve())).get("choose_action")
            if not callable(policy):
                raise ValueError("The policy file must export choose_action(request).")
        else:
            policy = no_handoff if args.no_handoff else baseline
        episode = run(policy, args.no_build)
        if previous is not None and episode != previous:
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
