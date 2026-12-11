# M0 plan: Foundations

Status: slices 1 to 3 done, slice 4 next · The slice plan for milestone M0 of the [roadmap](../design/roadmap.md). Each slice is one pull request with tests passing, docs updated, and a note of what was measured.

## Goal and exit criterion

M0 builds what every later milestone stands on: the `Core` host and Features, the task graph, the ECS, settings, logging, `Testing`, the analyzers and the Bench tool. Nothing here draws a pixel.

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
| 4 | Task graph | Latency-class schedulers, dependencies, continuations, main-thread queue | 3 |
| 5 | App host and Features | `EngineApp`, `Use…` Features, `Build()` validation, service wiring ADR | 3 |
| 6 | Settings | Defaults in code, JSON overrides through source-generated JSON | 5 |
| 7 | Tick loop and ECS | Authority thread running the Tick, World and systems, clean shutdown, `TestHost` | 4, 5, 6 |
| 8 | Analyzers | `CaelithasEngine.Generators` with `CE0002` and `CE0003` | 2 |
| 9 | Bench skeleton | `tools/CaelithasEngine.Bench` with JSON output and `--compare` | 4 |
| 10 | Headless sample | The DedicatedServer meets the exit criterion | 7 |

Slices 8 and 9 touch no shared files with slices 4 to 7, so they can run in parallel with them.

### 1. Spikes

- `spikes/m0-ecs/`: the four checks in [ADR 0005](../adr/0005-ecs.md), run inside a NativeAOT binary: zero trim warnings, allocation-free queries, snapshot and restore of 100k entities, change detection Replication can use. **Result:** Friflo.Engine.ECS failed (trim warnings, LGPL dependencies). Arch passed and is accepted. Its consequences land in slice 7: our own snapshot codecs, stable component ids and dirty marks.
- `spikes/m0-aot/`: a console app that calls into every BRUTAL package in `Directory.Packages.props`, loading each native library without needing a GPU, window or audio device, published as NativeAOT on Windows and Linux with zero warnings. Windows runs locally. Linux runs in a temporary workflow on the spike branch. **Result:** all 25 packages pass on both OSes with zero warnings in reachable code ([ADR 0009](../adr/0009-aot-and-trimming-first.md#m0-spike-result)).
- Stryker.NET on Microsoft.Testing.Platform with xUnit v3 ([testing-and-ci.md](../design/testing-and-ci.md#open-questions)), run in slice 3 once `Core` had tests. **Result:** it works. The surviving mutants also showed slack in `BrutalLogRouting`, fixed in slice 3. The nightly Stryker job is still to add.

### 2. Time and logging

- Time comes from `TimeProvider` everywhere; reading the system clock is a build error in engine packages. Tests use `FakeTimeProvider`, which advances by call.
- `TickClock` paces fixed-rate Ticks with exact integer accumulation and capped catch-up. Pulled forward from slice 7 because client prediction needs it too.
- Logging: one engine `ILoggerFactory`, console provider by default, with BRUTAL's process-wide `LogSystem` routed into it under `Brutal.*` categories. Recorded in [architecture.md](../design/architecture.md#time-and-logging).
- Measured: `TickClock` allocates nothing per call (allocation test). The shared `Allocations` and `SerialTests` helpers start in `tests/Common`.

### 3. `Testing` basics

- `Eventually.Until` and `Allocations.AssertNone` moved from `tests/Common` into `CaelithasEngine.Testing`, which brings `FakeTimeProvider` with it. They fail with stock exceptions, so the package doesn't tie a game to xUnit. Only `SerialTests`, an xUnit collection, stays in `tests/Common`.
- Every test project references the package through `tests/Directory.Build.props`. `Thread.Sleep` joined the banned symbols for tests, as the docs already claimed.
- Its own test project. Tests use the package the way a game's tests would.

### 4. Task graph

- On top of BRUTAL's batch `JobScheduler` ([architecture.md](../design/architecture.md#threading)): one scheduler per latency class (`Simulation`, `Frame`, `Generation`, `Streaming`, `Paths`, `AI`), dependencies, continuations, and a queue the owner thread drains.
- Core counts split between Authority and client. Below-normal worker priority in games, normal in tests.
- Measured: zero allocations per scheduled job in steady state, and latency of a dependency chain (Bench, slice 9).

### 5. App host and Features

- `EngineApp.CreateBuilder(args)`, Features as `Use…` extension methods, `Build()` validation whose message names the missing `Use…` call, `UseServerDefaults()`.
- A new ADR decides service wiring: a source-generated container (for example Jab or Pure.DI) against explicit wiring by Features. Constraints: no reflection, AOT-safe, Features chosen at run time by the builder.
- `GameContext` and `TickContext` instead of statics.

### 6. Settings

- Settings types are records with defaults in code. A JSON file overrides only what differs, and saving writes only the differences ([ui-and-input.md](../design/ui-and-input.md)).
- `System.Text.Json` source generation only. A bad file never crashes: it falls back to defaults and logs once.
- Measured: round-trip property test of defaults plus overrides.

### 7. Tick loop and ECS

- The Authority thread owns the authoritative World and runs the Tick paced by `TickClock` (30 Hz default, 5 Ticks catch-up).
- Features register ECS systems that run in order each Tick. Clean shutdown: stop request, finish the current Tick, dispose in reverse order.
- `TestHost` runs the host headless; `Advance(TimeSpan)` drives Ticks with fake time.
- Arch per [ADR 0005](../adr/0005-ecs.md): queries are reused, never built per Tick, and stable component ids are source-generated. Snapshot codecs and dirty marks wait for saves and Replication.
- Measured: allocation test of a steady-state Tick with systems over 10k entities.

### 8. Analyzers

- `src/CaelithasEngine.Generators`, shipped inside `Core`'s package. It targets `netstandard2.0` because Roslyn loads analyzers there: the one exception to `net11.0` only, recorded in ADR 0016.
- `[HotPath]` and `[Deterministic]` attributes in `Core`. `CE0002` flags allocations in `[HotPath]` methods. `CE0003` flags non-deterministic APIs in `[Deterministic]` code. The `CE0003` code fix lands with `DetMath` in M3.
- Each rule gets a page in `docs/analyzers/` with a bad and a good snippet, and analyzer tests on source strings.

### 9. Bench skeleton

- Fixed seeds, Release only, JSON output, alternating runs, `--compare` with medians and noise floors ([editor-and-tools.md](../design/editor-and-tools.md)).
- Decide BenchmarkDotNet against an own harness, by whether alternating baseline runs from a git worktree fit it.
- First benchmarks: task graph dependency chain, ECS query, empty Tick.

### 10. Headless sample

- `CaelithasKingdoms.DedicatedServer` uses `UseServerDefaults()`, adds one system, and meets the exit criterion above.
- The nightly `aot-publish` job runs it with `--ticks 300` on both OSes and checks the exit code.

## Not in M0

The Generator framework (Recipe, Seed, `DetMath`) moves to M3 with its first Generators. Assets and the Asset Cache, Actions and saves move to the milestones that first use them (M1, M1 and M7).
