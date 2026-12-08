#!/usr/bin/env python3
"""Exercise the local Blackout Lab in a standalone loopback-only game server."""
import argparse
from collections import deque
from contextlib import contextmanager, ExitStack
from functools import partial
import json
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import sys
import tempfile
import time
from urllib.error import URLError
from urllib.request import ProxyHandler, build_opener

from praystation_blackout import (
    BASIC_BLACKOUT, DEFAULT_BUDGET, MAX_BUDGET, ROOT, SCENARIOS, SCHEMA, baseline, load_json,
    no_handoff, policy_request, write_atomic,
)
from praystation_explore_policy import choose_action as qwen
from praystation_ollama_policy import NoRedirect
from praystation_agent import hosted_policy
from praystation_jev_policy import choose_action as plugin_bridge

SEARCH_SCENARIOS = ("blackout-search", "blackout-search-compound", "blackout-search-handoff")
LIVE_SCENARIOS = (*SCENARIOS, "blackout-compound", *SEARCH_SCENARIOS)
LAYOUTS = ("corner", "fork", "zigzag", "ring", "alley")
DIRECTIONS = {"north": (0, 1), "east": (1, 0), "south": (0, -1), "west": (-1, 0)}

SERVER = ROOT / "bin/Content.Server/Content.Server.dll"
CLIENT = ROOT / "bin/Content.Client/Content.Client.dll"
EXTENDED_SEARCH_BUDGET = 72
EXTENDED_REPAIR_LIMIT = 12


def valid_live_budget(scenario, policy, budget):
    if type(budget) is not int:
        return False
    if policy == "jev":
        return budget == DEFAULT_BUDGET
    maximum = (EXTENDED_SEARCH_BUDGET if scenario in SEARCH_SCENARIOS
               and policy in ("qwen-frontier", "scripted", "replay") else MAX_BUDGET)
    return 8 <= budget <= maximum


def supported_layout(name):
    return isinstance(name, str) and (name in LAYOUTS or re.fullmatch(r"(?:generated|looped)-[1-9][0-9]{0,5}", name) is not None)


def layout_argument(value):
    if not supported_layout(value):
        raise argparse.ArgumentTypeError("Use a named room or a generated-/looped- seed from 1 to 999999.")
    return value


def search_control():
    """Deterministic smoke control. Uses only exposed tiles and local interactions."""
    seen = set()
    stack = []

    def choose(request):
        obs, scene = request["observation"], request["sceneObjects"]
        switch = scene.get("lightSwitch")
        fixture = scene.get("lightFixture")
        if "assistant" in scene:
            assistant = scene["assistant"]
            if assistant and assistant["withinReach"] and assistant["holdingBulb"]:
                return "ask_assistant"
            if (scene.get("looseBulb") or {}).get("withinReach") and obs["hands"] != "holding bulb":
                return "pick_up_bulb"
            if fixture and fixture["withinReach"]:
                if obs["hands"] == "holding bulb":
                    return "install_bulb"
                if (scene.get("breaker") or {}).get("withinReach") and not scene["breaker"]["on"]:
                    return "reset_breaker"
        if fixture and fixture["withinReach"]:
            if obs["installedBulb"] == "broken":
                return "eject_bulb"
            if obs["installedBulb"] == "empty":
                if obs["hands"] == "holding bulb":
                    return "install_bulb"
                if (scene.get("looseBulb") or {}).get("withinReach"):
                    return "pick_up_bulb"
        if switch and switch["withinReach"] and not switch["on"]:
            return "flip_light_switch"
        now = obs["position"]["x"], obs["position"]["y"]
        seen.add(now)
        choices = {name: (now[0] + dx, now[1] + dy) for name, (dx, dy) in DIRECTIONS.items()
                   if scene["adjacentTiles"][name] == "floor"}
        for name, tile in choices.items():
            if tile not in seen:
                stack.append(now)
                return "move_" + name
        if stack:
            previous = stack.pop()
            return next("move_" + name for name, tile in choices.items() if tile == previous)
        return "wait"

    return choose


