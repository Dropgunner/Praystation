"""A general local policy: don't repeat tried actions at the same observed state."""

import json
import os
from urllib.request import ProxyHandler, Request, build_opener

from praystation_ollama_policy import NoRedirect

PROMPT = (
    "You play the engineer. Your goal is to make the fixture's lightOn true. "
    "Choose one action from untriedActions; the reference tells you what each action does. "
    "An action already tried in this same situation is not an untried action. "
    'Return only a JSON object {"action":"one action from untriedActions"}.'
)


class AttemptMemory:
    """Track only observed states and executed choices, not simulator internals."""

    def __init__(self):
        self.attempted = {}

    def candidates(self, request):
        state = json.dumps({key: request.get(key) for key in ("observation", "sceneObjects")}, sort_keys=True)
        actions = request["actions"]
        tried = self.attempted.setdefault(state, set())
        return state, [action for action in actions if action not in tried]

    def record(self, state, action):
        self.attempted[state].add(action)


_memory = AttemptMemory()


def choose_action(request):
    global _memory
    if request["step"] == 0:
        _memory = AttemptMemory()
    state, candidates = _memory.candidates(request)
    if not candidates:
        return "wait"  # No untried interaction remains at this observation.
    port = int(os.environ.get("PRAY_OLLAMA_PORT", "11434"))
    model = os.environ.get("PRAY_OLLAMA_MODEL", "qwen2.5:3b-instruct")
    if not 1 <= port <= 65535 or model.endswith("-cloud") or ":cloud" in model:
        raise ValueError("This policy requires a local port and a non-cloud model tag.")
    seed = int(os.environ.get("PRAY_OLLAMA_SEED", "101"))
    body = {
        "model": model,
        "system": PROMPT,
        "prompt": json.dumps({**request, "untriedActions": candidates}, sort_keys=True),
        "stream": False,
        "format": {
            "type": "object", "required": ["action"], "additionalProperties": False,
            "properties": {"action": {"type": "string", "enum": candidates}},
        },
        "options": {"seed": seed, "temperature": 0.2, "num_predict": 48, "num_ctx": 2048},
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
    if action not in candidates:
        return "invalid"
    _memory.record(state, action)
    return action
