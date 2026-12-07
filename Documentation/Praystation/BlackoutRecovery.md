# Blackout Lab: does rejection feedback help the agent recover?

## Setup

We compared the same local `qwen2.5:3b-instruct` model with and without a factual
reason after rejected actions. The game, prompt, observation, action catalog,
temperature (0.2) and decision budget were unchanged within each pair. The model
used seeds 11, 22 and 33 for both conditions on each fault. Feedback was available
only on the decision immediately after a rejection, and never named the action
to take next.

- **Bulb handoff (blackout-basic):** the breaker is off and the Assistant holds the bulb.
- **Local switch (blackout-switch):** the breaker is on and the bulb is fitted, but a real linked signal switch is off.

These are results from one Linux x86_64 CPU run using Ollama 0.40.21 and the
same verified model digest as the earlier Mac trial. The partial Mac run is
not pooled with this experiment. Cloud inference was disabled in Ollama, and
all calls went to the loopback instance.

## Results

| Fault | Restored without feedback | Restored with feedback | Rejected actions (without / with) |
| --- | ---: | ---: | ---: |
| Bulb handoff | 0/3 | 0/3 | 24 / 24 |
| Local switch | 3/3 | 3/3 | 0 / 0 |

In the main experiment, the first action was `flip_light_switch` in all 12
episodes. On the handoff fault there is no switch. The model repeated the action
for all eight decisions, including after “There is no local light switch at this
fixture.” On the switch fault it succeeded on the first attempt, so the feedback
condition never received a reason there. That shows the model can operate the
switch in this setup; it does not show that feedback helped it recover.

### Follow-up: repeat the original bulb-handoff prompt

The failure above was different from the earlier Mac run, where the model did
attempt to pick up the bulb. I ran one additional matched pair with the
[original handoff prompt and five-action catalog](../../Tools/praystation_ollama_handoff_probe.py)
at temperature 0. Both variants reset the breaker, then spent seven decisions
on rejected actions and never asked for the bulb. Feedback changed the
sequence, but did not change the outcome.

With three seeds per fault and one follow-up pair, this is a narrow negative
result: one-turn rejection feedback alone did not rescue this model in this
setup. Before expanding benchmarks or training, the next test should make
the objects actually present in the scene explicit and report how often the
policy changes course after a rejection.

## Verification and replay

Six Praystation integration tests passed on Linux; the three power-drill tests
also passed on Apple Silicon. The scripted controls restored the original
fault in four decisions and the switch fault in one. The negative controls
left both fixtures dark. Scripted probes verified that the two conditions
followed identical game states for identical actions, with only the feedback
condition receiving the rejection reason. Archived schema-1 traces still replay.

[Per-seed results and model identity](examples/blackout-recovery-summary.json)
· [Download replay traces](examples/blackout-recovery-traces.zip?raw=true)

Unpack the traces, then run this from a built development checkout:

```sh
python3 Tools/praystation_blackout.py --no-build --replay /path/to/blackout-basic-11-feedback.json
```

Replay repeats the simulation with recorded actions, not the model inference.
For a fresh paired run, see the [lab quickstart](BlackoutLab.md#compare-rejection-feedback).