class FrontierPolicy:
    """Optional hybrid: deterministic exploration over observed cells, model-operated repair."""
    def __init__(self, repair, *, repair_limit=None):
        self.repair = repair
        self.repair_limit = repair_limit
        self.budget_waits = 0
        self.explored = set()
        self.world = {}
        self.failed_edges = {}
        self.pending_edge = None
        self.controller_decisions = 0
        self.repair_policy_decisions = 0

    def choose(self, request):
        scene = request["sceneObjects"]
        position = request["observation"]["position"]
        here = (position["x"], position["y"])
        if self.pending_edge is not None:
            edge = self.pending_edge
            if here == edge[0]:
                self.failed_edges[edge] = self.failed_edges.get(edge, 0) + 1
            else:
                self.failed_edges.pop(edge, None)
            self.pending_edge = None
        # A nearby switch can be reachable before the fixture itself. Do not trap
        # the policy in repair mode while the work area is still physically inaccessible.
        fixture = scene.get("lightFixture") or {}
        nearby = [obj for key in ("lightSwitch", "looseBulb", "assistant")
                  if (obj := scene.get(key)) is not None]
        if (breaker := scene.get("breaker")) is not None and not breaker["on"]:
            nearby.append(breaker)
        work_area_reached = fixture.get("withinReach") is True and all(
            item.get("withinReach") is True for item in nearby)
        if work_area_reached:
            if self.repair_limit is not None and self.repair_policy_decisions >= self.repair_limit:
                self.budget_waits += 1
                return "wait"
            # At the work area the local model still chooses real, bounded interactions.
            # Do not let a navigation choice undo reaching the work area in this hybrid mode.
            interactions = [action for action in request["actions"] if not action.startswith("move_")]
            candidate = {**request, "actions": interactions,
                         "actionDescriptions": {k: request["actionDescriptions"][k] for k in interactions}}
            self.repair_policy_decisions += 1
            return self.repair(candidate)

        self.controller_decisions += 1
        self.explored.add(here)
        self.world[here] = {name: (here[0] + dx, here[1] + dy)
                            for name, (dx, dy) in DIRECTIONS.items()
                            if scene["adjacentTiles"][name] == "floor"}
        queue = deque([(here, None)])
        visited = {here}
        while queue:
            current, first = queue.popleft()
            if current not in self.explored and first is not None:
                name = first.removeprefix("move_")
                self.pending_edge = (here, self.world[here][name])
                return first
            for name, neighbour in self.world.get(current, {}).items():
                # Floor says where a step should be possible, not whether stock
                # movement actually got through. Treat two failures as a blocked
                # directed edge for this episode and keep exploring other routes.
                if neighbour not in visited and self.failed_edges.get((current, neighbour), 0) < 2:
                    visited.add(neighbour)
                    queue.append((neighbour, first or "move_" + name))
        return "wait"


def server_command(dotnet, data, config, port, name):
    cvars = {
        "net.port": port, "net.bindto": "127.0.0.1", "net.upnp": "false",
        "status.enabled": "true", "status.bind": f"127.0.0.1:{port}",
        "hub.advertise": "false", "auth.mode": 2, "console.loginlocal": "false",
        "console.login_host_user": "", "game.hostname": name,
        "game.defaultpreset": "Extended", "game.lobbyenabled": "false", "game.map": "Packed",
        "game.map_rotation": "false", "game.auto_pause_empty": "false", "praystation.power_drill": "true",
    }
    cmd = [dotnet, str(SERVER), "--data-dir", str(data), "--config-file", str(config)]
    for key, value in cvars.items():
        cmd.extend(("--cvar", f"{key}={value}"))
    return cmd


