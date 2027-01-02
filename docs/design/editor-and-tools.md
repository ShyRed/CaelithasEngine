# Editor and tools

Status: designed; `Bench`, Scripted Runs (M1 slice 12), `Preview` (M3 slice 6) and the test host, waits and allocation checks of `Testing` built; the Editor and the rest not · Packages: `CaelithasEngine.Editor` (depends on UI, Audio, Gameplay and AI), `CaelithasEngine.Testing`, `tools/CaelithasEngine.Bench`, `tools/CaelithasEngine.Preview`

The engine is code first. The **Editor** is a layer on top of the running game that inspects and tunes it, and a game can turn it on or off. Around it sit the tools a human or an AI agent uses to check work: scripted runs, a test host, a benchmark tool and a headless preview tool.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Shape | Overlay of docked panels over the running game, not a separate program | Must inspect the live game, multiplayer included ([ADR 0010](../adr/0010-editor-is-optional-and-trimmable.md)) |
| On/off | The game references the Editor package itself + trimming switch `IsSupported` + run-time gate | Developer decides per build; shipped games carry no Editor |
| Edits | Data, not code: Recipes and settings JSON, plus "Copy as C#" | Keeps the game code first |
| Inspection | Source-generated component metadata, no reflection | AOT/trim safe ([ADR 0009](../adr/0009-aot-and-trimming-first.md)) |
| Gizmos | Our own | BRUTAL has no ImGuizmo |
| Hot reload | `dotnet watch`, one `MetadataUpdateHandler` | Dev only; not under AOT. The handler is not built yet |
| Verification | Scripted runs with exit codes, screenshots, timing JSON; steps live in the host | Same tool for human QA and AI agents, and a Dedicated Server gets `--quit` and `--timeout` |
| Perf | `Bench` with fixed seeds, `--compare`, noise floors | Measure, never guess |

## Goals and non-goals

- Turn the Editor off completely with no cost; open it in a running game with a key.
- Debug any engine area from a panel or a console command.
- Make AI-written changes checkable by commands that return a clear pass or fail.
- Non-goals: scene files as the source of truth, a separate editor executable, a visual scripting tool.

## Design

### Editor on and off

1. **Build time:** the game's own project references `CaelithasEngine.Editor`; the Editor package is never part of the meta-package, which cannot reference it "in Debug only". The game template adds the reference with a condition (`Condition="'$(Configuration)' == 'Debug'"` or an `EnableEditor` property). One static bool property is marked `[FeatureSwitchDefinition("CaelithasEngine.Editor.IsSupported")]` (in `System.Diagnostics.CodeAnalysis`, .NET 9 and later; verify on our SDK) and implemented as `AppContext.TryGetSwitch`; a `RuntimeHostConfigurationOption` with `Trim="true"` set to false makes the linker replace it with a constant and remove all Editor code.
2. **Feature:** `UseEditor()` on the app builder registers panels and Debug Views through each feature's inspection interface.
3. **Run time:** when supported, a gate decides whether it may open: Debug builds or `--editor`. F1 toggles it. Everything reads that one property; wrapping it in another check defeats the trimmer.

### What the Editor is

Docked ImGui panels over the game, using the multi-viewport support in [ui-and-input.md](ui-and-input.md). Panels can drift into their own windows. In a **Session** the host gets the full Editor; clients get it only when the host grants permission, and then see only Interest-bound data. Editor commands that change state run as Authority-checked requests, never as client-side writes.

### Panels

