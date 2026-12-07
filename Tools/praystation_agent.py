#!/usr/bin/env python3
"""Run the headless Blackout Lab with Jev by default or local Qwen."""
import argparse
import json
import os
from pathlib import Path
import sys
from urllib.error import HTTPError, URLError
from urllib.request import ProxyHandler, Request, build_opener

from praystation_blackout import DEFAULT_BUDGET, MAX_BUDGET, SCENARIOS, run
from praystation_explore_policy import AttemptMemory, choose_action as qwen
from praystation_jev_policy import choose_action as plugin_bridge, make_question, read_choice
from praystation_ollama_policy import NoRedirect

JEV_URL = "https://api.typesafe.ai/v1/systemone"
JEV_MODEL = "jev-latest"
REPLY_LIMIT = 16384


def hosted_policy(key, opener=None):
    """Use only the fixed TypeSafe endpoint, with no redirects or retries."""
    if opener is None:
        opener = build_opener(ProxyHandler({}), NoRedirect())
    memory = AttemptMemory()

    def choose(request):
        state, candidates = memory.candidates(request)
        if not candidates:
            return "wait"
        if len(candidates) == 1:
            action = candidates[0]
        else:
            body = json.dumps(make_question(JEV_MODEL, request, candidates)).encode("utf-8")
            call = Request(JEV_URL, body, {
                "Authorization": f"Bearer {key}", "Content-Type": "application/json",
            }, method="POST")
            try:
                with opener.open(call, timeout=20) as response:
                    data = response.read(REPLY_LIMIT + 1)
            except HTTPError as error:
                raise RuntimeError(f"TypeSafe returned HTTP {error.code}; no retry attempted.") from None
            except (URLError, OSError):
                raise RuntimeError("TypeSafe connection failed; no retry attempted.") from None
            if len(data) > REPLY_LIMIT:
                raise RuntimeError("TypeSafe response exceeded its size limit.")
            action = read_choice(json.loads(data), candidates)
        memory.record(state, action)
        return action

    return choose


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--provider", choices=("jev", "qwen"), default="jev")
    parser.add_argument("--allow-hosted", action="store_true",
                        help="allow this episode to send simulated state to TypeSafe and incur API usage")
    parser.add_argument("--plugin-mailbox", type=Path,
                        help="use a fresh local mailbox with an authorized Jev plugin broker instead of the API key")
    parser.add_argument("--scenario", choices=SCENARIOS, default=SCENARIOS[0])
    parser.add_argument("--no-build", action="store_true")
    parser.add_argument("--trace", type=Path, required=True)
    parser.add_argument("--decision-budget", type=int, default=DEFAULT_BUDGET,
                        choices=range(DEFAULT_BUDGET, MAX_BUDGET + 1), metavar="8..24")
    args = parser.parse_args(argv)
    if args.trace.exists() or not args.trace.parent.is_dir():
        parser.error("--trace must be a new file in an existing directory")
    # The simulator subprocess must not inherit the hosted API credential.
    api_key = os.environ.pop("TYPESAFE_API_KEY", "").strip()
    if args.provider == "qwen":
        if args.allow_hosted or args.plugin_mailbox:
            parser.error("Qwen is local; remove --allow-hosted and --plugin-mailbox")
        policy = qwen
    else:
        if not args.allow_hosted:
            parser.error("Jev is the default; add --allow-hosted to permit TypeSafe usage or select --provider qwen")
        if args.decision_budget != DEFAULT_BUDGET:
            parser.error("Jev is capped at eight decisions per episode")
        if args.plugin_mailbox:
            if not args.plugin_mailbox.is_dir() or any(args.plugin_mailbox.iterdir()):
                parser.error("--plugin-mailbox must be a new empty directory")
            os.environ["PRAY_JEV_MAILBOX"] = str(args.plugin_mailbox.resolve())
            policy = plugin_bridge
        else:
            if not api_key:
                parser.error("Set TYPESAFE_API_KEY securely, use --plugin-mailbox, or select --provider qwen")
            policy = hosted_policy(api_key)

    try:
        episode = run(policy, args.no_build, scenario=args.scenario, scene_objects=True,
                      action_descriptions=True, decision_budget=args.decision_budget)
        with args.trace.open("x", encoding="utf-8") as file:
            file.write(json.dumps(episode, indent=2) + "\n")
        print(json.dumps({"provider": args.provider, **episode["result"]}))
        return 0
    except (OSError, KeyError, TypeError, ValueError, RuntimeError) as error:
        print(f"Blackout agent: {error}", file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
