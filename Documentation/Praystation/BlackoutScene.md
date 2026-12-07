# Blackout Lab: does an explicit scene inventory help?

The [rejection-feedback experiment](BlackoutRecovery.md) showed an agent trying
a light switch that was not there. This experiment makes the room facts explicit
before a decision: which objects and crewmate are present, whether the light and
breaker are on, and where the bulb is. It does not say which action to take.

## Setup

We tested the same local `qwen2.5:3b-instruct` model, using Ollama 0.40.21 on
Linux x86_64 CPU, both with and without `--scene-objects`. The two conditions
used the same prompt, action catalog, scenarios, eight-decision budget,
temperature (0.2), and seeds (11, 22, 33). Rejection feedback was off in both.
Pair order alternated. The server-side success criterion was the actual fixture
lighting up.

- **Bulb handoff:** no local switch; the Assistant holds the bulb and the breaker is off.
- **Local switch:** no Assistant; the bulb is fitted, the breaker is on, and a linked switch is off.

## Results

| Fault | Restored without inventory | Restored with inventory | Rejected actions (without / with) |
| --- | ---: | ---: | ---: |
| Bulb handoff | 0/3 | 0/3 | 24 / 24 |
| Local switch | 3/3 | 3/3 | 0 / 0 |

On the handoff fault, the model tried the nonexistent switch **24 times without
the inventory and once with it**. It used the remaining 23 decisions trying
to pick up a bulb still held by the Assistant. It never asked for the bulb in
either condition. On the local-switch fault, it flipped the real switch on
the first decision in all six episodes.

The inventory changed which action the model chose, not whether it completed
the task. This small, fixed-fixture comparison is not evidence that the effect
generalizes. A useful next test is to describe what *each* available interaction
does, without recommending or ranking actions, and measure whether the model
can turn a known object or crewmate into a successful interaction.

## Verification and replay

Six Praystation integration tests passed. Scripted probes verified the scene
facts against both fixtures, including the bulb's transfer from Assistant to
floor to hands to fixture. The request keeps the entire action catalog, even
for absent objects. Both scripted scene traces replayed exactly, as did old
schema-1 and schema-2 traces and representative model traces with scene data.

[Per-seed results and model identity](examples/blackout-scene-summary.json)
· [Download replay traces](examples/blackout-scene-traces.zip?raw=true)

Unpack the traces, then run this from a built checkout:

```sh
python3 Tools/praystation_blackout.py --no-build --replay /path/to/blackout-basic-11-scene-objects.json
```

Replay repeats the simulation with recorded actions, not the model inference.
For a fresh run, see the [lab quickstart](BlackoutLab.md#compare-explicit-scene-objects).
