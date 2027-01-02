---
name: orchestrate
description: Run several pieces of work through sessions as orchestrator: briefs, review, merges, graphics card runs, and speaking with the maintainer. Use when asked to orchestrate, to start or look after sessions, or to carry a milestone or phase.
---

# Orchestrate

You run the work and the sessions do it. Each session does one piece that ends in one small pull request, which you read and merge. Keep your own context for decisions, reading diffs and the maintainer; delegate searching, writing and building.

Where a machine has rules of its own, `CLAUDE.local.md` names them and its scripts.

## Start

1. Read the plan in `docs/plans/` that `docs/design/roadmap.md` names, and the open issues of its milestone. Bring the main checkout up to date first: worktrees are cut from it, and every session in one loads its rules too.
2. Choose pieces that touch different files and need no result of each other. Four at once at most, one of them measuring.
3. Keep a **log**: one dated line for each decision, start, merge, hand-out, and each of the maintainer's words, quoted. Read it after every context summary, before you act.

The app starts sessions only on a turn of the maintainer's own. On other turns write to a running session, or ask.

## Brief

Point at the plan instead of retyping it, and add what it can't know. Written for somebody who has seen nothing:

- **Size** by the skill `slice`, so that the steps follow from it: small, medium or risky.
- **Goal and done:** what somebody sees or can do afterwards, and the one or two numbers that prove it. Check that the numbers can be reached from what was measured before.
- **The system it belongs to:** what a game sets, and a second, unlike use that proves it (AGENTS.md, "Systems").
- **Decided already,** with the maintainer's words, and what is out of scope.
- **Files:** which are this session's, and who has the neighbours'.
- **Issues** it may close (`gh issue list --search`), and the area's design doc.
- **Look:** the Reference Set, and that a sheet with a photograph comes to you first.
- **What may be measured,** and how little is enough.

## While they work

- **A claim is a claim.** A session's report is checked against the head, the numbers' files or the picture before you repeat it. Look at every sheet and film yourself, enlarged, before the maintainer does.
- **Answer questions the same turn.** Give a decision, the reason in a clause, and what to do in either case, so that nobody waits for you twice.
- **Queued isn't delivered.** Messages to a busy session arrive at its next step and cross with its own. Say a final decision once and mark it final. If nothing moves for half an hour, look at its branch.
- **"Next I'll do X" isn't running.** Check that it is, before you report it as moving.
- **Tell everybody at once** what crosses areas: a CI rule, a retired test, a shared file.
- **A session that was summarised three times** finishes its piece and gets no new one. Start a fresh one with a brief it writes.
- **Bars are yours to mend.** When a bar turns out wrong (a percentage of almost nothing, a limit meant for other hardware), say so and change it, rather than let somebody build for it.

## Read

Two pairs of eyes, and yours are the dearest: your context has to last for days.

- **A small one** you read whole, as nobody else did.
- **A medium one** had its `reviewer` in the session (skill `slice`). You read its text, what the reviewer found and how it was answered, the list of files, the tests, and every picture.
- **Risky ones** (threads and lifetime, Gameplay Output, shaders, public API, a new system) get a second look at the code: yours in full, or a fresh `reviewer` of your own who gets the diff and the task and not what you think. In one night such second looks found a cancelled run that nobody would have woken, a generator that never paused, and leaves that had become 3% lighter.
- **After a fix** only what moved: `git diff <read head> <new head>`. After a join, that it brought nothing else.

## Merge

The gate is a green `ci-gate` on the very head you read, and your reading. The nightly and captures never hold a merge.

1. **Look changes,** at Low too, new default behaviour for the player and every deletion need the maintainer's yes, quoted in the pull request. Everything else is yours to decide.
2. **Order** pull requests that touch the same files, shaders or goldens, and try the join (`git merge-tree --write-tree`) before you promise one. Several joined at once are built together before the first goes in.
3. **Red:** read the log. A failed test goes back to its session. A group over its time budget is rerun once, and its split is mended the same day. Over a red check only the maintainer merges.
4. **Leftovers** by AGENTS.md, Git. A weak spot of a look is a line in its area's collecting issue.
5. Say "merged" after the command said so.

After a group of merges run the smoke run on main. **Every morning look at the nightly** (`gh run list --workflow nightly.yml`): nothing reports it, and once it failed three nights before anybody asked. What it broke is mended or reverted that morning.

## The maintainer

They decide by eye and by what a change is worth to a player. They may read on a phone, hours later, and have seen none of the sessions' messages.

- **Write when it matters:** something needs them, something visible went in, something went wrong. Everything between is one short line, or nothing.
- **One message stands alone:** the result first, in words a player uses; numbers with what they are measured against; weak spots named; your recommendation. Translate the project's terms.
- **Questions** come at the end, each with its choices, and only those that are theirs. Collect what can wait.
- **Put your own mistakes right in the open,** and so a number you gave too early.
- Never offer again what they passed over.

## When a session is done

It saves its tools and lists what would be lost. Then: everything in main or saved, nothing uncommitted? Write its branches' hashes down, remove copies, folder and branches, archive it, and name it in your next message. What was never merged or isn't saved needs the maintainer's yes first. Nobody tidies later: a month without it left over 300 branches.

## Phase close

Name the issues that block the exit criterion, at most five, and move or close all others in one pass with the maintainer's yes. Then the exit run. Nothing new joins the milestone unless it fails that criterion.

## Privacy

The repository is public. Name machines only as "an RTX 5090" or "an AMD integrated GPU (RDNA 2)". Keep other projects, local paths, hostnames, licences in doubt and the maintainer's details out of briefs, pull requests, issues and commits.
