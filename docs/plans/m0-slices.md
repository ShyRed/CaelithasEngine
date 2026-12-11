# M0 slices

Status: M0 done (slices 1 to 10) · The detail of each slice of the [M0 plan](m0-foundations.md): its plan, its refined plan and what it measured.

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

### 7. Tick loop and ECS

- The Authority thread owns the authoritative World and runs the Tick paced by `TickClock` (30 Hz default, 5 Ticks catch-up).
- Features register ECS systems that run in order each Tick. Clean shutdown: stop request, finish the current Tick, dispose in reverse order.
- `TestHost` runs the host headless; `Advance(TimeSpan)` drives Ticks with fake time.
- Arch per [ADR 0005](../adr/0005-ecs.md): queries are reused, never built per Tick, and stable component ids are source-generated. Snapshot codecs and dirty marks wait for saves and Replication.
- Measured: allocation test of a steady-state Tick with systems over 10k entities.

**Plan (refined).** Mechanics are in [app-host.md](../design/app-host.md#the-authority-and-tick-systems).

- `UseAuthority()` adds the `Authority` service (`game.Authority`): an Arch `World` and ordered `ITickSystem`s, which Features add in `Start`, each building its `Query` once. `TickContext` gains the World.
- The Authority thread starts in `EngineApp.Run()`, not in `Start`, where it would race Features still starting. It paces with `TickClock` on a `TimeProvider` timer, so fake time drives it too. A Tick System's exception ends the run and `Run()` rethrows it.
- `GameContext.RequestStop()` works from any thread: the current Tick finishes and a waiting loop wakes at once. `--ticks N` stops after N Ticks. `Dispose()` stops, joins, then disposes Tick Systems and the World in reverse.
- `AuthoritySettings` (30 Hz, 5 Ticks catch-up) from the settings file; a value not above zero falls back with one warning.
- `TestHost`: fake time, no console, the Authority added first. `Advance(TimeSpan)` runs each due Tick on the test's thread. `Authority.RunTicks(n)` is the seam it and the Bench use.
- `[Component]` on a `partial` struct gets a generated `ComponentId`, the FNV-1a hash of its full name or a given key. Clashes, generics and empty keys are `CE0007`. `[HotPath]` marks the Tick.

**Measured.**

- Arch 3.2.0 (Apache-2.0; dependencies Apache-2.0 or MIT) added through `Directory.Packages.props`.
- A steady-state Tick with two Tick Systems over 10,001 entities allocates 0 bytes (allocation test).
- Release Bench: `Ecs.Query10k` 6.96 µs median, `Tick.Empty` 6.5 ns, both 0 B per operation.
- Eight new test methods, over five because the slice adds three modules: five for the Authority, one theory for `TestHost.Advance`, two theories for the generator. `dotnet test` passes with 171 tests.
- Waiting for saves and Replication: snapshot codecs, dirty marks, a cross-assembly component registry. Windows timer resolution (about 15.6 ms) can delay single Ticks; slice 10 measures it.

### 8. Analyzers

- `src/CaelithasEngine.Generators`, shipped inside `Core`'s package. It targets `netstandard2.0` because Roslyn loads analyzers there: the one exception to `net11.0` only, recorded in ADR 0016.
- `[HotPath]` and `[Deterministic]` attributes in `Core`. `CE0002` flags allocations in `[HotPath]` methods. `CE0003` flags non-deterministic APIs in `[Deterministic]` code. The `CE0003` code fix lands with `DetMath` in M3.
- Each rule gets a page in `docs/analyzers/` with a bad and a good snippet, and analyzer tests on source strings.

**Plan (refined).**

- **Project:** `netstandard2.0`, `IsAnalyzerProject` (excluded from `IsAotCompatible`), `EnforceExtendedAnalyzerRules` and release tracking on, one dependency: `Microsoft.CodeAnalysis.CSharp` 4.14.0 (MIT, `PrivateAssets="all"`). `Core` references it with `OutputItemType="Analyzer"`, so `Core` is checked by its own rules, and packs the dll into `analyzers/dotnet/cs`.
- **Attributes:** `HotPathAttribute` and `DeterministicAttribute` in `CaelithasEngine.Core.Analysis`, valid on types, constructors, methods and properties. A mark on a type covers its members and nested types.
- **Rules:** both are operation-block analyzers over the marked bodies, lambdas and local functions included. `CE0002` follows the hot-path list in `AGENTS.md`; allocations on a `throw` path are exempt. `CE0003` follows ADR 0006 and the analyzers table in `api-guidelines.md`. Neither follows calls: the callee needs its own mark.
- **Tests:** a small own harness (compile a source string against `Core`, run one analyzer), no extra packages. One theory per rule over bodies (flag or allow), one per rule over where marks apply.
- **Not in this slice:** `CE0001`, `CE0004` to `CE0006`, the `CE0003` code fix, and marking existing `Core` code.

**Measured.**

- 71 analyzer test cases in four theories. The whole suite (`dotnet test`) passes with 119 tests.
- The packed `Core` has the dll under `analyzers/dotnet/cs` and no dependency on Roslyn or Generators. A throwaway `net11.0` project that references the packed package got `CE0002` and `CE0003` from the SDK compiler.
- Existing `Core` code carries no marks yet, so the rules report nothing in the repository's own build.

### 9. Bench skeleton

- `tools/CaelithasEngine.Bench`: fixed seeds, Release only (a Debug build refuses with exit code 2), JSON output, alternating runs, `--compare` with medians and noise floors ([editor-and-tools.md](../design/editor-and-tools.md#toolscaelithasenginebench)). Not part of `dotnet test`.
- Decided in [ADR 0018](../adr/0018-bench-is-our-own-harness.md): an own harness, not BenchmarkDotNet. Alternating runs of a baseline commit built in a git worktree don't fit BenchmarkDotNet's model, and what we measure is small. The decision doesn't lean on a tool being allowed reflection.
- Adding a benchmark is one class plus one line in `BenchmarkCatalog`.
- First benchmarks: the `JobGraph` dependency chain (64 jobs in a line) and 8 waves of 8 jobs.
- **Changed from the first plan:** the ECS query and empty Tick benchmarks needed the ECS and the Tick loop, so they landed with slice 7: `Ecs.Query10k` and `Tick.Empty`.
- Its own test project covers the compare and statistics maths and the allocation count. The harness itself is checked by running it.

### 10. Headless sample

- `CaelithasKingdoms.DedicatedServer` uses `UseServerDefaults()`, adds one system, and meets the exit criterion above.
- The nightly `aot-publish` job runs it with `--ticks 300` on both OSes and checks the exit code.

**Plan (refined).**

- `Program.cs` is the whole host: `.SettingsFile("server.json").UseServerDefaults().UseKingdoms().Build()`, one `PosixSignalRegistration` each for SIGINT and SIGTERM that call `RequestStop()`, then `app.Run()` and `return 0`. It logs start-up, the signal and the stop through `ILogger` with source-generated messages.
- `UseKingdoms()` in the shared `CaelithasKingdoms` library is the small Feature: it reads `KingdomsSettings` (defaults in code, override in the file), founds the Realms and adds `TaxSystem`, which fills each Realm's `Treasury` from its `Subjects` every Tick. Components use the generated stable ids.
- New test project `tests/CaelithasKingdoms.Tests`, as `sample-game.md` planned. One theory covers settings and the Tick System through `TestHost`, and one test pins a steady-state Tick at zero bytes.
- The nightly job stops the Linux server with SIGTERM and checks the exit code. Windows Ctrl+C was checked by hand.

**Measured.**

- NativeAOT on Windows x64: 3.1 MB executable, publish in about 10 s, zero warnings. Three runs of `--ticks 300` took 10.09, 10.10 and 10.14 s (10 s of Ticks plus about 90 ms of start-up) with exit code 0 and 0 Ticks dropped, so the 15.6 ms Windows timer resolution did not cost a Tick here.
- Ctrl+C sent to the running AOT binary's console: "Received SIGINT", exit code 0, stopped after the current Tick (9 ms measured from the signal to the process exit, through a `cmd` wrapper). A `server.json` with a comment, `RealmCount: 5` and 60 Hz was honoured, and `--ticks abc` fails with the `ArgumentException` naming the flag.
- The first publish failed with 37 warnings from Arch's dependency `Collections.Pooled`, which the slice 1 spike had not seen because the spike formatted no enum. Fixed at the source, with the reasons in [ADR 0009](../adr/0009-aot-and-trimming-first.md#the-host-under-nativeaot-m0-slice-10). `IlcScanReflection=false` was tried and rejected: it broke logging.
- GitHub Actions, nightly workflow dispatched on the branch ([run 48880840128](https://github.com/ShyRed/CaelithasEngine/actions/runs/48880840128), all jobs green): both `aot-publish` legs published with zero warnings and ran `--ticks 300` in 10 s with exit code 0 and 0 Ticks dropped, on Windows and on Linux. On Linux, SIGTERM three seconds in logged "Received SIGTERM" and ended the server with exit code 0 after the current Tick.
- A restore with a runtime identifier added a `win-x64` target to the Generators lock file, which locked mode in CI would reject, so the Generators project now declares both runtime identifiers like every other `src/` project.
- Two new test methods (four cases); `dotnet test` summary in the pull request.
