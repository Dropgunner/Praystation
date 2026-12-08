# Live Blackout Lab (local development)

This lab runs a model-controlled Engineer on a **standalone Praystation server**, not in the NUnit test host. It creates a separate, fixed test area with real game entities: an engineer, a fixture, an APC, and whatever the fault exposes. You do not need to find an APC, choose a job, or type the manual drill command. It does not change player controls or run inside an existing session.

The model gets the same bounded observations and action catalog as the [headless lab](BlackoutLab.md). The action executor uses the game's hands, light, switch and APC systems. The server records the actual powered-light state; a model answer claiming success cannot pass. The model controls decisions at a workbench, not free movement or keyboard and mouse.

## First run

With the pinned engine submodules initialized, the repository's .NET SDK on `PATH`, and the default local Qwen model available in Ollama:

```sh
dotnet build Content.Server/Content.Server.csproj
dotnet build Content.Client/Content.Client.csproj
out="$HOME/praystation-lab-output"
mkdir -p -m 700 "$out"
python3 Tools/praystation_live_blackout.py \
  --policy qwen --scenario blackout-basic --witness graphical --pace 2 --hold 15 \
  --trace "$out/basic.json" --log "$out/basic.log"
```

Use new output filenames for each run. The example saves them outside the checkout so they cannot be accidentally committed. Omit `--witness` for a server-only run, or use `--witness headless` for a second network process without a game window. With a witness, the server waits for the separate client to see the lit baseline and then the blackout before the agent takes its first action. The trace records the client's own replicated light appearance and emission state. The witness is a ghost, not a second engineer or AI.

The runner uses `127.0.0.1:12127` by default, disables UPnP and hub advertisement, and cleans up the processes it starts. Set `--port` if that port is in use. The existing two-player launcher is separate. Qwen defaults to `qwen2.5:3b-instruct` at Ollama port 11434; use `PRAY_OLLAMA_MODEL`, `PRAY_OLLAMA_PORT`, and `PRAY_OLLAMA_SEED` to configure the local policy. No model is downloaded by this runner. The three fault IDs are `blackout-basic`, `blackout-switch`, and `blackout-broken-bulb`.

## Compound fault

Use `--scenario blackout-compound` to test a broken tube and an off light switch on the same board. The replacement and switch must both be fixed, in either order. The model gets the same observation fields and action descriptions as in the other episodes, without being told which fault was selected or what to do next.

The compound case is available in the standalone runner; the existing three-case headless benchmark is unchanged. For a repeatability check, use five fresh servers with distinct `PRAY_OLLAMA_SEED` values and compare each saved trace against a new `--replay` run. This tests a new combination of known mechanics on the same workbench, not navigation or a new map.

## Search before repairing

Use `--scenario blackout-search --layout corner` to start the Engineer away from the fixture, or `--scenario blackout-search-compound` for the same search plus the two-part repair. `--scenario blackout-search-handoff` puts a scripted crew member by the fixture with the only working bulb and disables timed handoff; the Engineer starts out of view. Available layouts are `corner`, `fork`, `zigzag`, `ring`, and `alley`. Use `--layout generated-<seed>` (1–999999) for a reproducible nine-by-nine maze with dead ends. `--layout looped-<seed>` has a second topology family with three extra connections; the fixture remains a comparable shortest-path distance away. The room seed is separate from the model seed. The chosen layout is recorded for replay but is not part of the model input. The model receives its position relative to the spawn, the four adjacent terrain types, and objects in nearby line of sight. A null observation means the object is not in view. The distant switch cannot be operated.

By default each move advances one cardinal tile via a bounded game-entity transform, with walls and out-of-map steps rejected. `--motion physics` instead drives the disposable lab actor with the stock movement input and checks measured displacement; the lab stops the actor after the step. The two modes are recorded separately and replay uses the recorded mode. Neither changes normal player controls. The lamp, switch and bulb interactions still use the game's entity systems. Search is local-only; normal gameplay and the existing stationary scenarios are unchanged.

`--policy qwen-grounded` is a separate prompt comparison: it explains the general movement and interaction rules, without changing the catalog or exposing a route.

`--policy qwen-affordances` is a separate agent comparison. It excludes only moves into observed blocked tiles and interactions with unseen or out-of-reach objects, adds visit counts from the agent’s own observations, and permits revisiting corridors when fresh moves run out. It does not choose routes or filter by the solution state. Do not compare it as unassisted model performance.

`--policy qwen-map` adds a north-up sketch of the terrain the model has actually observed. Unlike the frontier controller, it still leaves each movement decision to the local model. The sketch contains no unseen geometry, route or repair suggestion.

`--policy qwen-frontier` is an explicit hybrid, not model-only navigation. The controller explores the nearest unvisited frontier using only observations collected so far. The Qwen policy chooses real interactions once the fixture and visible associated objects are within reach. A reachable switch by itself is not enough if the fixture is still out of reach. Its trace separates controller and repair-policy decisions. An explicit `--decision-budget 48` can test longer discovery without increasing inference: runs over 24 total actions cap the hybrid repair policy at 12 choices. Treat this as a separate experiment, not a way to amend the 24-action score.

`--policy scripted` is a deterministic exploration/control run, not a model score. `--policy stay-put --decision-budget 8` holds the character at spawn and should leave the target dark. Replay uses the layout saved in the trace and needs neither a model nor a layout parameter.

## Run or resume a private batch

On macOS or Linux, save a JSON manifest outside the checkout:

```json
[
  {"name":"search-01","scenario":"blackout-search","layout":"generated-640601","motion":"physics","policy":"qwen-frontier","seed":661},
  {"name":"compound-01","scenario":"blackout-search-compound","layout":"generated-640602","motion":"physics","policy":"qwen-frontier","seed":662}
]
```

With a local Ollama model available and the game built from a clean commit, run:

```sh
python3 Tools/praystation_live_batch.py --manifest "$HOME/blackout-cases.json" \
  --out "$HOME/blackout-batch" --minutes 30
```

This offline-only runner pins the checkout, model tag, and case definitions, starts one game server at a time, and matches each outcome against a new replay. A witnessed case uses an independent client again in replay. A divergent replay is retained as diagnostic evidence but does not count as a checked repair; other cases can still run. Restart with the same arguments to use checked results instead of generating them again. A failure to restore is a valid result if its replay matches; an infrastructure error stops the batch without treating the unfinished case as an agent failure. The time limit stops the active child before returning. The runner does not download models or touch a public server.

## Verify rather than infer

- `--policy scripted`: deterministic smoke check, **not an agent result**.
- `--policy no-handoff --scenario blackout-basic --decision-budget 8 --pace 3`: waits beyond the manual drill's fallback without asking; the light should stay off. The timed handoff is explicitly disabled on lab boards only.
- `--replay "$HOME/praystation-lab-output/basic.json"`: reapply the exact recorded moves to a fresh server and compare every observation and effect. Supply new `--trace` and `--log` outputs. No model is invoked.
- `--policy jev --allow-hosted`: optional TypeSafe decisions, capped at eight per episode, using a securely set `TYPESAFE_API_KEY` or the explicit `--plugin-mailbox` workflow in the [Jev guide](JevLab.md). Only simulated board observations and actions are sent. The graphical witness's player/session data is never part of a policy request.

One passed scenario shows live-server integration, not broad agent reliability. A headless network witness validates replicated state; it is not evidence that a human saw the pixels or completed a full two-human round.