def drive(process, mailbox, policy, budget, pace, episode_deadline, witness=None):
    sent = []
    policy_time = []
    started = time.monotonic()
    while time.monotonic() < episode_deadline:
        error = mailbox / "error.json"
        if error.is_file():
            raise RuntimeError(load_json(error)["reason"])
        result = mailbox / "result.json"
        if result.is_file():
            summary = load_json(result)
            if (summary["schema"], summary["backend"], summary["decisionBudget"], summary["steps"]) != (
                    SCHEMA, "standalone", budget, len(sent)):
                raise RuntimeError("The live server returned an incompatible episode.")
            steps = [load_json(mailbox / f"step-{i}.json") for i in range(len(sent))]
            if any(step["before"] != observation or step["action"] != action or step["step"] != i
                   for i, (step, (observation, action)) in enumerate(zip(steps, sent))):
                raise RuntimeError("The live server did not apply the recorded actions to the recorded observations.")
            if (not steps or steps[0]["before"]["lightOn"] is True
                    or summary["restored"] != (steps[-1]["after"]["lightOn"] is True)):
                raise RuntimeError("The live server returned inconsistent light state.")
            return {"result": summary, "steps": steps, "metrics": {
                "policySeconds": policy_time,
                "episodeSeconds": round(time.monotonic() - started, 3),
            }}
        if process.poll() is not None:
            raise RuntimeError(f"The standalone server exited ({process.returncode}) before producing a result.")
        if witness is not None and witness.poll() is not None:
            raise RuntimeError(f"The witness client exited ({witness.returncode}) before producing observations.")
        index = len(sent)
        request = mailbox / f"request-{index}.json"
        if request.is_file():
            payload = load_json(request)
            if index >= budget or payload["step"] != index:
                raise RuntimeError("Unexpected action index.")
            requested_at = time.monotonic()
            decision = policy(policy_request(payload, feedback=False, scene_objects=True, action_descriptions=True))
            policy_time.append(round(time.monotonic() - requested_at, 3))
            action = decision if isinstance(decision, str) and decision in payload["actions"] else "invalid"
            if pace:
                time.sleep(pace)
            write_atomic(mailbox / f"action-{index}.json", action)
            sent.append((payload["observation"], action))
        else:
            time.sleep(0.05)
    raise RuntimeError("The standalone episode exceeded 15 minutes.")


def wait_ready(process, port, name):
    http = build_opener(ProxyHandler({}), NoRedirect())
    deadline = time.monotonic() + 180
    while time.monotonic() < deadline:
        if process.poll() is not None:
            raise RuntimeError(f"The game server exited while starting ({process.returncode}).")
        try:
            with http.open(f"http://127.0.0.1:{port}/status", timeout=1) as response:
                status = json.load(response)
            if status["name"] != name:
                raise RuntimeError(f"Local port {port} is already in use.")
            if status["run_level"] == 1:
                return
        except (URLError, socket.timeout, TimeoutError):
            pass
        time.sleep(0.25)
    raise RuntimeError("The live game server did not start a round within three minutes.")


@contextmanager
def child(cmd, env, log):
    with log.open("xb") as output, subprocess.Popen(
        cmd, cwd=ROOT, env=env, stdin=subprocess.DEVNULL, stdout=output, stderr=subprocess.STDOUT,
    ) as process:
        try:
            yield process
        finally:
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()


