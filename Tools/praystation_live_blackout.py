#!/usr/bin/env python3
"""Exercise the local Blackout Lab in a standalone loopback-only game server."""
import argparse
from contextlib import contextmanager, ExitStack
import json
import os
from pathlib import Path
import shutil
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

SERVER = ROOT / "bin/Content.Server/Content.Server.dll"
CLIENT = ROOT / "bin/Content.Client/Content.Client.dll"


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
            if not steps or steps[0]["before"]["lightOn"] or summary["restored"] != steps[-1]["after"]["lightOn"]:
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
        except (URLError, TimeoutError):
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


def run(policy, scenario, budget, port, log, pace=0, witness_mode=None, hold=0):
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
        if witness:
            observed = [load_json(path) for path in sorted(witness_data.glob("praystation-witness-*.json"),
                        key=lambda file: int(file.stem.rsplit("-", 1)[-1]))]
            if observed != ([True, False, True] if episode["result"]["restored"] else [True, False]):
                raise RuntimeError("The independent client did not record the expected light transitions.")
            episode["witness"] = {"mode": witness_mode, "clientLightStates": observed}
        if hold:
            time.sleep(hold)
        return episode


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group()
    source.add_argument("--policy", choices=("qwen", "jev", "scripted", "no-handoff"))
    source.add_argument("--replay", type=Path, help="execute a saved live trace on a fresh game server without a model")
    parser.add_argument("--allow-hosted", action="store_true", help="explicitly authorize hosted Jev decisions")
    parser.add_argument("--plugin-mailbox", type=Path, help="empty mailbox with an authorized Jev plugin broker")
    parser.add_argument("--scenario", choices=SCENARIOS)
    parser.add_argument("--decision-budget", type=int, choices=range(8, MAX_BUDGET + 1), metavar="8..24")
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
    budget = args.decision_budget or (DEFAULT_BUDGET if policy_name == "jev" else MAX_BUDGET)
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
        policy = {"qwen": qwen, "scripted": baseline, "no-handoff": no_handoff}[policy_name]
    previous = None
    try:
        if args.replay:
            if args.scenario or args.decision_budget:
                parser.error("Replay takes the scenario and budget from the saved trace.")
            previous = load_json(args.replay)
            if previous["result"]["backend"] != "standalone":
                raise ValueError("This runner replays standalone traces only.")
            scenario = previous["result"]["scenario"]
            budget = previous["result"]["decisionBudget"]
            if scenario not in SCENARIOS or not isinstance(budget, int) or not 8 <= budget <= MAX_BUDGET:
                raise ValueError("The replay specifies an unsupported scenario or budget.")
            policy_name = "replay"
            policy = lambda request: previous["steps"][request["step"]]["action"]
        elif policy_name == "no-handoff" and scenario != BASIC_BLACKOUT:
            parser.error("The no-handoff control is specific to blackout-basic.")

        episode = run(policy, scenario, budget, args.port, args.log, args.pace, args.witness, args.hold)
        if previous is not None:
            expected = {k: v for k, v in previous["result"].items() if k not in ("policy", "model", "seed")}
            if episode["result"] != expected or episode["steps"] != previous["steps"]:
                raise RuntimeError("The fresh server did not reproduce the saved actions and game state.")
        episode["result"]["policy"] = policy_name
        if policy_name == "qwen":
            episode["result"]["model"] = os.environ.get("PRAY_OLLAMA_MODEL", "qwen2.5:3b-instruct")
            episode["result"]["seed"] = int(os.environ.get("PRAY_OLLAMA_SEED", "101"))
        with args.trace.open("x", encoding="utf-8") as file:
            file.write(json.dumps(episode, indent=2) + "\n")
        print(json.dumps({**episode["result"], **({"witness": episode["witness"]} if "witness" in episode else {})}))
        return 0 if episode["result"]["restored"] or policy_name in ("no-handoff", "replay") else 2
    except (OSError, KeyError, TypeError, IndexError, ValueError, RuntimeError) as error:
        print(f"Live Blackout Lab: {error}. Server log destination: {args.log}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
