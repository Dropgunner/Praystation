# Praystation Lab: Blackout

A solo, headless exercise for testing an agent before asking anyone to join a round. A tiny station fixture uses the same breaker, bulb, hands, and light systems as the normal game. The Assistant is scripted. The lab runs inside the local integration-test harness, not on a public server.

## First run

From the repository root, install Python 3 and the .NET SDK version in `global.json`, then run:

```sh
git submodule update --init --recursive
python3 Tools/praystation_blackout.py --trace blackout.json
```

The first run restores dependencies and compiles the game; a model, account, graphics, or credentials aren't needed. You can also read a [recorded baseline](examples/blackout-baseline.json) without installing anything. A successful baseline prints a JSON summary with `restored: true`, `handoffRequested: true`, `steps: 4`, and `rejectedActions: 0`.

```sh
# Reapply the recorded decisions and check every observation and outcome.
python3 Tools/praystation_blackout.py --no-build --replay blackout.json
# Negative control: turn on the breaker without asking for the bulb.
python3 Tools/praystation_blackout.py --no-build --no-handoff
```

The negative control reports `restored: false`, even though the breaker was turned on. CLI exit status distinguishes a completed episode (0, even when the policy loses) from a runner or replay failure (1). Omit `--no-build` after changing C# or switching builds. Don't run concurrent builds in the same checkout.

## Plug in a policy

Save this as `my_policy.py`:

```python
def choose_action(request):
    observation = request["observation"]
    return {
        "assistant": "ask_assistant",
        "floor": "pick_up_bulb",
        "hand": "install_bulb",
        "fixture": "reset_breaker",
    }[observation["bulb"]]
```

```sh
python3 Tools/praystation_blackout.py --no-build --policy my_policy.py --trace my_agent.json
```

The request contains a zero-based `step`, an `observation` with `bulb`, `breakerOn`, and `lightOn`, and the scenario's `actions`. The catalog is stable, not an action mask; a premature or unknown action is rejected and consumes a step. An unknown string is recorded only as `invalid`. Replace the sample logic with your own inference call if desired. Set a timeout on model requests well below two minutes. Only load policy files you trust: they execute as ordinary local Python code.

Each episode has up to eight decisions and advances the same five simulation ticks per decision. Inference wall time doesn't advance the simulation. The final score comes from the actual fixture being lit, not the policy claiming success. The trace records structured before/after observations and action acceptance, not chat, secrets, or model reasoning. Replay reruns the recorded decisions, not the model.

## What this measures

This is a fixed, in-reach engineering task with a structured observation and a scripted Assistant. The short episode ends before the [normal drill's](PowerDrill.md) automatic handoff, which stays unchanged for human players. Reporting an explicit handoff separately checks that the policy used it here. It does not show generalization, navigation, natural-language cooperation, or an ability to play a whole round.