def run(policy, scenario, budget, port, log, pace=0, witness_mode=None, hold=0, layout=None, motion=None):
    dotnet = shutil.which("dotnet")
    if dotnet is None or not SERVER.is_file():
        raise RuntimeError("Install the pinned .NET SDK and build Content.Server before running this lab.")
    if witness_mode and not CLIENT.is_file():
        raise RuntimeError("Build Content.Client before requesting an independent witness.")
    with tempfile.TemporaryDirectory(prefix="praystation-live-") as directory, ExitStack() as processes:
        root = Path(directory)
        mailbox = root / "mailbox"
        mailbox.mkdir()
        data = root / "server-data"
        data.mkdir()
        config = root / "server.toml"
        config.touch()
        env = {k: v for k, v in os.environ.items()
               if k != "TYPESAFE_API_KEY" and not k.startswith(("ROBUST_AUTH", "SS14_AUTH", "PRAYSTATION_LIVE_"))}
        name = f"Praystation Live Blackout Lab {root.name.rsplit('-', 1)[-1]}"
        witness_env = {}
        if witness_mode:
            witness_root = root / "witness"
            witness_bin = witness_root / "bin/Content.Client"
            shutil.copytree(CLIENT.parent, witness_bin, ignore=shutil.ignore_patterns("user_data"), symlinks=True)
            (witness_root / "Resources").symlink_to(ROOT / "Resources", target_is_directory=True)
            (witness_root / "RobustToolbox").symlink_to(ROOT / "RobustToolbox", target_is_directory=True)
            witness_data = witness_bin / "user_data"
            witness_data.mkdir()
            witness_env["PRAYSTATION_LIVE_LAB_WITNESS_DATA"] = str(witness_data)
        server = processes.enter_context(child(server_command(dotnet, data, config, port, name), {
            **env, "PRAYSTATION_LIVE_LAB_MAILBOX": str(mailbox),
            "PRAYSTATION_LIVE_LAB_SCENARIO": scenario,
            "PRAYSTATION_LIVE_LAB_BUDGET": str(budget), **witness_env,
            **({"PRAYSTATION_LIVE_LAB_LAYOUT": layout} if layout else {}),
            **({"PRAYSTATION_LIVE_LAB_PHYSICAL_MOVES": "1"} if motion == "physics" else {}),
        }, log))
        wait_ready(server, port, name)
        witness = None
        if witness_mode:
            cmd = [dotnet, str(witness_bin / CLIENT.name), "--self-contained", "--username", "BlackoutWitness", "--connect",
                   "--connect-address", f"127.0.0.1:{port}", "--cvar", "discord.enabled=false",
                   "--cvar", "display.windowmode=0", "--cvar", "display.max_fps=40"]
            if witness_mode == "headless":
                cmd.append("--headless")
            witness = processes.enter_context(child(cmd, env, log.with_suffix(".witness.log")))
        episode = drive(server, mailbox, policy, budget, pace, time.monotonic() + 900, witness)
        if episode["result"]["scenario"] != scenario:
            raise RuntimeError("The server ran a different fault.")
        if episode["result"].get("layout") != layout:
            raise RuntimeError("The server ran a different layout.")
        if episode["result"].get("motion") != motion:
            raise RuntimeError("The server ran a different movement mode.")
        if witness:
            observed = [load_json(path) for path in sorted(witness_data.glob("praystation-witness-*.json"),
                        key=lambda file: int(file.stem.rsplit("-", 1)[-1]))]
            if observed != ([True, False, True] if episode["result"]["restored"] else [True, False]):
                raise RuntimeError("The independent client did not record the expected light transitions.")
            episode["witness"] = {"mode": witness_mode, "clientLightStates": observed}
        if hold:
            time.sleep(hold)
        return episode


