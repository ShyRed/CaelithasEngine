# Architecture

Status: designed; the app host, job graph, Tick loop, ECS World, time and logging in `Core` are built · Read this when a change crosses packages or threads, or touches the frame or tick.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Foundation | BRUTAL packages, .NET 11, `net11.0` only | BRUTAL's `net10.0` builds run on .NET 11. Same end of support as .NET 10 LTS, and SourceLink works ([ADR 0001](../adr/0001-build-on-brutal.md), [ADR 0016](../adr/0016-target-dotnet-11.md)) |
| Shape | Layered NuGet packages. Headless packages never reference GPU, window, audio or microphone code | A Dedicated Server and tests use the same packages as the game |
| Play modes | Single-player hosts a real Authority in-process over a loopback Transport (not built yet) | One code path for solo, splitscreen, LAN, internet and dedicated ([ADR 0004](../adr/0004-single-player-is-an-in-process-authority.md)) |
| Entities | An archetype ECS (Arch, used directly) | Fast, Apache-2.0, zero AOT warnings and allocation-free queries in the M0 spike ([ADR 0005](../adr/0005-ecs.md)) |
| Threads | One owner thread per piece of state. A fixed-rate Authority tick, a variable frame, and workers per latency class | No locks in hot paths. Generation never starves pathfinding |
| Jobs | `JobGraph` runs Tick and Frame jobs as dependency waves on BRUTAL's batch `JobScheduler` (built; nothing gives it work yet). Background work gets engine-owned workers | BRUTAL batches cost about 6 µs and allocate nothing, but have no dependencies and can't take work while running |
| Memory | Unmanaged memory (`Mem`, `PtrOwner<T>`) and pools for bulk data. Zero allocations in steady-state hot paths, enforced by tests | GC pauses are hitches |
| Coordinates | Hierarchical Universe Positions. Floats only relative to a Zone or camera origin | Universe scale with single-precision Jolt and GPUs ([ADR 0002](../adr/0002-hierarchical-coordinates-and-zones.md)) |
| AOT | All libraries `IsAotCompatible`. Source generators instead of reflection | Fast startup, trimming, consoles possible later ([ADR 0009](../adr/0009-aot-and-trimming-first.md)) |
| Editor | Separate package plus a trimming feature switch. Toggled at run time when present | Developers decide per build ([ADR 0010](../adr/0010-editor-is-optional-and-trimmable.md)) |

## Package layers

Dependencies point downward only. An architecture test in `tests/CaelithasEngine.Architecture.Tests` reads every engine assembly's references and fails the build on a violation.

```mermaid
flowchart TD
    subgraph Client["Client layer (needs GPU, window, audio device or microphone)"]
        Editor --> UI
        Editor --> Audio
        UI --> Rendering
        XR --> Rendering
        Rendering --> Platform
        Audio --> Platform
        AudioOpenAL[Audio.OpenAL] --> Audio
        RenderingFsr[Rendering.Fsr] --> Rendering
    end
    subgraph Headless["Headless layer"]
        Gameplay --> Physics
        Gameplay --> Networking
        Gameplay --> AI
        Animation --> Physics
        Animation --> Procedural
        NetRak[Networking.RakNet] --> Networking
        Testing --> Networking
        Procedural --> Physics
        Physics --> Universe
        Networking --> Universe
        Universe --> Core
        AI --> Core
    end
    Editor --> Gameplay
    Editor --> AI
    Rendering --> Procedural
    Rendering --> Animation
    Audio --> Procedural
    Audio --> Physics
    Audio --> Networking
    Gameplay --> Procedural
    Platform --> Core
```

The diagram mirrors the `ProjectReference`s in `src/*/*.csproj`, and the two must change together. Transitive edges are left out. `Core` owns the Generator framework (`Generator<TRecipe, TOutput>`, Recipe, Seed, exact maths), so Universe can generate Star Systems without depending on `Procedural`. `Procedural` holds the building blocks and the built-in Generators, including the Surfaces that implement Universe's seam. It depends on `Physics` so Generators can return a `PhysicsDescription` with their meshes.

Rules:

