---
status: accepted
---

# The next start reports what a crash could not

A game that uses the engine should say where it went down. Some crashes let no code of ours run any more: a fault inside a GPU driver raises no event in .NET 11, and a NativeAOT game prints nothing about it either ([research](../research/crash-reporting.md#1-what-still-runs-when-a-net-11-process-dies)). This ADR decides who reports those, and that all of it stays on the player's computer.

## Constraints

- Shipped games are NativeAOT, on Windows and Linux ([ADR 0009](0009-aot-and-trimming-first.md)).
- A Frame or Tick allocates nothing for it and never waits for the disk.
- Two instances of a game must not take each other for a crash.
- The player's data is theirs: nothing leaves the computer.

## Options

| Option | Fits? |
| --- | --- |
| A. Handlers inside the dying process | Only for managed exceptions. Managed code may not run at a native fault, and .NET's own hook for it comes with .NET 12 |
| B. A process that watches the game | Sees everything, but every game ships and starts a second program. BRUTAL's monitor has one (2.6 MB), which dumps only when managed code asks |
| C. The run keeps its newest log lines and its current step in a memory-mapped file, and the next start reads what a dead run left | Sees every death on both systems, with no second program. The report comes one start late, and has no native stack |

## Decision

**A for what managed code sees, C for the rest.** An exception writes its Crash Report at once, on the thread that failed. Any other death leaves the mapped file behind, and the next start of the game turns it into a report. A run holds its file locked while it lives, so a file nobody holds is a run that is gone.

Run Logs and Crash Reports are on by default, in the player's own folder for local data. A game can move them or turn them off. **The engine sends nothing, and will not grow a feature that sends without the player's choice each time.** What they hold is in [run-logs.md](../design/run-logs.md).

We write our own rather than use `Ahwoo.BRUTAL.Monitor.Host`: it does not cover native faults, and the parts we need are small.

## Consequences

- A native crash is told at the next start, not at once. A player who never starts the game again has the log, but no report.
- The next start can't tell a crash in a driver from a process someone ended or a power cut. The report says so.
- Steps are cheap enough to mark every Frame System, render pass and driver call, so a report names the last one.
- For a native fault the next start also reads what Windows reported about it, such as the library, and adds that to the report when it can be no other run's. The engine writes no memory snapshot and installs no handler for one: it only names a snapshot Windows kept.
- After a lost GPU, the report also says how far the GPU got, from marks it writes itself as it renders, and what its driver answers. Revisit A when the engine moves to .NET 12.
