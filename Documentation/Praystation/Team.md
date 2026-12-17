# Working together on the local Interview

[Contributor rules](../../CONTRIBUTING.md) · [Reproduce evidence](../../Tools/blueprint/README.md) · [Standalone blueprint](../../docs/blueprint/praystation-blueprint.html) (download and open locally)

The review branch is `praystation/local-interview`. The workflow below is proposed for this fork. No issue, assignment, project field, review rule or permission is created by these files. Existing contributor and licence requirements still apply. This adapts the [Pick Your AI collaboration guide](https://github.com/Pick-Your-AI/pick-your-ai-research/blob/main/CONTRIBUTING.md) to a single practice room.

## What exists today

The repository already includes [CODEOWNERS](../../.github/CODEOWNERS), [issue templates](../../.github/ISSUE_TEMPLATE) and [workflow definitions](../../.github/workflows). These files do not establish which checks run or which protections are enabled on the fork. Respect applicable code-owner review separately from task ownership. Confirm the agreed review base before opening any PR. Never target upstream by accident.

## Before writing

1. Group the work under one parent issue, **Local interview reliability**. Make one native sub-issue per reviewable result with acceptance criteria, excluded paths and a rollback plan. Check current assignees and open PRs first. The single assignee owns the change. An agent working for that person uses their agreed scope. If unassigned or another writer owns it, wait for allocation. Never infer ownership from a label.
2. Record base SHA, branch and file list on the issue. Use a fork if you lack push permission. Use separate clones for untrusted agents. Worktrees share refs, Git configuration and credentials, so they only isolate edits. Never give an agent secrets. For an assigned issue, substitute its actual number and slug below.

```sh
git fetch origin praystation/local-interview
git worktree add -b contrib/123-offer ../ps-123 FETCH_HEAD
cd ../ps-123
git rev-parse HEAD
git submodule update --init --recursive
dotnet build Content.IntegrationTests
python3 Tools/blueprint/check.py
```

3. Use native **blocked by** only when work cannot proceed. Link related evidence with **see also**. If a project board exists, track status and priority in fields independently of topic labels. A file collision is a blocker. Stop, agree which owner changes the shared file, then rebase after their review. Never edit another worktree or reset shared refs.

## Three candidate sub-issues

These are unassigned briefs. Each owns a different path. Run from the built checkout. The shared JobTest.cs is outside all three scopes.

| Deliverable and write scope | Acceptance and command |
|---|---|
| A · Add table-driven addressee tests in new `Content.IntegrationTests/Tests/Praystation/LocalAddressTest.cs` | Cover quoted requests, negation and an expired unnamed reply alongside a valid named request. Run `dotnet test Content.IntegrationTests --filter FullyQualifiedName~LocalAddressTest`. Report discovered case count. |
| B · Clarify recovery after a dismissed form in `Resources/Locale/en-US/praystation/power-drill.ftl` | Keep the same key, state the empty-hand clerk interaction and avoid raw markup. Run `python3 Tools/blueprint/check.py` and inspect the changed line. Both credit branches must pass. Report any unverified clipping. |
| C · Add a no-network launcher argument test in new `Tools/blueprint/test_launcher.py` | Use Python unittest and subprocess to pass an invalid fault to the real Bash script. Require exit 2 and the usage hint before startup. Run `python3 -m unittest discover -s Tools/blueprint -p test_launcher.py`. No running game or model needed. |

## Review and handoff

Send the maintainer a draft with issue, base and head SHAs, changed files, reproduced symptom, commands, counts including skips, local model status, unresolved risks and revert commit. A handoff transfers the assignee only after the receiving owner accepts. Keep one writer. Independent review should rerun the relevant check in a clean checkout and verify a negative control. Only maintainers merge after approval. A task assignment alone never authorizes pushing, posting, merging or changing settings.

Use invented inputs only. Keep services on loopback and never interrupt a player. No paid APIs, model downloads, personal paths, transcripts, keys, logs, caches, binaries, screenshots or raw evidence in commits. Inspect `git diff --cached --check` and the full staged diff before handoff. Distinguish a scripted repair, a real local model decision, a rendered check and an unaided human run.