- `Core` → BRUTAL foundation packages (Core, Memory, Collections, Strings, Numerics, Maths, Concurrency, Logging) `Microsoft.Extensions.Logging` with its console provider, which BRUTAL Logging brings in, and Arch for the ECS ([ADR 0005](../adr/0005-ecs.md)), only.
- Headless packages never reference `Platform`, `Rendering`, `Audio`, `UI`, `XR` or `Editor`, nor BRUTAL's Vulkan, GLFW, SDL, ImGui, OpenAL or FMOD packages.
- Client packages read simulation state only through the **Extract** (an immutable snapshot made at a fixed point in the frame). They never read the ECS directly from another thread. The Extract is not built yet: the sample sets cameras, meshes and lights on `Renderer` directly, and gets the Tick's state through `Snapshots<T>`.
- Backend adapters (`*.RakNet`, `*.OpenAL`) and plug-ins (`Rendering.Fsr`, at the upscaler seam) depend on their seam's package, and nothing depends on one except the app that picks it.
- Cross-area bridges sit in the client package that needs them: `Audio` carries Voice Chat between the microphone and `Networking`, and queries `Physics` for acoustic rays.
- `Editor` may depend on anything. Nothing depends on `Editor`. Editor hooks into a feature through that feature's public inspection interface.
- `tools/*` may reference any package. Nothing references a tool, and tools never ship.

## The app host

`EngineApp.CreateBuilder(args)` collects **Features**, one per package (`UseRendering()`, `UseNetworking(...)`), and `Build()` validates them, naming any missing `Use…` call. Features wire their services by hand, without a container ([ADR 0017](../adr/0017-features-wire-services-without-a-container.md)). Code reaches services through `GameContext` and `TickContext`, never statics. Process roles (Game, Dedicated Server, tool or test) come from the Features an app uses, not from separate engine builds. Details: [app-host.md](app-host.md).

## Worlds and the Session

The Authority owns the **authoritative ECS world**. Each client process owns a **client world**: replicated copies of entities in its Interest plus client-only entities (particles, ambient creatures, UI markers). In single-player both worlds live in one process and still talk through the loopback Transport. That keeps every code path honest at the cost of one memory copy per message. Shared rules (movement steps, Stat formulas, Generators) are pure functions that both worlds call. The client world, Replication and the loopback Transport are not built yet (`Networking` is empty): the sample hosts an Authority when it has Creatures and carries their state through `Snapshots<T>`.

## Threading

One owner thread per piece of state: the main thread runs the variable-rate **Frame**, the Authority thread runs the fixed-rate **Tick** (default 30 Hz, at most 5 Ticks of catch-up), and audio and the microphone have their own threads. Workers own nothing long-lived: `Simulation` and `Frame` are BRUTAL `JobScheduler`s fed by `JobGraph`s, and background work gets engine-owned workers per latency class. Nothing gives `Simulation` or `Frame` work yet. No `async`/`await` or `Task` in the Frame or Tick. Details, the scheduler table and the Frame and Tick pipelines: [threading.md](threading.md).

## Time and logging

- **Time** comes from the `TimeProvider` an engine type is given: `TimeProvider.System` in a game, `FakeTimeProvider` in tests. Reading the system clock directly (`DateTime.Now`, `Stopwatch`, `Environment.TickCount`) is a build error in engine packages (`src/BannedSymbols.txt`).
- **Universe Time** belongs to the Authority, which changes its rate for Time Warp. One temporary exception: the sample's morning keeps Universe Time on the Frame thread, which owns the scene; its Tick System for Creatures doesn't read it ([sample-game.md](sample-game.md)). It moves to the Authority with the first Tick System that reads it.
- `TickClock` paces fixed-rate Ticks for the Authority and for client prediction. It accumulates time as exact integers, so a rate never drifts, and caps catch-up, counting the Ticks it drops.
- **Logging** goes through `ILogger` with source-generated `[LoggerMessage]` methods only. The app host owns one `ILoggerFactory`, with the console provider by default. BRUTAL's process-wide `LogSystem` drops messages until it is initialized, so the host routes it into that factory under `Brutal.*` categories (`BrutalLogRouting`): one set of sinks and one level filter cover both.
- **Run Logs:** every run also writes its log to a file in the player's local folder, and a crash gets a Crash Report there. Nothing is sent. Features add facts and steps through `game.RunLog` ([run-logs.md](run-logs.md)).

## Memory

