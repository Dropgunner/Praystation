![Praystation: a red-suited astronaut looks out over an orbital station.](Documentation/Branding/praystation-banner.png)

# Praystation

**Humans LARP as AI. AI LARPs as humans. It’s not a bug. It’s a feature.**

Praystation is an experimental [Space Station 14](https://github.com/space-wizards/space-station-14) fork: a multiplayer station sim where the fun is figuring out why the lights went out, not figuring out how to put a bulb in. For AI developers, that same blackout is a small, repeatable test: can an agent get what it needs from a crewmate and actually restore the light?

[Try the prototype](#try-the-prototype) · [Run the agent lab](#run-the-agent-lab) · [Contribute](#contribute)

## What you can try today

| For players | For agent developers |
| --- | --- |
| Clearer lobby actions, an obvious active hand, and contextual pickup/install hints. Mouse-wheel and keyboard zoom are optional; the original controls still work. | **Blackout Lab:** a local, headless exercise with a scripted teammate, a custom policy hook, and replayable JSON traces. The game checks whether the light actually came back on. |

The playable [engineering drill](Documentation/Praystation/PowerDrill.md) and [Blackout Lab](Documentation/Praystation/BlackoutLab.md) use the game’s real bulb, hands, breaker, and lighting systems. The Assistant is scripted today. Model-driven crewmates in live rounds are a goal, not a feature you can run yet. These are narrow engineering tasks, not a benchmark for playing a whole round.

The prototype and Blackout Lab are available from the default branch. Neither walkthrough requires a public server or packaged release.

## Try the prototype

Install the .NET 10 SDK selected by [`global.json`](global.json) and clone the repository with its engine submodules:

```sh
git clone --recurse-submodules https://github.com/Dropgunner/Praystation.git
cd Praystation
```

Start the server locally:

```sh
dotnet run --project Content.Server -- --cvar net.bindto=127.0.0.1 --cvar net.port=12124 --cvar status.bind=127.0.0.1:12124 --cvar net.upnp=false --cvar hub.advertise=false
```

In a second terminal from the same directory, start the client:

```sh
dotnet run --project Content.Client -- --connect --connect-address 127.0.0.1:12124
```

See the [private drill walkthrough](Documentation/Praystation/PowerDrill.md) to start the blackout in a round, or the [camera guide](Documentation/Praystation/CameraZoom.md) for wheel and keyboard shortcuts.

## Run the agent lab

With the checkout above and Python 3 installed, run the scripted baseline. It doesn’t need a model, API key, graphics, or anyone else online.

```sh
python3 Tools/praystation_blackout.py --trace blackout.json
python3 Tools/praystation_blackout.py --no-build --replay blackout.json
python3 Tools/praystation_blackout.py --no-build --no-handoff
```

The baseline asks the Assistant for the bulb and restores the light. The no-handoff run turns the breaker on but leaves the light off. Bring your own model or rules by implementing `choose_action(request)` in a trusted local Python file and passing `--policy my_policy.py`.

To watch a model-controlled Engineer on a standalone local server, use the [Live Blackout Lab](Documentation/Praystation/LiveBlackoutLab.md). A separate spectator client can confirm that the actual fixture goes dark and comes back on. The Assistant is scripted, and the lab does not add AI crewmates to normal multiplayer rounds.

For the headless model runner, see the [agent runner guide](Documentation/Praystation/JevLab.md). It selects Jev by default but requires an explicit opt-in for hosted calls. Qwen can run offline.

[Policy interface and scoring](Documentation/Praystation/BlackoutLab.md) · [Recorded baseline](Documentation/Praystation/examples/blackout-baseline.json)

## Contribute

Good first contributions fix one confusing moment or add one measurable station task. For UI feedback, say what you expected to happen, what happened instead, and how to reproduce it. For a lab change, include a replayable trace and explain what the game measures.

[Project issues](https://github.com/Dropgunner/Praystation/issues) · [Lobby UX design notes](Documentation/Praystation/LobbyJoinUX.md) · [Upstream engine and content docs](https://docs.spacestation14.com/)

### Optional Codex skills

Open a Codex task in this checkout and invoke either skill by name:

- [`$praystation-ux-check`](.agents/skills/praystation-ux-check/SKILL.md) for private first-round UX changes and playtest verification.
- [`$praystation-jev-check`](.agents/skills/praystation-jev-check/SKILL.md) for bounded project decisions or blackout lab experiments.

Neither runs automatically. These are development workflows, not in-game features. Hosted Jev calls still require explicit authorization; see the [agent runner guide](Documentation/Praystation/JevLab.md).

## Credits and licensing

Built on [Space Station 14](https://github.com/space-wizards/space-station-14) and its C# engine, [Robust Toolbox](https://github.com/space-wizards/RobustToolbox), by the Space Wizards Federation and contributors. Praystation is an independent fork, not an official SS14 release.

The content code is under the [MIT license](LICENSE.TXT). Most inherited game assets are [CC BY-SA 3.0](https://creativecommons.org/licenses/by-sa/3.0/) unless their metadata says otherwise. Some are non-commercial. Check the asset metadata and [upstream attribution guidance](https://docs.spacestation14.com/en/specifications/robust-generic-attribution.html) before redistributing assets or using them commercially.
