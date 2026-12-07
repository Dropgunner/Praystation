"""Bridge the headless lab to a user-approved TypeSafe Jev connector.

This module does not open a network connection or read a credential.
A trusted broker reads the request and writes the typed answer locally.
"""
import json
import os
from pathlib import Path
import time

from praystation_blackout import write_atomic
from praystation_explore_policy import AttemptMemory

QUESTION_ID = "next_action"
INSTRUCTIONS = (
    "Which available choice is the best next action for the engineer to restore the light? "
    "Use the supplied game state and the descriptions of the options. "
    "Prefer an action that can make progress in this exact state."
)
_memory = AttemptMemory()


def make_question(model, request, candidates):
    return {
        "model": model,
        "state": {key: request[key] for key in ("observation", "sceneObjects")},
        "questions": {
            QUESTION_ID: {
                "type": "choice",
                "instructions": INSTRUCTIONS,
                "criteria": {name: request["actionDescriptions"][name] for name in candidates},
            }
        },
    }


def read_choice(response, candidates):
    try:
        answer = response["answers"][QUESTION_ID]
        action = answer["choice"]
        if answer["type"] == "choice" and isinstance(action, str) and action in candidates:
            return action
    except (TypeError, KeyError):
        pass
    raise RuntimeError("Jev did not return a listed Choice action; aborting the experiment.")


def choose_action(request):
    global _memory
    step = request["step"]
    root = Path(os.environ["PRAY_JEV_MAILBOX"])
    if step == 0:
        _memory = AttemptMemory()
        if not root.is_dir() or any(root.iterdir()):
            raise RuntimeError("Use a new empty Jev mailbox for each episode.")
        (root / "started").touch(exist_ok=False)
    state, candidates = _memory.candidates(request)
    if not candidates:
        return "wait"
    if len(candidates) == 1:
        action = candidates[0]
    else:
        write_atomic(root / f"request-{step}.json", make_question(
            os.environ.get("PRAY_JEV_MODEL", "jev-latest"), request, candidates))
        response = root / f"answer-{step}.json"
        deadline = time.monotonic() + 85
        while not response.is_file():
            if time.monotonic() >= deadline:
                raise RuntimeError("No Jev broker answer arrived within 85 seconds.")
            time.sleep(0.05)
        if response.stat().st_size > 8192:
            raise RuntimeError("Unexpected Jev broker response size.")
        action = read_choice(json.loads(response.read_text(encoding="utf-8")), candidates)
    _memory.record(state, action)
    return action
