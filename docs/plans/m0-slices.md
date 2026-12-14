# M0 slices

Status: M0 done (slices 1 to 10) · The detail of each slice of the [M0 plan](m0-foundations.md): its plan, its refined plan and what it measured. Slices 1 to 6 are here; slices 7 to 10 are in [m0-slices-tick-loop-and-tools.md](m0-slices-tick-loop-and-tools.md).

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

### 4. Job graph

- `JobGraph` runs jobs with dependencies as waves on a BRUTAL `JobScheduler`, for the `Simulation` and `Frame` classes ([architecture.md](../design/architecture.md#threading)). The owner runs one job per wave itself, and a job's exception is rethrown on the owner, because on a BRUTAL worker it ends the process.
- Measured before building: a BRUTAL batch of 8 small jobs round-trips in about 6 µs (median) and allocates nothing on the owner. An allocation test pins a graph rebuilt every Tick at zero bytes.
- Changed from the first plan: the background classes (`Generation`, `Streaming`, `Paths`, `AI`) are not BRUTAL batches. They need work that arrives while other work runs, priorities and cancellation, so they become engine-owned workers built with the first feature that needs each. The core split and worker priorities move to slice 5, where the host creates the schedulers.

### 5. App host and Features

- `EngineApp.CreateBuilder(args)` collects Features through `Use…` extension methods. Using a Feature of the same type again replaces the earlier one in place, and `UseServerDefaults()` keeps Features the game already chose. `Build()` validates every Feature before any starts: `FeatureCheck.Require<T>("Use…()")` both checks a requirement and starts the required Feature first. All missing requirements are reported in one message naming each `Use…` call.
- [ADR 0017](../adr/0017-features-wire-services-without-a-container.md) decides service wiring: Features wire their services by hand into `GameContext.Services`, with no container. Jab and Pure.DI (both MIT) fix their registrations at compile time, which fights Features chosen at run time, and the engine's service graph is small and coarse. No package was added.
- `GameContext` (arguments, `TimeProvider`, the logger factory, roles, services, schedulers) and `TickContext` (a value: the context, the Tick number and duration) replace statics. `TickContext` is used from slice 7.
- The host creates the `Simulation` scheduler for an Authority and the `Frame` scheduler for a client (`ProcessRoles`, declared by Features). Each owner thread keeps one core, and the rest are split evenly between the two, with the odd core to `Frame`. Workers run below normal by default, and tests set normal through `WorkerOptions`. `UseAuthority()` is a seam: slice 7 starts the Authority thread and Tick loop in it.
- The host owns the logger factory, with the console provider first, routes BRUTAL's log into it, and logs start-up and shutdown. Services are disposed in reverse order of adding.
- Docs: [app-host.md](../design/app-host.md) is new. Threads and schedulers moved from `architecture.md` into [threading.md](../design/threading.md), which brings `architecture.md` down from 15.5 KB to 12.5 KB.
- **Result:** five behaviour tests on the public interface cover the validation message, start order with service lookup, reverse disposal, the core split and priority (a six-row theory), and `UseServerDefaults()` logging start, stop and BRUTAL messages. There is no hot path in this slice, so there is no allocation test. The even split is unmeasured until the Bench exists (slice 9).

### 6. Settings

- Settings types are records with defaults in code. A JSON file overrides only what differs, and saving writes only the differences ([ui-and-input.md](../design/ui-and-input.md)). Designed in [app-host.md](../design/app-host.md#settings).
- `AppSettings` is on `GameContext.Settings`, loaded by `Build()` before any Feature starts. A Feature takes a `SettingsSection<T>` in `Start` with the game's source-generated `JsonTypeInfo<T>`, so there is no reflection and no registry. `builder.SettingsFile(path)` is the one call a game or the sample makes; `builder.SettingsStore` takes any `ISettingsStore`.
- Saving compares each section's JSON with its defaults' JSON, so it needs no per-type code. It deletes the file when nothing differs and keeps sections nobody asked for. A missing, unreadable or invalid file never crashes: defaults and one log message, per bad section too.
- The filesystem is one seam, `ISettingsStore`: `FileSettingsStore` (temporary file, then move) and `InMemorySettingsStore` in `CaelithasEngine.Testing`. The file adapter is the only code here that touches disk and has no test of its own.
- Property tests: the repo had none, and [testing-and-ci.md](../design/testing-and-ci.md) names CsCheck, so it was added (MIT, test projects only) through `Directory.Packages.props`.
- **Result:** three behaviour tests (overrides over defaults; minimal save that keeps unknown sections; a six-row theory of missing and bad files, each logging once) plus one host test that a Feature reads its section in `Start` and saves it. One CsCheck property saves random settings over a random earlier file and checks that loading gives them back and that all-defaults leaves no file; breaking the delete-when-empty rule makes it fail. Settings are not a hot path, so there is no allocation test.

