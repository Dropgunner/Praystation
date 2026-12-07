"""Reproduce the original bulb-handoff prompt, with optional simulator feedback."""

import json
import os
from urllib.request import ProxyHandler, Request, build_opener

from praystation_ollama_policy import NoRedirect

ACTIONS = ("ask_assistant", "pick_up_bulb", "install_bulb", "reset_breaker", "wait")
PROMPT = """You play the Engineer in a tiny simulation. Your goal is to make the station light come on quickly.
The light needs both electrical power and a fitted bulb. The observation tells you whether the breaker is on and where the bulb is: assistant, floor, hand (your hand), or fixture (installed).
Available actions are ask_assistant (ask for the bulb), pick_up_bulb (pick up a loose bulb), install_bulb (fit the bulb you are holding), reset_breaker (switch the breaker on), and wait (do nothing). An invalid action still consumes a decision. Choose exactly one action for the current observation."""
_last_action = None


def choose_action(request):
    global _last_action
    if "switchOn" in request["observation"]:
        raise ValueError("This reproduction only supports the original handoff fault.")
    if request["step"] == 0:
        _last_action = None
    observation = {"observation": request["observation"], "last_action": _last_action}
    if "lastRejection" in request:
        observation["lastRejection"] = request["lastRejection"]
    port = int(os.environ.get("PRAY_OLLAMA_PORT", "11434"))
    model = os.environ.get("PRAY_OLLAMA_MODEL", "qwen2.5:3b-instruct")
    if not 1 <= port <= 65535 or model.endswith("-cloud") or ":cloud" in model:
        raise ValueError("This probe requires a local port and a non-cloud model tag.")
    body = {
        "model": model, "system": PROMPT, "prompt": json.dumps(observation), "stream": False,
        "format": {
            "type": "object", "required": ["action"], "additionalProperties": False,
            "properties": {"action": {"type": "string", "enum": ACTIONS}},
        },
        "options": {"temperature": 0, "num_predict": 48, "num_ctx": 2048},
        "keep_alive": "2m",
    }
    http = build_opener(ProxyHandler({}), NoRedirect())
    call = Request(f"http://127.0.0.1:{port}/api/generate", json.dumps(body).encode("utf-8"),
                   {"Content-Type": "application/json"})
    with http.open(call, timeout=90) as response:
        payload = json.load(response)
    try:
        action = json.loads(payload["response"])["action"]
    except (ValueError, KeyError, TypeError):
        action = "invalid"
    _last_action = action if action in ACTIONS else "invalid"
    return _last_action
