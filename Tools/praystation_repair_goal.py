#!/usr/bin/env python3
"""Score the fixed repair goal on fresh seeds, then open a separately held-out fault."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
from urllib.request import ProxyHandler, build_opener

from praystation_ollama_policy import NoRedirect

TOOLS = Path(__file__).resolve().parent
ROOT = TOOLS.parent
KNOWN = ("blackout-basic", "blackout-switch")
HELD_OUT = "blackout-broken-bulb"
SEEDS = (101, 203, 307, 409, 503)
PASS = 4
BUDGET = 24


def freeze():
    port = int(os.environ.get("PRAY_OLLAMA_PORT", "11434"))
    model = os.environ.get("PRAY_OLLAMA_MODEL", "qwen2.5:3b-instruct")
    if not 1 <= port <= 65535 or model.endswith("-cloud") or ":cloud" in model:
        raise ValueError("The goal runner requires a loopback port and a non-cloud model tag.")
    http = build_opener(ProxyHandler({}), NoRedirect())
    with http.open(f"http://127.0.0.1:{port}/api/tags", timeout=10) as response:
        model_info = next(m for m in json.load(response)["models"] if m["name"] == model)
    with http.open(f"http://127.0.0.1:{port}/api/version", timeout=10) as response:
        version = json.load(response)["version"]
    paths = (
        "Tools/praystation_blackout.py",
        "Tools/praystation_explore_policy.py",
        "Tools/praystation_ollama_policy.py",
        "Tools/praystation_repair_goal.py",
        "Content.IntegrationTests/Tests/Praystation/PowerDrillTest.BlackoutLab.cs",
        "bin/Content.IntegrationTests/Content.IntegrationTests.dll",
    )
    return {
        "model": model, "modelDigest": model_info["digest"], "ollamaVersion": version,
        "decisionBudget": BUDGET, "seeds": list(SEEDS), "minimumRestoredPerFault": PASS,
        "filesSha256": {p: hashlib.sha256((ROOT / p).read_bytes()).hexdigest() for p in paths},
    }


def save(path, value):
    pending = path.with_suffix(".tmp")
    pending.write_text(json.dumps(value, indent=2) + "\n", encoding="utf-8")
    pending.replace(path)


def load(path):
    return json.loads(path.read_text(encoding="utf-8"))


def score(rows, faults):
    expected = {(fault, seed) for fault in faults for seed in SEEDS}
    if len(rows) != len(expected) or {(r["scenario"], r["seed"]) for r in rows} != expected:
        raise ValueError("Incomplete or duplicated goal trials.")
    return {fault: sum(r["restored"] for r in rows if r["scenario"] == fault) for fault in faults}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("out", type=Path)
    parser.add_argument("--stage", choices=("known", "held-out"), required=True)
    args = parser.parse_args()
    out = args.out.resolve()
    manifest = freeze()
    if args.stage == "known":
        out.mkdir()
        (out / "trials").mkdir()
        save(out / "freeze.json", manifest)
        faults = KNOWN
    else:
        if manifest != load(out / "freeze.json"):
            raise ValueError("The agent, model, fixture, or scoring rules changed after the known-fault test.")
        known = load(out / "known.json")
        if min(score(known, KNOWN).values()) < PASS:
            raise ValueError("The known-fault gate has not passed. Leave the held-out fault unseen.")
        if (out / "held-out.json").exists():
            raise ValueError("This held-out set has already been scored.")
        faults = (HELD_OUT,)

    results = []
    for seed in SEEDS:
        for fault in faults:
            trace = out / "trials" / f"{fault}-{seed}.json"
            subprocess.run([sys.executable, str(TOOLS / "praystation_blackout.py"),
                            "--no-build", "--scene-objects", "--action-descriptions",
                            "--decision-budget", str(BUDGET), "--scenario", fault,
                            "--policy", str(TOOLS / "praystation_explore_policy.py"), "--trace", str(trace)],
                           env={**os.environ, "PRAY_OLLAMA_SEED": str(seed)}, check=True)
            episode = load(trace)
            r = episode["result"]
            if r["scenario"] != fault or r["decisionBudget"] != BUDGET or r["feedback"]:
                raise RuntimeError("The episode did not match the frozen configuration.")
            if r["restored"] and fault == KNOWN[0] and not r["handoffRequested"]:
                raise RuntimeError("The known handoff cannot pass without an agent request.")
            results.append({"seed": seed, "trace": trace.name, **r})
            save(out / f"{args.stage}.partial.json", results)
    scores = score(results, faults)
    save(out / f"{args.stage}.json", results)
    (out / f"{args.stage}.partial.json").unlink()
    print(json.dumps({"stage": args.stage, "restoredPerFault": scores, "pass": min(scores.values()) >= PASS}))
    return 0 if min(scores.values()) >= PASS else 2


if __name__ == "__main__":
    try:
        sys.exit(main())
    except (OSError, KeyError, ValueError, RuntimeError, StopIteration, subprocess.CalledProcessError) as error:
        print(f"Repair goal: {error}", file=sys.stderr)
        sys.exit(1)
