#!/usr/bin/env python3
"""Run or resume a bounded set of offline standalone episodes and exact replays."""
import argparse
import fcntl
import json
import os
from pathlib import Path
import re
import signal
import subprocess
import sys
import time

from praystation_live_blackout import LIVE_SCENARIOS, ROOT, SEARCH_SCENARIOS, load_json, supported_layout, valid_live_budget, write_atomic

RUNNER = ROOT / "Tools/praystation_live_blackout.py"
POLICIES = ("qwen", "qwen-grounded", "qwen-affordances", "qwen-map", "qwen-frontier", "scripted", "stay-put")
CASE_FIELDS = {"name", "scenario", "layout", "policy", "seed", "motion", "decisionBudget", "witness"}


class Deadline(RuntimeError):
    pass


class ReplayMismatch(RuntimeError):
    """The replay ran to an actual outcome but did not match the initial trace."""

    def __init__(self, path, comparison=None):
        super().__init__(f"Exact replay diverged: {path.name}")
        self.details = {"trace": path.name, **(comparison or {})}


def options(raw):
    if not isinstance(raw, dict) or set(raw) - CASE_FIELDS:
        raise ValueError("Unexpected case fields.")
    name = raw.get("name")
    if not isinstance(name, str) or re.fullmatch(r"[a-z0-9][a-z0-9-]{0,47}", name) is None:
        raise ValueError("Use simple, distinct lowercase case names.")
    if name in ("plan", "summary") or name.endswith("-replay"):
        raise ValueError(f"{name}: reserved output name.")
    scenario = raw.get("scenario")
    if scenario not in LIVE_SCENARIOS:
        raise ValueError(f"{name}: unknown scenario.")
    search = scenario in SEARCH_SCENARIOS
    layout = raw.get("layout", "corner" if search else None)
    if (search and not supported_layout(layout)) or (not search and layout is not None):
        raise ValueError(f"{name}: invalid layout.")
    motion = raw.get("motion", "tile")
    if motion not in ("tile", "physics") or motion == "physics" and not search:
        raise ValueError(f"{name}: invalid movement mode.")
    policy = raw.get("policy", "qwen")
    if policy not in POLICIES or (not search and policy not in ("qwen", "scripted")):
        raise ValueError(f"{name}: invalid offline policy.")
    seed = raw.get("seed", 101)
    budget = raw.get("decisionBudget", 24)
    if type(seed) is not int or not 1 <= seed <= 2**31 - 1 or not valid_live_budget(scenario, policy, budget):
        raise ValueError(f"{name}: invalid model seed or decision budget.")
    witness = raw.get("witness", False)
    if type(witness) is not bool:
        raise ValueError(f"{name}: witness must be true or false (headless only).")
    return dict(name=name, scenario=scenario, layout=layout, policy=policy, seed=seed, motion=motion,
                decisionBudget=budget, witness=witness)


def read_plan(path):
    raw = load_json(path)
    if not isinstance(raw, list) or not 1 <= len(raw) <= 100:
        raise ValueError("Supply a JSON array with 1–100 cases.")
    cases = [options(case) for case in raw]
    if len({case["name"] for case in cases}) != len(cases):
        raise ValueError("Duplicate case names.")
    return cases


def checked_trace(path, case, is_replay=False, model="qwen2.5:3b-instruct", *, allow_mismatch=False):
    data = load_json(path)
    summary = data["result"]
    if "replayMismatch" in data and not allow_mismatch:
        raise RuntimeError(f"{path.name}: a divergent replay cannot be used as evidence.")
    expect = {"scenario": case["scenario"], "backend": "standalone",
              "policy": "replay" if is_replay else case["policy"],
              "decisionBudget": case["decisionBudget"]}
    if not is_replay and case["policy"].startswith("qwen"):
        expect["seed"] = case["seed"]
        expect["model"] = model
    if case["layout"] is not None:
        expect["layout"] = case["layout"]
    if case["motion"] == "physics":
        expect["motion"] = "physics"
    if any(summary.get(k) != v for k, v in expect.items()):
        raise RuntimeError(f"{path.name}: trace does not match the pinned case.")
    steps = data["steps"]
    if (not steps or len(steps) != summary["steps"] or steps[0]["before"]["lightOn"] is True
            or summary["restored"] != (steps[-1]["after"]["lightOn"] is True)):
        raise RuntimeError(f"{path.name}: inconsistent actual game state.")
    if case["witness"]:
        expected = [True, False, True] if summary["restored"] else [True, False]
        if data.get("witness", {}).get("clientLightStates") != expected:
            raise RuntimeError(f"{path.name}: missing or mismatched witness.")
    return data


def stop_child(proc):
    if proc.poll() is not None:
        return
    proc.send_signal(signal.SIGINT)
    try:
        proc.wait(timeout=15)
    except subprocess.TimeoutExpired:
        proc.terminate()
        try:
            proc.wait(timeout=5)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait()


