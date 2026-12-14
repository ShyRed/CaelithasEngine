# M0 slices: tick loop and tools

Status: M0 done (slices 1 to 10) · The detail of each slice of the [M0 plan](m0-foundations.md): its plan, its refined plan and what it measured. Slices 7 to 10 are here; slices 1 to 6 are in [m0-slices.md](m0-slices.md).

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
