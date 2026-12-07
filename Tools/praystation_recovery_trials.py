#!/usr/bin/env python3
"""Run paired Blackout Lab feedback trials against the same local Ollama model."""

import argparse
import json
import os
from pathlib import Path
import subprocess
import sys

TOOLS = Path(__file__).resolve().parent
SCENARIOS = ("blackout-basic", "blackout-switch")


def run_trial(output, scenario, seed, feedback):
    condition = "feedback" if feedback else "control"
    trace = output / f"{scenario}-{seed}-{condition}.json"
    command = [sys.executable, str(TOOLS / "praystation_blackout.py"), "--no-build",
               "--scenario", scenario, "--policy", str(TOOLS / "praystation_ollama_policy.py"),
               "--trace", str(trace)]
    if feedback:
        command.append("--feedback")
    subprocess.run(command, env={**os.environ, "PRAY_OLLAMA_SEED": str(seed)}, check=True)
    episode = json.loads(trace.read_text(encoding="utf-8"))
    return {"seed": seed, "trace": trace.name, **episode["result"]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="new directory for replayable traces")
    parser.add_argument("--seed", type=int, action="append", help="repeat to specify seeds (default: 11, 22, 33)")
    args = parser.parse_args()
    seeds = args.seed or [11, 22, 33]
    if len(set(seeds)) != len(seeds) or not all(0 <= seed <= 2**31 - 1 for seed in seeds):
        parser.error("Use distinct non-negative 32-bit seeds.")
    args.output.mkdir()
    results = []
    for scenario in SCENARIOS:
        for index, seed in enumerate(seeds):
            # Alternate order within pairs so feedback always being second isn't a confound.
            for feedback in (False, True) if index % 2 == 0 else (True, False):
                results.append(run_trial(args.output.resolve(), scenario, seed, feedback))
    report = {"model": os.environ.get("PRAY_OLLAMA_MODEL", "qwen2.5:3b-instruct"), "trials": results}
    (args.output / "summary.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
