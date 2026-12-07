"""Example Blackout Lab policy for a local Ollama instance (never a cloud endpoint)."""

import json
import os
from urllib.request import HTTPRedirectHandler, ProxyHandler, Request, build_opener


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


PROMPT = (
    "You are a station engineer. Your goal is to make the fixture's lightOn true. "
    "You can take exactly one action from the provided actions list per decision. "
    "Use the observation and any available rejection to choose an action. "
    'Return only a JSON object of the form {"action":"one action from the list"}.'
)


def choose_action(request):
    port = int(os.environ.get("PRAY_OLLAMA_PORT", "11434"))
    model = os.environ.get("PRAY_OLLAMA_MODEL", "qwen2.5:3b-instruct")
    if not 1 <= port <= 65535 or model.endswith("-cloud") or ":cloud" in model:
        raise ValueError("This example policy requires a local port and a non-cloud model tag.")
    seed = int(os.environ.get("PRAY_OLLAMA_SEED", "11"))
    body = {
        "model": model,
        "system": PROMPT,
        "prompt": json.dumps(request, sort_keys=True),
        "stream": False,
        "format": "json",
        "options": {"seed": seed, "temperature": 0.2, "num_predict": 48},
    }
    http = build_opener(ProxyHandler({}), NoRedirect())
    call = Request(f"http://127.0.0.1:{port}/api/generate", json.dumps(body).encode("utf-8"),
                   {"Content-Type": "application/json"})
    with http.open(call, timeout=90) as response:
        payload = json.load(response)
    try:
        action = json.loads(payload["response"])["action"]
    except (ValueError, KeyError, TypeError):
        return "invalid"
    return action if isinstance(action, str) else "invalid"
