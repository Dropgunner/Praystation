# Praystation repair goal

Restore the actual light in at least four of five fresh runs per fault: the
two established cases and one held-out case. Use a local agent, no hard-coded
repair sequence or next-action recommendation, and preserve human controls.
Every scored run records a replay of the game simulation.

## Evaluation design

The earlier [action-reference comparison](BlackoutActionReference.md) found
the model repeating a failed pickup even with the room inventory and a plain
description of pickup. This test uses the same descriptions and scene
inventory with a general memory rule: the agent keeps a record of the
observation/action pairs it has tried and chooses among the untried actions
when it sees the same state again. It gets a fresh set of options for a new
observed state. This is a history-based constraint on selection, not an
availability oracle: the full catalog is visible, and the simulator does not
prefilter its actions or identify the solution.

The goal uses a declared **24-decision ceiling** for this exploration strategy.
The earlier experiments and default Blackout Lab still use eight. Both use
five simulation ticks per decision. The goal trial changes both the memory
rule and the budget, so it does not isolate the effect of either one. The original handoff case asserts that
the timed automatic handoff did not affect the evaluation.

The gate first uses the two known faults: bulb handoff and a linked switch
left off. Only after both pass does the runner allow the frozen agent to
attempt the held-out fault: a broken tube still in its fixture, with a matching
replacement on the floor, power already on, and no Assistant or switch.
The broken-bulb fixture exposes the existing eject interaction in its catalog,
alongside every other lab action. The headless harness calls the removal
system directly, not the player animation or timing.

The model digest, Python sources, fixture source, test assembly, budget and
seeds are frozen in a manifest before scoring. The runner checks the same
manifest at the held-out gate. The fixture has a scripted game-mechanics
test, but the model does not see a held-out episode during candidate tuning.

## Reproduce

From the repository root, build the test assembly once, then run against a
local Ollama instance serving `qwen2.5:3b-instruct` on port 11434. Set
`PRAY_OLLAMA_PORT` for another loopback port. Keep the same assembly and model
between stages. The held-out command refuses to run below the gate. Use a new
output directory for a fresh evaluation.

```sh
dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj --filter FullyQualifiedName~PowerDrillTest
python3 Tools/praystation_repair_goal.py repair-eval --stage known
python3 Tools/praystation_repair_goal.py repair-eval --stage held-out
python3 Tools/praystation_blackout.py --no-build --replay repair-eval/trials/blackout-broken-bulb-101.json
```

## Scope

This benchmark measures repairs in three controlled fixtures. It does not
test map navigation, free-form chat, or a live round. Nothing here changes
human controls.