def compare_replay(actual, expected):
    result = {k: v for k, v in expected["result"].items() if k not in ("policy", "model", "seed")}
    steps, baseline = actual["steps"], expected["steps"]
    if actual["result"] == result and steps == baseline:
        return None
    first = next((i for i, (a, b) in enumerate(zip(steps, baseline)) if a != b), None)
    if first is None and len(steps) != len(baseline):
        first = min(len(steps), len(baseline))
    return {"firstDifferentStep": first, "actualSteps": len(steps), "expectedSteps": len(baseline),
            "resultMatches": actual["result"] == result}

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--policy", choices=("qwen", "qwen-grounded", "qwen-affordances", "qwen-map", "qwen-frontier", "jev", "scripted", "no-handoff", "stay-put"))
    source.add_argument("--replay", type=Path, help="execute a saved live trace on a fresh game server without a model")
    parser.add_argument("--allow-hosted", action="store_true", help="explicitly authorize hosted Jev decisions")
    parser.add_argument("--plugin-mailbox", type=Path, help="empty mailbox with an authorized Jev plugin broker")
    parser.add_argument("--scenario", choices=LIVE_SCENARIOS)
    parser.add_argument("--layout", type=layout_argument, help="named room or generated-/looped- seed for a search scenario")
    parser.add_argument("--motion", choices=("tile", "physics"), help="test-only movement mode for search")
    parser.add_argument("--decision-budget", type=int, metavar="8..72",
                        help="up to 24 by default; up to 72 for hybrid search or scripted search")
    parser.add_argument("--port", type=int, default=12127, help="private 127.0.0.1 port")
    parser.add_argument("--pace", type=float, default=0, help="delay each action up to ten seconds")
    parser.add_argument("--witness", choices=("headless", "graphical"),
                        help="check the light's replicated appearance in a separate game client")
    parser.add_argument("--hold", type=float, default=0, help="keep a completed graphical scene visible for up to 60 seconds")
    parser.add_argument("--trace", type=Path, required=True)
    parser.add_argument("--log", type=Path, required=True)
    args = parser.parse_args()
    if not 1024 <= args.port <= 65535 or not 0 <= args.pace <= 10:
        parser.error("Use a port between 1024 and 65535 and a pace between 0 and 10 seconds.")
    if not 0 <= args.hold <= 60 or args.hold and args.witness != "graphical":
        parser.error("--hold requires a graphical witness and must be 0 to 60 seconds.")
    paths = [args.trace, args.log]
    if args.witness:
        paths.append(args.log.with_suffix(".witness.log"))
    if len({path.resolve() for path in paths}) != len(paths) or any(path.exists() for path in paths):
        parser.error("Trace, log and optional witness log paths must be distinct and new.")
    policy_name = args.policy or "qwen"
    scenario = args.scenario or BASIC_BLACKOUT
    search = scenario in SEARCH_SCENARIOS
    layout = args.layout or ("corner" if search else None)
    motion = "physics" if args.motion == "physics" else None
    if args.motion and not search:
        parser.error("--motion requires a search scenario.")
    if args.layout and not search:
        parser.error("--layout requires a search scenario.")
    if search and policy_name == "jev":
        parser.error("Search scenarios currently use local evaluation only.")
    if not search and policy_name in ("stay-put", "qwen-grounded", "qwen-affordances", "qwen-map", "qwen-frontier"):
        parser.error(f"{policy_name} is specific to search scenarios.")
    budget = args.decision_budget if args.decision_budget is not None else (
        DEFAULT_BUDGET if policy_name == "jev" else MAX_BUDGET)
    if not args.replay and policy_name != "jev" and not valid_live_budget(scenario, policy_name, budget):
        parser.error("Use a supported decision budget for this fault and policy.")
    frontier = None
    if policy_name == "jev":
        if not args.allow_hosted or budget != DEFAULT_BUDGET:
            parser.error("Jev needs --allow-hosted and is capped at eight decisions.")
        api_key = os.environ.pop("TYPESAFE_API_KEY", "").strip()
        if args.plugin_mailbox:
            if not args.plugin_mailbox.is_dir() or any(args.plugin_mailbox.iterdir()):
                parser.error("--plugin-mailbox must be a fresh, empty directory.")
            os.environ["PRAY_JEV_MAILBOX"] = str(args.plugin_mailbox.resolve())
            policy = plugin_bridge
        elif api_key:
            policy = hosted_policy(api_key)
        else:
            parser.error("Set the key securely or use --plugin-mailbox.")
    else:
        if args.allow_hosted or args.plugin_mailbox:
            parser.error("Hosted options are only available with --policy jev.")
        grounded_affordances = partial(qwen, grounded_navigation=True, visible_affordances=True)
        if policy_name == "qwen-frontier":
            frontier = FrontierPolicy(grounded_affordances,
                                      repair_limit=EXTENDED_REPAIR_LIMIT if budget > MAX_BUDGET else None)
            policy = frontier.choose
        else:
            policy = {"qwen": qwen, "qwen-grounded": partial(qwen, grounded_navigation=True),
                      "qwen-affordances": grounded_affordances,
                      "qwen-map": partial(qwen, grounded_navigation=True, visible_affordances=True, survey_map=True),
                      "scripted": search_control() if search else baseline,
                      "no-handoff": no_handoff, "stay-put": lambda _: "wait"}[policy_name]
    previous = None
    try:
        if args.replay:
            if args.scenario or args.decision_budget or args.layout or args.motion:
                parser.error("Replay takes the scenario and budget from the saved trace.")
            previous = load_json(args.replay)
            if previous["result"]["backend"] != "standalone":
                raise ValueError("This runner replays standalone traces only.")
            scenario = previous["result"]["scenario"]
            budget = previous["result"]["decisionBudget"]
            layout = previous["result"].get("layout")
            motion = previous["result"].get("motion")
            if motion is not None and (motion != "physics" or scenario not in SEARCH_SCENARIOS):
                raise ValueError("The replay specifies an unsupported movement mode.")
            if (not supported_layout(layout) if scenario in SEARCH_SCENARIOS else layout is not None):
                raise ValueError("The replay specifies an unsupported layout.")
            recorded_policy = previous["result"].get("policy")
            if scenario not in LIVE_SCENARIOS or not valid_live_budget(scenario, recorded_policy, budget):
                raise ValueError("The replay specifies an unsupported scenario or budget.")
            policy_name = "replay"
            def policy(request):
                index = request["step"]
                if index >= len(previous["steps"]):
                    return "wait"  # Preserve longer divergent runs; never certify them.
                return previous["steps"][index]["action"]
        elif policy_name == "no-handoff" and scenario != BASIC_BLACKOUT:
            parser.error("The no-handoff control is specific to blackout-basic.")

        episode = run(policy, scenario, budget, args.port, args.log, args.pace, args.witness, args.hold, layout, motion)
        if previous is not None:
            comparison = compare_replay(episode, previous)
            if comparison is not None:
                # A mismatched replay is useful evidence, but is never certified
                # as a valid result by the command or the batch runner.
                episode["result"]["policy"] = "replay"
                episode["replayMismatch"] = comparison
                with args.trace.open("x", encoding="utf-8") as file:
                    file.write(json.dumps(episode, indent=2) + "\n")
                raise RuntimeError("The fresh server did not reproduce the saved actions and game state.")
        episode["result"]["policy"] = policy_name
        if policy_name in ("qwen", "qwen-grounded", "qwen-affordances", "qwen-map", "qwen-frontier"):
            episode["result"]["model"] = os.environ.get("PRAY_OLLAMA_MODEL", "qwen2.5:3b-instruct")
            episode["result"]["seed"] = int(os.environ.get("PRAY_OLLAMA_SEED", "101"))
        if frontier is not None:
            if frontier.repair_limit is not None:
                episode["metrics"]["repairDecisionLimit"] = frontier.repair_limit
                episode["metrics"]["repairBudgetWaits"] = frontier.budget_waits
            episode["metrics"]["controllerDecisions"] = frontier.controller_decisions
            episode["metrics"]["repairPolicyDecisions"] = frontier.repair_policy_decisions
        with args.trace.open("x", encoding="utf-8") as file:
            file.write(json.dumps(episode, indent=2) + "\n")
        print(json.dumps({**episode["result"], **({"witness": episode["witness"]} if "witness" in episode else {})}))
        return 0 if episode["result"]["restored"] or policy_name in ("no-handoff", "stay-put", "replay") else 2
    except (OSError, KeyError, TypeError, IndexError, ValueError, RuntimeError) as error:
        print(f"Live Blackout Lab: {error}. Server log destination: {args.log}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
