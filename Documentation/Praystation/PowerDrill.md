# Praystation: first engineering drill

A human Station Engineer and a deterministic Assistant restore an actual APC-powered area and its light. The Assistant uses ordinary hands and local chat; the Engineer uses the normal bulb and APC interactions. This is a private, opt-in drill, not a new game mode. No model or API credentials are required.

## Run it

1. Initialize the pinned engine and nested submodules with `git submodule update --init --recursive`. Install the SDK selected by `global.json`, then build with `dotnet build SpaceStation14.slnx`.
2. Run `dotnet run --project Content.Server -- --cvar praystation.power_drill=true --cvar net.bindto=127.0.0.1 --cvar hub.advertise=false` and `dotnet run --project Content.Client` in separate terminals. Connect to the local server. On a private playtest server, give the player the Round and Spawn admin flags, choose Station Engineer, and start a round on a normal powered station. If local config enforces playtime requirements, disable those for this private test.
3. Find a lit tube or bulb fixture right next to its APC. Stand within interaction range of both. Run `praystation-power-drill` in the Engineer's client console (not the dedicated server console). If several fixtures qualify and you want to pick one, look up its network ID in admin View Variables and pass it as the optional argument.
4. The Assistant appears and the APC goes off. With an empty hand, click the Assistant, pick up the tube or bulb that they drop, and use it on the empty fixture. The Assistant also drops it after 15 seconds if you don't ask. Another compatible spare works as a fallback.
5. Open that APC with Engineering access and turn the main breaker back on. Check that the selected fixture visibly lights up and the Assistant calls out the recovery. Use the existing `endround` or `restartround` console command; the round summary records the outcome. Repeat on a new round to check reset.

The drill uses a real station breaker and can affect other equipment served by it. Only run it on a private server. Choose a fixture already lit by its nearby APC rather than an always-powered decorative light. Let the server finish powering the map before starting. If the light is out after the breaker is on, check that its bulb is fitted, the local light switch is on, and the APC still has supply.

## Automated check

`dotnet test Content.IntegrationTests/Content.IntegrationTests.csproj --filter FullyQualifiedName~PowerDrillTest` exercises the scripted handoff, stock breaker access, and real light power state on a headless client/server pair. Also run the steps above with a human player to check NPC placement, chat readability, and discovering the right APC. No external agent adapter, admin agent, or generalized NPC navigation is introduced.

## Headless agent lab

For a solo scripted baseline, custom policy runs, and replay without starting a playtest server, see [Praystation Lab: Blackout](BlackoutLab.md).