- Bulk data (mesh, texture, Surface chunk, audio buffers) lives in unmanaged memory via BRUTAL `Mem`/`PtrOwner<T>`, owned by one module and lent out as `Ptr<T>` views.
- Hot paths use `Span<T>`, bounded `stackalloc`, pools and BRUTAL collections and strings. They use no LINQ, capturing lambdas, boxing, `params` arrays or string building. Methods marked `[HotPath]` are checked for this by analyzer `CE0002`, and `[Deterministic]` code by `CE0003` ([analyzers](api-guidelines.md#analyzers)).
- `[module: SkipLocalsInit]` is in every project. Therefore stack memory holds leftovers: write or `Clear()` before reading. Forgetting this makes generation non-deterministic, in a way that changes with JIT tiering.
- Pools cap what they retain, and the engine uses its own pools rather than `ArrayPool<T>.Shared`, which trims per thread and can allocate again on a long-running tick thread.
- Allocation tests (`CaelithasEngine.Testing.Allocations`) pin "zero bytes per frame, tick, entity and packet" for every hot path.

## Coordinates in one paragraph

Positions are stored as Universe Positions: a chain of Reference Frames, with 64-bit integer sectors at galaxy scale and doubles inside a Star System. Gameplay near a player lives in a Zone, which gives physics and rendering a nearby origin, so floats stay precise. Rendering is camera-relative and uses reverse-Z with an infinite far plane. Details are in [universe.md](universe.md).

## Assets, caching and errors

Assets are addressed by name and loaded through `Assets.Load<T>(name)`, which returns a handle at once and streams the data in. Imported files and Generator output share one **Asset Cache**, keyed by the hash of what produced them ([assets.md](assets.md)).

Content problems never crash a game: a missing texture shows the engine's checker, a missing sound is silent, and both are logged once with the Asset's name and counted in a Debug View. Code errors use stock .NET exceptions (BRUTAL convention), with messages that say what to do.

## Licence compliance built in

BRUTAL's licence requires every shipped product to show the BRUTAL logo before gameplay, credit BRUTAL, and ship `NOTICE.txt` ([ADR 0001](../adr/0001-build-on-brutal.md)). The engine does this by default:

- `Splash` shows the logo scaled but unaltered.
- `Credits` collects notices from every package in use.
- The meta-package's `buildTransitive` targets copy `NOTICE.txt` and third-party licence texts into the publish output.

A game can restyle the splash and credits but cannot skip them without an explicit opt-out that names the written permission it holds.

## Hot reload and the Editor switch

- `dotnet watch` hot reload works in development. One engine `MetadataUpdateHandler` is to clear caches that hold reflection-free metadata (for example, generated component tables and UI layouts) after an update; not built yet.
- The Editor is a package. When it is referenced, `CaelithasEngine.Editor.IsSupported` is a trimming feature switch (`RuntimeHostConfigurationOption`, `Trim="true"`), so a shipping profile can set it to `false` and the linker removes the Editor entirely. When it is supported, the game decides at run time whether the Editor can open (default: Debug builds, or the `--editor` command-line flag).

## Testing

The test policy (what to test, what never to test, budgets, CI) is in [testing-and-ci.md](testing-and-ci.md). The structural rules:


- Every package has a test project. Tests never need a GPU, window, audio device, microphone or network: those sit behind seams with fakes.
- Tests never wait on the clock. `Stopwatch`, `Thread.Sleep` and `DateTime.Now` are banned in tests by analyzer. Use `Eventually.Until(condition)` and fake time.
- Generators have **golden tests**: pinned hashes of output for fixed Recipes. Changing a Generator's output bumps its version in the same change.
- Data shared between C# and shaders (uniform layouts, noise constants) has a test that reads both sides.
- GPU, window and audio adapters are checked by **scripted runs** of the sample game. A run is a command line of steps (`--exec`, `--pose`, `--screenshot`, `--quit`) with meaningful exit codes, and screenshots come from the renderer's own frames ([editor-and-tools.md](editor-and-tools.md)).
- Performance is measured by `tools/CaelithasEngine.Bench` (fixed seeds, JSON output, `--compare` with noise floors), never by timing in unit tests.

## Repository layout

```text
src/CaelithasEngine.*/            the packages above
src/CaelithasEngine.Generators/   Roslyn source generators and analyzers (netstandard2.0; shipped inside Core's package)
tests/CaelithasEngine.*.Tests/    one per package, plus Architecture.Tests
tools/CaelithasEngine.Bench/      benchmarks
tools/CaelithasEngine.Preview/    headless Generator previews: Recipe → PNG, glTF, WAV, statistics over seeds
samples/CaelithasKingdoms/        the showcase game (Game, DedicatedServer, shared rules)
templates/                        dotnet new templates (not built yet)
docs/                             design, ADRs, research
build/                            shared MSBuild for packages and shipping apps (not built yet)
```