| Panel | Shows |
| --- | --- |
| Entity inspector | Components and Stats of the selected entity, edited live. Metadata comes from a source generator over component structs |
| Universe browser | Galaxy → Star System → Orbital Body; select to teleport the camera or open a body's Recipe |
| Recipe editor | Edit a **Recipe**; the **Generator** previews live on a worker; a seed scrubber steps through Seeds; save writes JSON. For bodies in a game without the Editor: [`BodyScreen`](body-recipes.md#in-the-game-bodyscreen) |
| Asset browser | Assets by name, Asset Cache status, missing-asset counts |
| Settings | Engine and game settings, saved as JSON |
| Console | Commands with autocomplete; every Debug View has a command |
| Profiler | CPU and GPU timings per scope, allocations per frame, frame graph |
| Network inspector | Per-player bandwidth, ping, loss, Replication per entity type |
| Audio inspector | **Playbacks**, buses, loudness, room data |
| AI assist | Chat with a model and ComfyUI texture generation. Output is untrusted data, shown for review before it is saved ([generative-ai.md](generative-ai.md)) |

### Debug Views catalog

Toggled from a menu and by `debug <name> on|off`. Each feature registers its own:

- Rendering: wireframe, depth, normals, overdraw, GPU timings.
- **Detail Levels**: colour by level; **Impostor** use.
- **Zones** and **Reference Frames**: bounds, origins, frame hierarchy.
- Physics: bodies, contacts, sleeping.
- **Interest**: who sees what; Replication bandwidth per player.
- Audio: rays, rooms, occlusion, virtual versus real Playbacks.
- Navigation: paths and costs.
- AI decisions: NPC choices and Dialogue fallbacks with counted reasons.

### Gizmos

Own translate, rotate and scale gizmos drawn with ImGui draw lists over a View. They work in Zone-local floats, so they stay precise far from the Universe origin. Snapping and local/world toggle are included. Controller-friendly handles are a later question.

### Edits are data, not code

The Editor changes Recipes and settings and writes JSON files that code names. "Copy as C#" turns the current Recipe into a code expression to paste into game code, so the code-first path stays the source of truth. Entity edits are runtime-only and never saved as scenes.

### Hot reload

`dotnet watch` applies code edits in JIT builds. One engine `MetadataUpdateHandler` is to clear generated component tables and UI layouts; it is not built yet. Rude edits (layout changes) need a restart, and hot reload does not exist under AOT. Generated registries can go stale; the handler is to rebuild them.

### Scripted runs

A run is a command line of steps with meaningful exit codes, the base for human QA and for AI agents checking their work: [scripted-runs.md](scripted-runs.md) has the steps, exit codes, screenshots and the SDR rule.

### `CaelithasEngine.Testing`

`TestHost` runs the app headless with fakes behind every seam. Fake time advances by call. `Eventually.Until(condition, what)` replaces sleeps and fails naming what it waited for. Allocation assertions run a gen0 GC and measure the thread's allocated bytes. Loopback sessions connect an Authority and clients in one process with simulated latency and loss. Tests never need a GPU, window, audio device or network.

### `tools/CaelithasEngine.Bench`

Fixed seeds, JSON output, Release only, alternating runs. It reports time and alloc/op, and `--compare` uses medians with noise floors. The baseline builds in a git worktree of the base commit. A real-time no-GPU "fly" scenario catches hitches (not built). It is our own small harness, not BenchmarkDotNet ([ADR 0018](../adr/0018-bench-is-our-own-harness.md)).

```text
dotnet run -c Release --project tools/CaelithasEngine.Bench                       # run all, print a table
dotnet run -c Release --project tools/CaelithasEngine.Bench -- --out run.json     # also write JSON
dotnet run -c Release --project tools/CaelithasEngine.Bench -- --compare main     # alternate main and the working tree
```

- **Add a benchmark** by deriving from `Benchmark` (`Setup(BenchContext)` builds input from the seed, `Invoke()` does one unit of work) and listing it in `BenchmarkCatalog`. Names read `Area.Scenario`. `--filter` selects by name.
- **A sample** is as many invokes as fill about 20 ms, after a 300 ms warm-up. A run takes 30 samples per benchmark, in a fresh process, with a GC before each sample. The report holds every sample, their median, their noise and the bytes the measuring thread allocated per operation. Work on other threads is timed but not counted as allocation.
- **Noise** is the median absolute deviation scaled by 1.4826 (a standard deviation for normal data), as a fraction of the median. One slow sample cannot move it.
- **`--compare <git-ref>`** makes a worktree of the commit under `artifacts/bench/`, builds its Bench in Release, then runs both Benches in turn for `--rounds` rounds (default 5), swapping who goes first each round. A side's time is the median of its runs' medians. `--compare <report.json>` compares with a saved run instead; that is not alternated, so machine drift shows up as change.
- **A change counts** when it is more than 3 times the larger side's noise floor and more than 2%. The noise floor is the larger of the typical within-run noise and, from three runs on, the spread of the run medians. Both are noise of single samples and whole runs, not of the median, so the rule is deliberately conservative: it misses small real changes rather than invent them. `--fail-on-regression` exits with 1 when a benchmark is slower or allocates more.
- **Refuses Debug builds** (exit code 2). It is not a test: `dotnet test` never runs it, and its maths has its own small test project.

### `tools/CaelithasEngine.Preview`

Headless Recipe → PNG, GLB, Contact Sheets and statistics over Seed ranges; an acceptance check for **Generators**. `--check` compares `preview.lock.json`'s content hashes, and a picture that moved by FLIP within the Drift Bound. Exit codes: 0 done, 1 stale or over budget, 2 bad usage, 3 failure, 4 a Recipe that does not parse. Details in [generator-contract.md](generator-contract.md#preview-tool).

### Capture and crashes

A hotkey (default F11) triggers a RenderDoc capture through BRUTAL's in-app API. Every run keeps a log file, and a crash gets a report: [run-logs.md](run-logs.md). BRUTAL's monitor package is not used, because it writes no dump at a fault in native code ([research](../research/crash-reporting.md#4-brutals-monitor)).

## API sketch

```csharp
var app = EngineApp.CreateBuilder(args)
    .UseGameDefaults()
    .UseEditor(e => e.OpenWith(Key.F1).AllowClients(false))
    .Build();

// Game code can add its own Debug View and console command.
app.Debug.Add("herds", draw => { foreach (var h in herds) draw.Circle(h.Centre, h.Radius); });
app.Console.Add("spawn", (string kind) => game.Spawn(kind));

// Headless test with fake time.
using var host = TestHost.Start(builder => builder.UseGameplay());
host.Advance(TimeSpan.FromSeconds(5));   // runs each due Tick on this thread
Assert.True(host.Authority.World.CountEntities(herds) > 0);
Allocations.AssertNone(() => host.Authority.RunTicks(1));
```

## Gotchas we design around

- Feature switches only prune code through the attributed property (or a direct `AppContext` read). Keep the check in that one static property.
- Hot reload keeps old instances and misses layout edits; keep data in the ECS, not closures.
- AI output is untrusted. Parse strictly and never use it as a format string; keep keys out of logs.
- Editor commands from clients must pass Authority checks.
- Timing in unit tests is flaky. Use Bench and fake time.
- Windows starves below-normal workers under load. Tests run workers at normal priority.

## Debug Views and tests

The Editor's own tests: panels build headless against fakes; the trimmed build contains no Editor types (an architecture test checks the published assembly list). Scripted runs of the sample game pin screenshots and timings. Golden tests pin Generators. The UI gallery lives in [ui-and-input.md](ui-and-input.md).

## Open questions

- Which console command syntax do both humans and agents find easiest?
- Can "Copy as C#" be generated from Recipe metadata without reflection?
- Should clients ever get write access, or only inspection?
- ~~Which screenshot comparison threshold avoids false failures across GPUs?~~ None: goldens per renderer, and CI compares lavapipe with lavapipe only ([testing-and-ci.md](testing-and-ci.md#screenshot-goldens)). For screenshots FLIP stays a local, advisory cross-GPU check; it bounds only Preview drift.

## Sources

[networking-and-architecture research, section 4](../research/networking-and-architecture.md), [ADR 0009](../adr/0009-aot-and-trimming-first.md), [ADR 0010](../adr/0010-editor-is-optional-and-trimmable.md), [architecture.md](architecture.md), [ui-and-input.md](ui-and-input.md), [generative-ai.md](generative-ai.md).
