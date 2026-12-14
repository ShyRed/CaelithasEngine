# M0 plan: Foundations

Status: M0 done (slices 1 to 10) · The slice plan for milestone M0 of the [roadmap](../design/roadmap.md). Each slice is one pull request with tests passing, docs updated, and a note of what was measured.

## Goal and exit criterion

M0 builds what every later milestone stands on: the `Core` host and Features, the job graph, the ECS, settings, logging, `Testing`, the analyzers and the Bench tool. Nothing here draws a pixel.

**Exit criterion:** `CaelithasKingdoms.DedicatedServer` is a headless host that ticks and exits cleanly. Measured as:

- `--ticks 300` runs 300 Ticks at 30 Hz and exits with code 0. Ctrl+C or SIGTERM exits with code 0 within one Tick.
- Start-up and shutdown are logged through `ILogger`, and settings load from defaults in code plus an optional JSON file.
- A steady-state Tick allocates zero bytes, pinned by an allocation test.
- The nightly `aot-publish` job publishes and runs it as NativeAOT on Windows and Linux with zero trim and AOT warnings.

Already in place before M0: the solution skeleton, CI on Linux for every pull request and on Windows for main, the nightly and release workflows, and the package layering test.

## Slices

| # | Slice | Delivers | Depends on |
| --- | --- | --- | --- |
| 1 | Spikes | ECS and BRUTAL NativeAOT answers, recorded in ADR 0005 and ADR 0009 | — |
| 2 | Time and logging | `TimeProvider` everywhere, Tick pacing, BRUTAL log routing | 1 |
| 3 | `Testing` basics | `Eventually`, fake time, `Allocations.AssertNone` in the package | 2 |
| 4 | Job graph | `JobGraph`: Tick and Frame jobs with dependencies on BRUTAL's scheduler | 3 |
| 5 | App host and Features | `EngineApp`, `Use…` Features, `Build()` validation, service wiring ADR | 3 |
| 6 | Settings | Defaults in code, JSON overrides through source-generated JSON | 5 |
| 7 | Tick loop and ECS | Authority thread running the Tick, World and systems, clean shutdown, `TestHost` | 4, 5, 6 |
| 8 | Analyzers | `CaelithasEngine.Generators` with `CE0002` and `CE0003` | 2 |
| 9 | Bench skeleton | `tools/CaelithasEngine.Bench` with JSON output and `--compare` | 4 |
| 10 | Headless sample | The DedicatedServer meets the exit criterion | 7 |

Slices 8 and 9 touch no shared files with slices 4 to 7, so they can run in parallel with them.

The detail of each slice, its refined plan and what it measured, is in [m0-slices.md](m0-slices.md) (slices 1 to 6) and [m0-slices-tick-loop-and-tools.md](m0-slices-tick-loop-and-tools.md) (slices 7 to 10).

## Not in M0

The Generator framework (Recipe, Seed, `DetMath`) moves to M3 with its first Generators. Assets and the Asset Cache, Actions and saves move to the milestones that first use them (M1, M1 and M7).
