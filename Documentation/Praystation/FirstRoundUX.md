# First-round UX preview

The goal is to make the station approachable without flattening its jobs, interactions, or systems. Keep existing keybindings and server-side job rules. This is a local review build, not a change to the default branch.

## First playable path

1. **Lobby:** the play card states what to do now. Before the round, ready up or jump to job preferences. During a round, choose a job. Watching, character customization, and chat stay available without competing with the primary action.
2. **Choose a job:** search either pre-round preferences or late-join jobs by job or department, inspect the role description, and explicitly confirm who to join as. Full and locked jobs are shown as such. Refreshes cannot silently confirm a new role or retain an unavailable selection.
3. **On the station:** common HUD icons have names, and Controls shows the player’s actual bindings. The active hand and contextual light hints remain. The HUD spells out normal reach failures, not just an outline color. The reference does not intercept game input. The station map can be resized, labels its destination list, pins the selected room independently of the map device marker, and can center either marker. The pin survives closing and reopening a map on the same station; use Clear pin to remove it. The top toolbar wraps onto extra rows rather than covering chat when horizontal space is limited.
4. **Open your equipment:** the bottom-left Gear control opens the stock drawer. Open backpack and Open belt appear only when that slot holds real storage. These buttons use the same game command as the old slot controls. Hover over a stored item with an empty active hand to see the current pickup input. With an occupied hand, the same action tries to use the held item on the stored one. If that fails, choose **Switch to empty hand** and select the item again. With all hands full, stow an item by selecting a free space where it fits. If a large item overlaps the edge or other gear, **Stow in a free space** offers a valid placement when one exists. Selecting it rechecks the bag before moving the item. **Take / stow in bag** shows the current binding. First shift & controls shows the Engineer or Assistant task for the actual job before a scrollable key reference. Long bindings wrap within the panel.
5. **Read urgent warnings:** bleeding, fire, dangerous air or temperature, and critical condition are labeled next to their existing icons. The words appear only while that alert is active; clicking an icon and opening its detailed tooltip still work as before.

## Try it on the preview

Open **Play Praystation (UI Preview).command** from your Mac’s home Applications folder. When the round is already running, choose a job, search for it, then use **Join as …**. First shift & controls is below the toolbar; Gear and any equipped storage shortcuts are at bottom left. This launcher starts a local-only game and closes its server when you quit.

## Acceptance checks

- At a typical laptop window size, identify the play action without opening a guide. Confirm ready, late join, and late-join-closed states.
- Open Job preferences directly, select a priority, save, and return to the lobby. In an active round, filter for Engineering, select Station Engineer when available, and confirm the explicit join button.
- Check empty search and no matches. Check full, locked, unlimited, and reopened roles. Never join from a search result alone.
- Spawn as a human player. Open and close Controls. Rebind a command and reopen Controls to verify the displayed binding. Move, pick up an item, switch hands, drop it, and send a local message.
- Check both in-game chat layouts and reduced width. Keep the viewport, chat, hands, and menu usable without requiring default scale.

## Remaining overhaul work

Do not call the interface overhaul finished until real play confirms the next high-friction workflows: reading the station map and finding the correct room or equipment, managing bags and equipment, reading health and danger, and recovering when an interaction fails. Test Engineer and a non-technical job. Retain the old shortcuts; make the control discoverable instead of adding a new rule to learn.

## NanoTrasen job interview · private first shift

On a built Mac checkout with DOTNET_ROOT set, run `bash Tools/play_praystation_engineer_practice.sh interview` from this built checkout. The game starts in the recruitment office. You have control immediately. First Shift & Controls shows your current Examine binding.

This is one practice scene with an Engineer loadout. It uses an isolated temporary server profile and does not place you into a permanent job. Close the game to leave. Reopening starts a fresh interview. If you dismiss the final form, interact with the clerk with an empty hand to reopen it.

Like Joint Practice, the scene requires local Ollama with `qwen2.5:3b-instruct` installed. Ask Mira nearby in Local chat or interact with an empty hand. A local model can decline, authorize an offer, or recognize a location question. The game verifies the tube is still there before answering. This is bounded speech recognition, not general conversation. The clerk and the two endings are scripted. The game binds to loopback port 12139. The `--check interview` option verifies server readiness only.

## Engineer Practice

On the Mac, use **Play Praystation (Engineer Practice).command** and join as **Station Engineer**. This starts its own loopback-only game. It does not change ordinary round spawns, require a console, or contact a model. The same build can run a second fault with `Tools/play_praystation_engineer_practice.sh switch`.

The job starts on a small maintenance board with just an objective. Inspect the equipment and use regular interactions. The Area Power Controller (APC) shows separate readings for the breaker, incoming power, actual output, and its backup battery. Hover over an in-range panel to see the current **Activate / open panel** binding, even when holding an item. The title identifies the panel you opened. The note explains the current readings, including overloads, battery use, and a breaker that is on with no load. A read-only panel checks for changes to your ID while open. An on breaker does not prove a light is working. Success is announced only once the server's previously dark light is actually lit. Exiting the client closes the private server; open the ordinary UI Preview launcher to play the station again.

