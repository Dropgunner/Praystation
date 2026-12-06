# Lobby join clarity

## Problem

The same lobby button reported “Not Ready” or “Ready” before the round, then offered “Join” once the round started. The player had to infer whether each label described a state or named an action. A closed mid-round join could also leave a disabled button without explaining why. The [SS14 Getting Started guide](https://wiki.spacestation14.com/wiki/Getting_Started) explains the distinction between readying before the round and choosing a job during one; the UI should communicate that distinction without requiring outside reading.

## Design

Separate the action from the result. In one stable place beside the existing lobby controls, display a verb or clear unavailability on the button and a sentence below it:

| Server state | Primary control | What the UI explains |
|---|---|---|
| Before round, not ready | Ready Up | Readying makes the player eligible for consideration at round start. |
| Before round, ready | Cancel ready | The server confirmed readiness, but has not chosen a job. |
| During round, join open | Choose a job | Open the existing job picker; observing remains optional. |
| During round, join restricted | Joining closed (disabled) | Joining is closed for this round; observing still works. |

The rationale is visible system status and familiar wording ([Nielsen Norman Group](https://www.nngroup.com/articles/visibility-system-status/)), plus explaining the consequence of activating a game UI control before activation ([Xbox Accessibility Guideline 114](https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/114)). This is a focused Praystation design, not an upstream SS14 lobby proposal.

## Constraints and verification

Keep the existing command, job picker, readiness rules, and observation behavior. Use server-confirmed readiness; never render a local press as confirmation. No job is promised. Recompute the panel when either the round or late-join policy changes, and use text rather than color alone. The regression test instantiates the actual lobby UI and exercises state transitions, including a stale late-join restriction after a restart. Graphical layout and whether a first-time player understands the copy are separate checks, not claimed by the automated test.
