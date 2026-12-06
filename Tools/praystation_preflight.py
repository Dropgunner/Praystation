#!/usr/bin/env python3
"""Check Praystation's source prerequisites without fetching or changing files."""

import argparse
import json
from pathlib import Path
import subprocess
import sys


def run(root, *args):
    try:
        return subprocess.run(
            args, cwd=root, capture_output=True, text=True, errors="replace", timeout=30
        )
    except (OSError, subprocess.TimeoutExpired) as exc:
        return subprocess.CompletedProcess(args, 1, "", str(exc))


def check_engine(root):
    result = run(root, "git", "submodule", "status", "--recursive", "--", "RobustToolbox")
    if result.returncode or not result.stdout.strip():
        detail = result.stderr.strip()
        return ["Cannot read engine pins. Use a Git checkout of Praystation, not a ZIP."
                + (f"\n  {detail}" if detail else "")]

    reasons = {
        "-": "not initialized",
        "+": "checked out at a different commit than the parent index records",
        "U": "has a merge conflict",
    }
    problems = []
    for line in result.stdout.splitlines():
        if line.startswith(" "):
            continue
        reason = reasons.get(line[:1], "returned an unexpected Git submodule status")
        problems.append(f"Engine dependency {reason}: {line}")
    if problems and not any(line.startswith("U") for line in result.stdout.splitlines()):
        problems.append("Review any local engine changes first, then run: "
                        "git submodule update --init --recursive")
    return problems


def check_sdk(root):
    try:
        sdk = json.loads((root / "global.json").read_text(encoding="utf-8"))["sdk"]
        version = sdk["version"]
        if not isinstance(version, str) or not version:
            raise ValueError("sdk.version must be a non-empty string")
    except (OSError, ValueError, KeyError, TypeError) as exc:
        return [f"Cannot read SDK policy from global.json: {exc}"], None

    # Ask the host to resolve the SDK from this directory. Do not duplicate its
    # roll-forward rules or assume the newest installed SDK is selected.
    result = run(root, "dotnet", "--version")
    selected = result.stdout.strip()
    if result.returncode or not selected:
        detail = result.stderr.strip() or selected
        return [f"No usable .NET SDK for global.json ({version}). "
                f"Install the requested SDK or one accepted by its rollForward setting."
                + (f"\n  {detail}" if detail else "")], None
    return [], selected


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1],
                        help="checkout path (defaults to the repository containing this script)")
    root = parser.parse_args().root.resolve()
    if not (root / "SpaceStation14.slnx").is_file():
        print(f"FAIL: SpaceStation14.slnx not found in {root}", file=sys.stderr)
        return 1

    engine_problems = check_engine(root)
    sdk_problems, sdk = check_sdk(root)
    for problem in engine_problems + sdk_problems:
        print(f"FAIL: {problem}", file=sys.stderr)
    if engine_problems or sdk_problems:
        return 1

    print(f"PASS: engine submodules match their recorded pins; .NET SDK {sdk} selected.")
    print("Not checked: package restore, compile, server sockets, launcher, graphics, or gameplay.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
