# Blackout Lab: do plain action descriptions help?

The [scene experiment](BlackoutScene.md) got the 3B model to focus on the bulb
instead of an absent switch. It still tried to pick up a bulb held by a crewmate.
This experiment tests a short reference for each action, including what picking
up an item means and what the Assistant interaction does. All actions keep
their existing names, effects and positions in the catalog. No action is
selected, ranked or removed for the agent.

## Setup

The same local `qwen2.5:3b-instruct` model ran on Linux x86_64 CPU under Ollama
0.40.21 in both arms. Both received the exact same scene inventory, base
observation, action catalog, prompt, eight-decision limit, temperature (0.2),
and seeds (11, 22, 33). Rejection feedback was off in both arms, and the order
of arms alternated by seed. The test only added the descriptions to one arm.

## Results

| Fault | Restored without descriptions | Restored with descriptions | Rejected actions (without / with) |
| --- | ---: | ---: | ---: |
| Bulb handoff | 0/3 | 0/3 | 24 / 24 |
| Local switch | 3/3 | 3/3 | 0 / 6 |

With descriptions, all 24 handoff decisions were attempts to pick up the bulb
while it was still held. The model never requested a handoff. On the separate
switch fault, every described run tried the bulb twice before flipping the
switch. The control flipped it immediately.

In this small comparison, reference text alone did not get the model to
explore a different option. This is a separate result from using generic
memory to prevent the agent from repeating a choice it has already tried.

## Verification and replay

The Python contract tests check that descriptions are opt-in, cover the whole
action catalog, and cannot silently omit new actions. Both scripted fixtures
also verified the complete request seen by a policy. Representative new
traces and older scene and schema-1 traces replay without model inference.

[Per-seed results and model identity](examples/blackout-actions-summary.json)
· [Download replay traces](examples/blackout-actions-traces.zip?raw=true)

Unpack the traces, then run this from a built checkout:

```sh
python3 Tools/praystation_blackout.py --no-build --replay /path/to/blackout-basic-11-action-descriptions.json
```

Replay repeats the simulation with recorded actions, not the model inference.
For a fresh paired run, see the [lab quickstart](BlackoutLab.md#compare-plain-action-descriptions).