### Opt in to joint practice with a local Assistant

On the preview Mac, open **Play Praystation (Joint Practice).command** in your home folder’s **Applications** directory and join as **Station Engineer**. From the repository root the equivalent command is `bash Tools/play_praystation_engineer_practice.sh joint`.

The launcher reuses Ollama at `127.0.0.1:11434` if it’s running. Otherwise it starts the installed Ollama with cloud access off and stops its own service when you exit. It checks for the exact local tag `qwen2.5:3b-instruct` before opening the game. It downloads nothing. If either prerequisite is missing, **Engineer Practice** is available for solo play.

Click the nearby Assistant with an empty hand to ask for the tube. If it offers the tube, pick it up, install it in the fixture and turn on the APC breaker. If it holds the tube or the request times out, you can ask again. Waiting alone never releases it.

**After a disconnect**, returning to the same round with the same identity puts you in observer mode. The old practice room is gone. Close the client, wait for the private server to stop, then reopen **Play Praystation (Joint Practice).command** and join as **Station Engineer** for a fresh room.

A connected scripted Engineer completed the repair with local Qwen and the server confirmed the light came on. The standalone `--check joint` command only checks server startup and skips Ollama. A graphical playthrough and an unaided first-time player remain untested.

Use the [first-player check](JointPracticePlaytest.md) to observe a newcomer without showing them the walkthrough above.

### Private staging for a technical tester on Apple Silicon

Start with a trusted, freshly built .NET 10 development checkout including RobustToolbox. Keep both repositories’ tracked resources clean. Use Python 3.9+ and an unused destination under an existing private folder outside the checkout, with no symlinks in the path.

```sh
python3 Tools/stage_praystation_mac.py "$HOME/Joint Practice"
```

The script copies the launcher, game manifests, declared libraries and selected committed assets. It creates a private directory and refuses to overwrite an existing one. Keep a pristine copy for handoff. Running the client creates local user data inside its directory, so always stage again before another handoff.

The tester needs an Apple Silicon Mac with the .NET 10 runtime, working `/usr/bin/python3`, Ollama and local `qwen2.5:3b-instruct` already available. Set `DOTNET_ROOT` to the directory containing the ARM64 `dotnet` executable. From the staged folder, run `bash Tools/play_praystation_engineer_practice.sh --check joint` for server readiness, then `bash Tools/play_praystation_engineer_practice.sh joint` to play locally.

A relocated headless client connected on the build Mac with checkout access blocked. A graphical launch on a second Mac remains unverified. This developer procedure creates no installer or archive.

### Private staging on Linux (x86-64)

Use a separate checkout with RobustToolbox initialized, so its outputs do not
overwrite a working Mac preview. Build the client and server for Linux even
when the build host is a Mac. Merely replacing native libraries is not enough:
the engine selects target-specific code at compile time.

```sh
dotnet build Content.Server/Content.Server.csproj -p:TargetOS=Linux
dotnet build Content.Client/Content.Client.csproj -p:TargetOS=Linux
```

Download the Microsoft .NET 10 Runtime for Linux x64
(not the SDK or musl build) and verify its SHA-512 using the
[official release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json)
before extracting it.

```sh
python3 Tools/stage_praystation_linux.py "$HOME/Joint Practice Linux" --runtime /path/to/verified/runtime
```

Archive the resulting directory without OS extended attributes. The tester
opens `START HERE.txt`, then runs `./play-praystation.sh`. The bundled .NET
runtime needs the host system libraries. The launcher's `--check` option starts
and checks only the loopback server and requires neither Ollama nor a display.
The real play path requires a desktop and Ollama with the exact local model.
Do not start a public game server or include a player's logs or model cache in
a handoff.

## Engineer wayfinding on Packed

The normal **UI Preview**, not the practice launcher, spawns Engineers in the actual locker room. The nearest fixed station map is about 30 tiles away in a straight line. Engineers now start with a handheld station map in their backpack. Use **Open backpack**, take the map with an empty active hand, then click **Open station map** above your hands. The button appears only while the map is in the active hand. The existing **Use held item** shortcut still works; the active-hand hint shows its current key when bound. The map opens centered on the device; search for **Engineering** to select its yellow ring. The cyan dot marks the device. Both stay visible above room labels, and the dot fits inside the ring when you reach the pin. **Direct to pin** shows the straight-line distance from the cyan device to the yellow room marker, rounded up to the next meter. Walls and detours can make the walk longer. Close the map to move, then reopen it to see the pin from your new position. **Center on destination** jumps back to that room, and **Clear pin** removes the marker. It is local to your character and station; it does not persist across rounds.

A connected smoke test joins as Station Engineer on Packed, opens the actual backpack, uses the map, selects Engineering, moves with gameplay input, and clicks the actual locker-room power panel to restore a mapped light after a test-only outage. This does not measure wayfinding by an unfamiliar human, and ordinary rounds do not automatically stage a fault.

For a first-time human usability test, give the player only the objective. Test the board first, then separately ask the player to locate the appropriate room and panel from a normal station spawn. Neither an isolated board nor a scripted client click proves normal-station wayfinding.