def call_case(case, output, port, deadline, env, original=None):
    replay = original is not None
    stem = case["name"] + ("-replay" if replay else "")
    target = output / (stem + ".json")
    model = env.get("PRAY_OLLAMA_MODEL", "qwen2.5:3b-instruct")
    if target.exists():
        return checked_trace(target, case, replay, model)
    remaining = deadline - time.monotonic()
    if remaining <= 5:
        raise Deadline("Work window ended before the next episode started.")
    unique = f"{stem}-{time.time_ns()}"
    pending = output / (unique + ".pending")
    log = output / (unique + ".log")
    cmd = [sys.executable, str(RUNNER), "--port", str(port),
           "--trace", str(pending), "--log", str(log)]
    if replay:
        cmd.extend(("--replay", str(original)))
    else:
        cmd.extend(("--scenario", case["scenario"], "--policy", case["policy"],
                    "--decision-budget", str(case["decisionBudget"])))
        if case["layout"] is not None:
            cmd.extend(("--layout", case["layout"], "--motion", case["motion"]))
    if case["witness"]:
        cmd.extend(("--witness", "headless"))
    process = subprocess.Popen(cmd, cwd=ROOT, env={**env, "PRAY_OLLAMA_SEED": str(case["seed"])},
                               stdin=subprocess.DEVNULL)
    try:
        code = process.wait(timeout=remaining)
    except subprocess.TimeoutExpired:
        raise Deadline(f"Work window ended during {stem}; saved replays were left untouched.") from None
    finally:
        stop_child(process)
    if replay and code == 1 and pending.is_file():
        observed = checked_trace(pending, case, replay, model, allow_mismatch=True)
        if isinstance(observed.get("replayMismatch"), dict):
            diagnostic = pending.with_suffix(".diverged.json")
            pending.replace(diagnostic)
            raise ReplayMismatch(diagnostic, observed["replayMismatch"])
    if code not in ((0,) if replay else (0, 2)) or not pending.exists():
        raise RuntimeError(f"{stem}: runner failed before a verified outcome; inspect {log.name}.")
    data = checked_trace(pending, case, replay, model)
    pending.replace(target)
    return data


def run_cases(cases, output, port, deadline, env):
    completed, divergent = {}, {}

    def checkpoint():
        write_atomic(output / "summary.json", {"requested": len(cases), "completed": completed,
                                               "divergent": divergent})

    try:
        for case in cases:
            name = case["name"]
            path = output / (name + "-replay.json")
            first = call_case(case, output, port, deadline, env)
            try:
                replay = call_case(case, output, port, deadline, env, output / (name + ".json"))
                if first["steps"] != replay["steps"] or first["result"]["restored"] != replay["result"]["restored"]:
                    raise ReplayMismatch(path)
            except ReplayMismatch as error:
                divergent[name] = {**error.details, "observedRestored": first["result"]["restored"],
                                   "exactReplay": False}
                checkpoint()
                continue
            completed[name] = {**first["result"], "exactReplay": True}
            checkpoint()
    finally:
        checkpoint()
    return completed, divergent


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--manifest", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True, help="private output directory outside the checkout")
    parser.add_argument("--port", type=int, default=12139)
    parser.add_argument("--minutes", type=int, default=30)
    args = parser.parse_args()
    if not 1024 <= args.port <= 65535 or not 1 <= args.minutes <= 300:
        parser.error("Use a local port 1024–65535 and a run window of 1–300 minutes.")
    if ROOT == args.out.resolve() or ROOT in args.out.resolve().parents:
        parser.error("Use an output directory outside the checkout.")
    os.umask(0o077)
    env = {k: v for k, v in os.environ.items() if k != "TYPESAFE_API_KEY"}
    try:
        cases = read_plan(args.manifest)
        git = lambda *which: subprocess.check_output(["git", "-C", str(ROOT), *which], text=True).strip()
        if git("status", "--porcelain", "--untracked-files=normal"):
            raise ValueError("Use a committed, clean checkout to pin repeatability.")
        plan = {"commit": git("rev-parse", "HEAD"), "cases": cases,
                "model": env.get("PRAY_OLLAMA_MODEL", "qwen2.5:3b-instruct")}
        args.out.mkdir(mode=0o700, parents=True, exist_ok=True)
        with (args.out / ".batch.lock").open("a") as lock:
            fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
            pinned = args.out / "plan.json"
            if pinned.is_file() and load_json(pinned) != plan:
                raise ValueError("Output directory is pinned to different code, model, or cases.")
            if not pinned.is_file():
                write_atomic(pinned, plan)
            deadline = time.monotonic() + 60 * args.minutes
            completed, divergent = run_cases(cases, args.out, args.port, deadline, env)
        if divergent:
            print(f"Live batch: {len(divergent)} case(s) replayed differently; verified cases are retained.", file=sys.stderr)
            return 1
        return 0
    except Deadline as error:
        print(f"Live batch: {error}", file=sys.stderr)
        return 3
    except (OSError, KeyError, TypeError, ValueError, RuntimeError, subprocess.SubprocessError) as error:
        print(f"Live batch: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
