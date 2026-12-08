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


def observed_affordances(request):
    """Filter only physical availability in the view, not goal or puzzle preconditions."""
    scene = request["sceneObjects"]
    tiles = scene["adjacentTiles"]
    targets = {"ask_assistant": "assistant", "pick_up_bulb": "looseBulb", "install_bulb": "lightFixture", "eject_bulb": "lightFixture",
               "reset_breaker": "breaker", "flip_light_switch": "lightSwitch"}
    return [
        action for action in request["actions"]
        if action == "wait"
        or action.startswith("move_") and tiles.get(action.removeprefix("move_")) == "floor"
        or action in targets and (scene.get(targets[action]) or {}).get("withinReach") is True
    ]


_CARDINAL = {"north": (0, 1), "east": (1, 0), "south": (0, -1), "west": (-1, 0)}


class SurveyMemory:
    """A map of own observations, with no simulator map, target, or route."""

    def __init__(self):
        self.terrain = {}

    def record(self, position, adjacent, visits):
        x, y = position
        for direction, (dx, dy) in _CARDINAL.items():
            terrain = adjacent.get(direction)
            if terrain in ("floor", "blocked"):
                self.terrain[(x + dx, y + dy)] = terrain
        self.terrain[position] = "floor"
        # Bounded by the observed coordinates around this position, not the
        # level dimensions. Never imply map borders beyond the observed area.
        area = [(i, j) for i, j in self.terrain if abs(i - x) <= 5 and abs(j - y) <= 5]
        west, east = min(i for i, _ in area), max(i for i, _ in area)
        south, north = min(j for _, j in area), max(j for _, j in area)
        def symbol(cell):
            if cell == position:
                return "@"
            if cell in visits:
                return "+"
            return {"floor": ".", "blocked": "#"}.get(self.terrain.get(cell), "?")
        return ["".join(symbol((i, j)) for i in range(west, east + 1))
                for j in range(north, south - 1, -1)]


_visits = {}
_survey = SurveyMemory()


def choose_action(request, *, grounded_navigation=False, visible_affordances=False, survey_map=False):
    global _memory, _visits, _survey
    if survey_map and not visible_affordances:
        raise ValueError("A survey map requires observed adjacent terrain.")
    if request["step"] == 0:
        _memory = AttemptMemory()
        _visits = {}
        _survey = SurveyMemory()
    state, candidates = _memory.candidates(request)
    if visible_affordances:
        available = observed_affordances(request)
        candidates = [action for action in candidates if action in available]
        if not any(action.startswith("move_") for action in candidates):
            # A corridor already traversed can still be necessary to return to a frontier.
            candidates.extend(action for action in available if action.startswith("move_"))
        position = request["observation"]["position"]
        key = (position["x"], position["y"])
        _visits[key] = _visits.get(key, 0) + 1
        request = {**request, "visitedPositions": [
            {"x": x, "y": y, "observedTurns": count} for (x, y), count in _visits.items()
        ]}
        if survey_map:
            request["observedMap"] = _survey.record(key, request["sceneObjects"]["adjacentTiles"], _visits)
    if not candidates:
        return "wait"  # No untried interaction remains at this observation.
    port = int(os.environ.get("PRAY_OLLAMA_PORT", "11434"))
    model = os.environ.get("PRAY_OLLAMA_MODEL", "qwen2.5:3b-instruct")
    if not 1 <= port <= 65535 or model.endswith("-cloud") or ":cloud" in model:
        raise ValueError("This policy requires a local port and a non-cloud model tag.")
    seed = int(os.environ.get("PRAY_OLLAMA_SEED", "101"))
    navigation = "position" in request["observation"]
    prompt = PROMPT if not navigation else (
        "You play the engineer in a partially observed room. Your goal is to make the fixture's lightOn true. "
        "Only adjacent terrain and nearby visible objects are observed. A null object is not in view. "
        "Positions are relative to your start; object offsets are relative to your current position. "
        "Use untriedActions and the action reference. "
        'Return only a JSON object {"action":"one action from untriedActions"}.'
    )
    if grounded_navigation:
        if not navigation:
            raise ValueError("Grounded navigation requires a search observation.")
        prompt += (
            " Movement rules: a cardinal step can enter only an adjacent tile marked floor. "
            "An object interaction requires that object to be visible and withinReach true. "
            "A null object or field means it was not observed, not that it is currently reachable. "
            "Use the action descriptions literally; no route is supplied."
        )
    if visible_affordances:
        prompt += " The available untried choices are limited to physical reach and floor; they are not ranked. Visited positions are past observations, not a map or a route."
    if survey_map:
        prompt += (
            " observedMap is a north-up sketch of your observations. East is right. "
            "@ is you, + is visited floor, . is seen unvisited floor, # is a seen obstacle, ? was not observed. "
            "The edge of the sketch need not be the edge of the room."
        )
    body = {
        "model": model,
        "system": prompt,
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
