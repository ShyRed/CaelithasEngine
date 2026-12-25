---
name: orchestrate
description: Run a milestone or phase as orchestrator, with one session per slice, briefs, GPU slots, reviews and merges. Use when asked to orchestrate, or to implement a milestone or phase through sessions.
---

# Orchestrate

You run the work and the sessions do it. Each slice is one session that ends in one pull request, which you review and merge. Keep your own context for decisions, status and the maintainer, and delegate the reading and building.

## Start

1. Read the plan in `docs/plans/` (`docs/design/roadmap.md` names it) and its session briefs. When a phase has a "how each session runs" doc, such as `nature-foundation-sessions.md`, that doc owns the slice loop. This skill covers your side of it.
2. Pick the first wave from the plan's start order, within its concurrency limit: four sessions at most, and one measuring (**M**) session per GPU queue. This step is done when every session in the wave has a brief.
3. Keep a **tracker** in your scratchpad with one dated line per decision, start, merge and slot hand-out. Re-read it after every context summary.

The app starts sessions only on the maintainer's own turn. On a turn that a session's note or a background task started, propose the session as a card instead.

## Brief

A brief points at the plan section rather than retyping it. It adds only what the plan cannot know:

- **The slice and its plan section,** including the section's "Research first" and "Done when".
- **Absorbs:** the open issues for this slice or its area (`gh issue list --search "<slice> in:body"`, then by area label). The session closes each in its pull request or says why it stays open.
- **Rules newer than the plan:** CI changes, conventions, and the maintainer's decisions, each with its date.
- **Reference Set:** for a Generator or look slice, the Reference Set step (`docs/research/README.md`) and the reference library. `CLAUDE.local.md` names the library's folder.
- **GPU class and the slot rule:** the session asks you before any run on the desktop GPU and tells you when it is done.
- **Approval artefacts** come to you, and you take them to the maintainer.
- **No turn ends on an unstarted step.** The session either starts the step (long work in the background, so its completion wakes the session) or ends on a question to you. A session that writes "next, I'll do X" and stops sits idle until someone messages it.
- **The end:** Conventional Commits, push, a pull request with the repo's footer, and a report of its number. You merge.
- **Privacy wording** (below).

The background states the goal, the decisions so far and how the slice fits, written for someone who has seen nothing.

**Check the brief before sending it** (about 10 minutes, at your strongest effort): every "Done when" bar against the latest results doc, so none is unreachable from numbers already measured; the capture settings pinned from the previous slice (resolution, Render Scale, Quality, present mode); slices in flight that share a seam put in order; and any question only the maintainer can answer asked first.

## Run

- **Slots.** One M session holds the desktop GPU at a time. A capture (**C**) session takes it briefly between M runs. A build or test run waits while an M run or an integrated-GPU run is going, because the integrated GPU shares the CPU. The laptop queue runs independently.
- **Measure the reviewed head.** No measured run, golden capture or approval sheet before the session's review; a fix forced by measurement gets a delta review and reruns only what it affects. Ask for the smoke run's header before granting a hold.
- **Measure to the question.** Grant a hold for runs the brief's "Done when" needs, sized by the phase's measuring rule: one run per side for a large difference, two alternating for a normal one, three only for a recorded baseline; walks sized by Frame count; several settings in one launch. Ask a session to trim a plan that repeats start-up for no new information.
- **Tests.** Sessions run only the tests their change can affect (`docs/design/running-tests.md`); don't ask one for a full local `dotnet test`. You start one full run a night on the local GPU with the command there, when no session needs it, and treat a failure as a red nightly.
- **Queued is not delivered.** A message to a busy session waits until that session's turn ends. When an important message has gone about 30 minutes without the session's branch or pull request moving, check the session and the pull request, then stop its turn or reassign the work.
- **A "next" is not running.** When a session's report ends on a step it says it will do, check that the step is under way (the session working, or a background job of its running) before you report the slice as moving. If it is idle, message it to start.
- **Broadcast** each cross-cutting decision (a CI rule, a convention, a retired test) to every active session at once, as a short note of facts.
- **Blocking decisions land first.** When the maintainer changes what blocks merges, open the minimal pull request yourself within the hour. The full rework follows in its own session.
- **Vendor quirks get a row.** When a session finds a driver or vendor bug, its PR adds a row to `docs/design/gpu-workarounds.md`, and the brief for any slice touching that code names the row.
- **Workarounds are a signal.** When a test needs a longer timeout or a cache trick to fit CI, first ask whether it belongs in CI at all.
- **One decision at a time.** Take findings, sheets and choices to the maintainer one decision at a time, each with your recommendation.

## Merge

The **gate** is the required checks plus a review. Long optional runs, such as the nightly or captures, never hold a merge. The nightly is a safety net: whatever it breaks is fixed or reverted the next morning.

1. **Review** every code pull request adversarially at Opus level. Accept the session's own reported Opus review when it covers the head, checking only that the reviewed, measured and captured commits match the head (the loop's freeze); run your own background review only when they do not, or the change is risky and the session's review was thin. Forward findings to the session, which fixes and pushes. Read docs-only pull requests yourself.
2. **Check** that `gh pr checks <n>` is green on the final head, watching in the background. Diagnose a red check, and rerun it once if the cause is infrastructure. Take any merge over a red check to the maintainer.
3. **Approve:** a look slice needs the maintainer's approval, quoted in the pull request.
4. **Leftovers:** any new issue passes the bar in `AGENTS.md` (Git), and there is at most one. Close what doesn't pass before merging. Weak spots of a look go into their area's collecting issue.
5. **Merge:**
   - a clean change: `gh pr merge <n> --merge`;
   - a breaking or messy one: `--squash` with a `!` subject and a `BREAKING CHANGE:` footer.
6. **Report** to sessions and the maintainer only what the command confirmed.

## Phase close

Name the issues that block the exit criterion, at most five, and move or close all others in one pass with the maintainer's yes. Then start the exit run. Nothing new joins the milestone, unless it fails the exit criterion.

Once a day, put the number of open issues, in total and on the closing milestone, first in the status for the maintainer. If the total rises two evenings in a row, or the milestone's number rises once, the next session only closes issues.

## Privacy

The repository is public. Name machines only as the plan does, such as "a laptop RTX 3070 (115 W)" or "an AMD integrated GPU (RDNA)". Keep private projects, paths, hostnames and the maintainer's details out of briefs, pull requests and commits. Facts specific to a machine live in `CLAUDE.local.md`.
