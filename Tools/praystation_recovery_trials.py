#!/usr/bin/env python3
"""Run paired Blackout Lab feedback, scene, or action-reference trials against the same local Ollama model."""

import argparse
import json
import os
from pathlib import Path
import subprocess
import sys

TOOLS = Path(__file__).resolve().parent
SCENARIOS = ("blackout-basic", "blackout-switch")


def run_trial(output, scenario, seed, treatment=None, *, scene_objects=False):
    condition = treatment or "control"
    trace = output / f"{scenario}-{seed}-{condition}.json"
    command = [sys.executable, str(TOOLS / "praystation_blackout.py"), "--no-build",
               "--scenario", scenario, "--policy", str(TOOLS / "praystation_ollama_policy.py"),
               "--trace", str(trace)]
    if scene_objects:
        command.append("--scene-objects")
    if treatment:
        command.append(f"--{treatment}")
    subprocess.run(command, env={**os.environ, "PRAY_OLLAMA_SEED": str(seed)}, check=True)
    episode = json.loads(trace.read_text(encoding="utf-8"))
    return {"seed": seed, "trace": trace.name, **episode["result"]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="new directory for replayable traces")
    parser.add_argument("--seed", type=int, action="append", help="repeat to specify seeds (default: 11, 22, 33)")
    comparison = parser.add_mutually_exclusive_group()
    comparison.add_argument("--compare-scene", action="store_true",
                            help="compare explicit scene objects instead of rejection feedback")
    comparison.add_argument("--compare-actions", action="store_true",
                            help="compare action descriptions, with the same scene inventory in both arms")
    args = parser.parse_args()
    seeds = args.seed or [11, 22, 33]
    if len(set(seeds)) != len(seeds) or not all(0 <= seed <= 2**31 - 1 for seed in seeds):
        parser.error("Use distinct non-negative 32-bit seeds.")
    args.output.mkdir()
    results = []
    treatment = ("action-descriptions" if args.compare_actions else
                 "scene-objects" if args.compare_scene else "feedback")
    for scenario in SCENARIOS:
        for index, seed in enumerate(seeds):
            # Alternate order within pairs to balance any execution-order effects.
            for condition in (None, treatment) if index % 2 == 0 else (treatment, None):
                results.append(run_trial(args.output.resolve(), scenario, seed, condition,
                                         scene_objects=args.compare_actions))
    report = {"model": os.environ.get("PRAY_OLLAMA_MODEL", "qwen2.5:3b-instruct"), "trials": results}
    if args.compare_scene or args.compare_actions:
        report["comparison"] = treatment
    (args.output / "summary.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
