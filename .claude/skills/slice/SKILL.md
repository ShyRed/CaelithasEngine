---
name: slice
description: Carry one piece of work from its task to a pull request - size it, then scout, plan, critic, build, review and proof with the fitting models. Use at the start of every task that changes code, shaders or Recipes here.
---

# Slice

One piece of work, one small pull request. You hold the task, the plan and the judgement; helpers look, build and attack. Each helper starts knowing nothing and returns a summary, so a handover costs tokens and loses detail: make one where a fresh eye or a smaller model earns that.

## 1. Size it

| Size | Signs | Path |
| --- | --- | --- |
| **Small** | You can name the files, and no rule of the engine changes: a fault, a setting, a text, a test | Do it yourself: read (2), two lines on the change and its test (3), build (5), prove (7). No helper and no reviewer: whoever merges reads it |
| **Medium** | Several files or an area you don't know, and what exists stays as it is to the bit: an optional part of a Generator, a new preset, a new screen | All steps but the critic |
| **Risky,** whatever its length | It changes what others stand on: Gameplay Output that exists, threads and state, a native seam, a shader or temporal rule, public API that games will build on, or a system no design doc owns yet | All steps |

Say the size in your first message. Size it again once you know the cause of a fault, or when the mend turns out to add public API, state or a thread, and go back to the step you skipped.

## 2. Scout

Unknown area: one `scout` for each separate question, side by side, such as "what lays rivers today and who reads them". Known area: read it yourself. Done when you can name the files you will change, what is there already, and who else reads it.

Research with cited sources where no design doc owns the thing yet, and the Reference Set before a look (`docs/research/README.md`).

**A fault with an unknown cause** is diagnosed here, before any plan: make it happen again on today's main, measure where the time, memory or wrong value comes from, and change nothing until each cause has proof. Look at the NativeAOT build too, as players have no JIT. Done when every cause is named with its share, and which of them are worth mending; whoever started you hears that first.

## 3. Plan

You write it, with everything you know, in your notes: half a page for a medium one. Goal and how it is proved · files and signatures · what a game sets and the second use · states (first Frame, cut, empty, cancelled, each Quality) · tests and goldens it touches · what is measured · what is out. A bar that can't be reached goes to the orchestrator or the maintainer now.

## 4. Critic

For a risky one: give `critic` the plan and the task, nothing of your doubts. A blocker changes the plan or is answered with evidence. One round; a second only after a "stop".

## 5. Build

- **Yourself** what needs judgement, and whatever would take longer to explain than to do.
- **`builder`** for a part that the plan has settled down to signatures, tests and "done", in files nobody else touches. Two side by side only on separate files. What comes back is read before it is built upon. Came back wrong twice? Do it yourself.
- **`runner`** for a long command whose log you don't need.

## 6. Review, before anything is measured or shown

Commit, then give `reviewer` the diff and the task. Mend what it proves, answer the rest. That commit is the **freeze**: measured runs, goldens and sheets are taken from it once. A later fix gets a review of what moved, and only the runs it touches again.

## 7. Prove and hand over

Affected tests, the smoke run where AGENTS.md asks for it, the sheet for a look. Then the pull request: what changed for a player or a game, numbers, weak spots, summary lines, what CI covers, which size and which helpers, and what the critic or reviewer found.
