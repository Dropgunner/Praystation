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

## Verify rather than infer

- `--policy scripted`: deterministic smoke check, **not an agent result**.
- `--policy no-handoff --scenario blackout-basic --decision-budget 8 --pace 3`: waits beyond the manual drill's fallback without asking; the light should stay off. The timed handoff is explicitly disabled on lab boards only.
- `--replay "$HOME/praystation-lab-output/basic.json"`: reapply the exact recorded moves to a fresh server and compare every observation and effect. Supply new `--trace` and `--log` outputs. No model is invoked.
- `--policy jev --allow-hosted`: optional TypeSafe decisions, capped at eight per episode, using a securely set `TYPESAFE_API_KEY` or the explicit `--plugin-mailbox` workflow in the [Jev guide](JevLab.md). Only simulated board observations and actions are sent. The graphical witness's player/session data is never part of a policy request.

One passed scenario shows live-server integration, not broad agent reliability. A headless network witness validates replicated state; it is not evidence that a human saw the pixels or completed a full two-human round.
