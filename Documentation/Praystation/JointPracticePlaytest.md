# Joint Practice: first-player check

**Goal:** find the first thing a newcomer cannot figure out, and whether the
Assistant's contribution is apparent. This is a private diagnostic, not a
public test or an agent benchmark.

## Prepare

- Use the joint shortcut on the preview Mac. Verify the local model and private
  server before handing over the controls. Restart the launcher for a fresh
  room between operators; reconnecting to the same round can return an observer.
- Ask a willing player who's new to Praystation. Record only whether they've
  played another Space Station game. Explain that this is a test of the game
  and includes an AI crewmate; don't show the repair walkthrough.
- Decide whether this is a full first-launch test or a repair-only test in
  advance. For repair-only, the operator can select Station Engineer. Don't
  silently omit a lobby stall when evaluating first launch.

## Run

Say only: **“A room in Engineering went dark. Get the lights back on.”**

Observe without coaching for up to ten minutes, or until they finish or ask
to stop. Note the first decisive stall and what they actually did. If they
ask for help, record the time and what help was given; score the rest as
assisted. Don't replay the same participant as a newcomer.

Before explaining the mechanic, ask:

1. What, if anything, did your crewmate do that changed what you did?
2. Would you try a second fault? What makes you say that?

## Write the result

- Build revision and setup: full launch or repair-only.
- Prior experience: yes/no. Outcome: unaided, assisted, stopped, or setup failure.
- First stall: elapsed time and observed action. Mention help separately.
- Assistant: offered, held, unavailable, or not requested. Distinguish the
  observed game action from the player's interpretation.
- Light: dark → lit, still dark, or unobserved. Label whether the light was seen
  by the player, confirmed by a same-fixture server/client test, or both.

Don't store participant names, raw chat, video, or recordings by default. Don't
treat a failed model call as player confusion, an earlier automated pass as
evidence this round succeeded, or one participant's response as a retention
estimate. Change the first demonstrated blocker before adding new features.

See [First-round UX and launch instructions](FirstRoundUX.md). The launch guide
contains the repair walkthrough; keep it out of the participant's view.
