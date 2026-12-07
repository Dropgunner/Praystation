# Jev in the Blackout Lab

Jev is the default provider for the headless agent runner. It picks one
action for the Engineer. Qwen remains available for offline runs. Neither
provider changes player controls or decides whether a repair worked; the game
still scores the fixture's actual light state.

## Start an agent run

Build the test assembly once as described in [RepairGoal.md](RepairGoal.md).
Provide a TypeSafe API key securely in the runner's environment as
`TYPESAFE_API_KEY`; do not commit it or put it in a command argument. Then:

```sh
python3 Tools/praystation_agent.py --no-build --allow-hosted --trace jev.json
python3 Tools/praystation_agent.py --no-build --provider qwen --trace qwen.json
```

Even though Jev is the default choice, the runner refuses to make hosted calls
without `--allow-hosted` for that run. It makes at most eight calls per
episode, never automatically retries, and sends only lab observations and
action descriptions. Qwen uses the existing local Ollama policy. The original
scripted baseline, replay entry point, and frozen Qwen benchmark are unchanged.

## Use the plugin instead of an API key

The plugin policy has no network access of its own. For each nontrivial decision, it
writes a System One Choice request to a fresh local mailbox. An authorized
broker (for example the TypeSafe Jev plugin) sends that request and writes
the answer back. Only static simulated room observations and the names and
descriptions of untried actions go into the request. The model cannot invent
an action, and a bad answer or timeout fails the episode rather than silently
switching models. If exactly one option remains, it is used without a model
call; with none, the lab waits.

Use a new empty directory for each episode:

```sh
export PRAY_JEV_MAILBOX="$(mktemp -d)"
python3 Tools/praystation_agent.py --no-build --allow-hosted \
  --plugin-mailbox "$PRAY_JEV_MAILBOX" --scenario blackout-basic \
  --trace blackout-basic-jev.json
```

In a separate broker, process each `request-N.json` in order. With explicit
permission to make paid calls, pass its three fields as arguments to the
TypeSafe plugin's `evaluate` tool. Write the parsed reply with the
`answers.next_action` Choice to `answer-N.json` using an atomic rename. Stop if
the tool errors. Never retry an uncertain paid call. The default budget allows
at most eight decisions per episode. If comparing Jev with Qwen, run both at
the same budget and report restored light, decision count and rejected actions
separately. A one-episode smoke test is not a reliability result.

[TypeSafe System One API reference](https://api.typesafe.ai/docs)
