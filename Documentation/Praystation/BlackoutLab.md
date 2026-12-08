# Praystation Lab: Blackout

For a real standalone game server and an independent spectator client, see the [Live Blackout Lab](LiveBlackoutLab.md).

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

## Compare rejection feedback

The default policy request still contains only the observation and action catalog.
Add `--feedback` to include `lastRejection: {action, reason}` on the next decision
after a failed action. For example, “The bulb is not on the floor.” The simulator
reports the failed precondition, not what action to take next. It still logs
rejection reasons in both conditions so you can compare outcomes. Feedback does
not change action validation, the budget, or the simulation.

- `blackout-basic` (default): the original bulb handoff and breaker task.
- `blackout-switch`: the breaker is on and the bulb is fitted, but a separate
  local signal switch is off. The simulator connects a real switch to the fixture.
  `switchOn` is visible in that scenario; the action `flip_light_switch` goes
  through the game's normal switch activation. Asking for an Assistant is not
  useful here. The success metric is still the actual light state.

```sh
python3 Tools/praystation_blackout.py --no-build --scenario blackout-switch --trace switch.json
python3 Tools/praystation_blackout.py --no-build --replay switch.json
```

To run paired trials with a local Ollama model already installed and served in
local-only mode, use the same build for both conditions:

```sh
PRAY_OLLAMA_MODEL=qwen2.5:3b-instruct python3 Tools/praystation_recovery_trials.py recovery-trials
```

The runner uses seeds 11, 22, and 33 for both conditions and alternates which
condition goes first. Use `--seed` more than once for a different set. Set
`PRAY_OLLAMA_PORT` if Ollama is on a different local port. Traces record actions
and simulated outcomes, not model reasoning. Older v1 baseline traces still replay.
A successful second fault shows only that the policy handled this fixture, not
that it can generalize to a live shift.

See the [paired experiment report and replays](BlackoutRecovery.md) for what happened with one local 3B model.

## Compare explicit scene objects

Use `--scene-objects` to add `sceneObjects` to each decision request and its
saved trace. It names the breaker, fixture, local switch, Assistant, loose bulb,
and your hands, and reports what is present, lit, on, or holding the bulb. It
does not remove actions from the catalog, change the scenario budget, suggest
a repair, or expose a general-purpose sensor for live rounds. The base request
and old replays remain unchanged by default.

```sh
python3 Tools/praystation_blackout.py --no-build --scene-objects --trace scene.json
python3 Tools/praystation_blackout.py --no-build --replay scene.json
PRAY_OLLAMA_MODEL=qwen2.5:3b-instruct python3 Tools/praystation_recovery_trials.py scene-trials --compare-scene
```

Build first so both conditions use the same test binary. The paired comparison
keeps rejection feedback off in both conditions; only the scene inventory changes.

See the [scene comparison report and replays](BlackoutScene.md) for the recorded 3B runs.

## Compare plain action descriptions

Use `--action-descriptions` to attach the plain meaning of *every* action to
each decision. For example, picking up a bulb takes it from the floor into
your hand. The descriptions are fixed across faults, even if an object is
absent; they do not choose, rank, remove or enable actions. A trace using the
option saves the reference once so replay can check its exact text. Old
requests and traces retain their existing shape when the option is off.

```sh
python3 Tools/praystation_blackout.py --no-build --scene-objects --action-descriptions --trace described.json
python3 Tools/praystation_blackout.py --no-build --replay described.json
PRAY_OLLAMA_MODEL=qwen2.5:3b-instruct python3 Tools/praystation_recovery_trials.py action-trials --compare-actions
```

Both arms of the paired comparison receive the same scene inventory, and
neither receives rejection feedback. Only the descriptions change.

See the [action-description comparison and replays](BlackoutActionReference.md).

## Score the repair goal

The [repair goal and replay guide](RepairGoal.md) describes the separate fixed
evaluation. It keeps the standard lab unchanged and uses a declared longer
budget for a local policy with state-specific action memory.


## Run an agent

Use [the agent runner](JevLab.md) for a headless run. It selects Jev by default
but requires explicit consent for hosted calls. Select Qwen for offline use.
