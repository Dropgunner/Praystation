# Test paths

- Use the Mac **Play Praystation (UI Preview).command** for normal lobby, spawn, gear, and station wayfinding. **Engineer Practice** is a separate private exercise. Start from the matching instructions in `Documentation/Praystation/FirstRoundUX.md`.
- For regression coverage start with `Content.IntegrationTests/Tests/Praystation/` and `Content.IntegrationTests/Tests/Round/JobTest.cs`. Use the narrowest relevant tests before broader checks. A test-only outage does not mean normal rounds create outages.
- For a joint round, a connected witness is not a crewmate. Record whether the model actually chose an action, whether a human coordinated with it, and whether both could observe the same game result. Do not treat a successful script or an agent self-report as player evidence.
- When explicitly handing off work, give the worker the same checkout or authorized source files, exact branch and failing check. Ask them to test the player entry point and report gaps. Resolve reversible blockers; escalate changes to scope, spending, or publication.
