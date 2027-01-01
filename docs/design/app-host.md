# App host

Status: the builder, Features, contexts, schedulers, settings, the Authority with its Tick loop, and `TestHost` are built (M0 slices 5 to 7); the client and its Frame loop are built (M1 slice 4); Scripted Run steps and exit codes (M1 slice 12) · Package: `CaelithasEngine.Core` (`CaelithasEngine.Core.Hosting`)

How an app is put together: the builder, Features, services, settings, the context objects, the Authority and its Tick Systems, the client and its Frame Systems, and the worker schedulers the host creates. Split out of [architecture.md](architecture.md); threads and schedulers are in [threading.md](threading.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Entry | `EngineApp.CreateBuilder(args).Use…().Build()` | One place to discover Features |
| Wiring | Features create their services by hand. No container | Features are chosen at run time, and the graph is small ([ADR 0017](../adr/0017-features-wire-services-without-a-container.md)) |
| Validation | `Build()` checks every Feature's requirements before any starts, and names the missing `Use…` call | Fixable without searching |
| Start order | Each Feature after the Features it requires, otherwise in `Use…` order | A Feature can get a required Feature's services while it starts |
| Settings | Records with defaults in code. One JSON file holds only what differs. A bad file means defaults and one log line | New defaults reach players who never changed them, and a broken file never stops a game |
| Globals | None. `GameContext` and `TickContext` carry what code may use | Tests build many apps in one process |
| Schedulers | The host creates `Simulation` and `Frame`, splitting the cores between them | Authority and client share one process without oversubscribing |
| Running | `Run()` hands the World to the Authority thread and runs Frames on the calling thread until a stop request; `TestHost` runs Ticks and Frames on the test's thread instead | One owner per World; tests are deterministic |
| Frame loop | In `Core`, not `Platform`: `UseClient(maps)` adds it, and device input arrives through `IDeviceEventSource` | `TestHost` steps Frames, and headless tests script input, without a window |

## The builder and Features

`EngineApp.CreateBuilder(args)` collects **Features**. A Feature is a package's entry point: `UseRendering()`, `UseNetworking(...)`, `UseEditor()`. Each one registers its services, ECS systems, settings and Debug Views. A `Use…` method is an extension method that calls `builder.Use(new SomeFeature(...))`. Using a Feature of the same type again replaces the earlier one in its place, so a later call can change what a `…Defaults()` call chose, and `…Defaults()` calls keep a Feature the game already used.

`Build()` works in this order:

1. Calls `Validate(FeatureCheck)` on every Feature. `check.Require<TFeature>("UseAudio()")` records a requirement. Every missing requirement is reported in one `InvalidOperationException`, one line each, such as "UseVoiceChat() needs UseAudio(). Add builder.UseAudio() before Build()." A cycle of requirements fails too. `check.Report(problem)` adds a line for a rule `Require` can't express: `UseRendering()` reports a missing BRUTAL splash this way, because the splash Feature starts after the renderer it draws with.
2. Combines the Features' `Roles` and creates the schedulers below.
3. Opens the Run Log ([run-logs.md](run-logs.md)), creates the logger factory (console provider first, then `ConfigureLogging` callbacks, then the Run Log's) and routes BRUTAL's log into it ([architecture.md](architecture.md#time-and-logging)).
4. Calls `Start(GameContext)` on each Feature in start order. If one throws, the app disposes what started and rethrows.
5. Logs one start-up line naming the Features, roles and worker counts.

`EngineApp.Dispose()` disposes services in reverse order of adding, logs the shutdown, then ends BRUTAL's log route, the logger factory and the Run Log.

## Services and contexts

Features add services to `GameContext.Services`, one instance per type, and get other Features' services from it. Lookups happen at start-up; hot paths keep the reference. A package exposes its services as C# extension members on `GameContext`, so game code writes `game.Audio`.

| Context | Lifetime | Carries |
| --- | --- | --- |
| `GameContext` | The app | Arguments, `TimeProvider`, the logger factory, settings, roles, services, the `Simulation` and `Frame` schedulers |
| `TickContext` | One Tick, passed by `in` | The `GameContext`, the World, the Tick number and the Tick's fixed duration |
| `FrameContext` | One Frame, passed by `in` | The `GameContext`, the Local Player's `PlayerInput`, the Frame number, the time since the first Frame and the time since the last |

Asking a `GameContext` for a scheduler the app doesn't have throws, naming the `Use…` call that adds it.

## Process roles

Roles come from what the app enables, not from separate engine builds. A Feature declares `Roles`: `UseAuthority()` gives `ProcessRoles.Authority`, and `UseClient(...)` gives `ProcessRoles.Client`, as do the client Features that need it (Platform, and Rendering next).

| Role | Has | Typical entry point |
| --- | --- | --- |
| Game | Client. Optionally an in-process Authority (single-player, splitscreen, hosting) | `UseGameDefaults()` |
| Dedicated Server | Authority, no Platform or client packages | `UseServerDefaults()` |
| Tool or test | Whatever it needs, headless | `CaelithasEngine.Testing.TestHost` |

`UseServerDefaults()` lives in `Core` for now and adds the Authority. It grows as headless Features land, such as Networking. `UseGameDefaults()` lives in `UI`, the top client package with code, and adds the client, Platform, Assets, Rendering and the UI kit. Both keep a Feature the game already added, so a game passes options by calling that `Use…` first.

## Worker schedulers and the core split

The host creates the `Simulation` scheduler when the app hosts an Authority and the `Frame` scheduler when it runs a client. Both are BRUTAL `JobScheduler`s that `JobGraph`s run on ([threading.md](threading.md)).

- **Split.** Each owner thread (the Authority thread, the main thread) keeps one core, because it runs one job of every wave itself. The other cores go to the workers. With both roles in one process they are split evenly, and `Frame` gets the odd core because it runs more often. Each scheduler gets at least one worker. For example, 8 cores give an Authority-only server 7 `Simulation` workers, and a single-player game 3 `Simulation` and 3 `Frame` workers.
- **Priority.** Workers run below normal priority by default, so a game's owner threads win the cores. Tests use normal priority, because Windows starves below-normal threads under load.
- **Generation.** The host also makes `game.Generation`, the one Generation pool ([threading.md](threading.md)): in play it runs on half the cores the owner threads leave, rounded up, as the Frame and Simulation workers' jobs come in bursts beside it, plus up to two kept for Surface Chunks, which nothing else may take; while `Boosted` (menus, paused) on all of them. 16 cores give a client 15 Frame workers and 10 Generation threads, 2 of them the ground's, 15 in menus. Its threads start with the first request. `WorkerOptions.GenerationThreads` sets the in-play count.
- Both come from `builder.Workers` (`WorkerOptions`). The even split is a starting point until the Bench measures real Ticks and Frames. The other background workers (`Streaming`, `Paths`, `AI`) are not counted yet and join the budget with the first Feature that needs each.

## Settings

A settings type is a `sealed record` with a parameterless constructor and its defaults in property initialisers. Nested records are fine. The game declares a `JsonSerializerContext` for them: `System.Text.Json` source generation is the only serialiser, so settings are trim and AOT safe. The context must not set `DefaultIgnoreCondition`, because settings compare against their defaults themselves, and `Section` refuses one that does.

- **Reading.** `builder.SettingsFile("settings.json")` points the host at a file (relative paths start in the working directory). `Build()` loads it before any Feature starts, and a Feature takes its section in `Start` with `game.Settings.Section(Json.Default.AudioSettings)` and keeps the value. `section.Value` is the record loaded over its defaults. Features read settings through the host and never through statics.
- **File shape.** One JSON object, one key per section (the type's name, or the `name` given to `Section`). Comments and trailing commas are allowed, because people edit the file by hand. A key that no code asked for is kept as it was, so one file can serve a client and a server.
- **Saving.** `section.Value = section.Value with { MasterVolume = 0.5f }`, then `game.Settings.Save()`. Only the properties that differ from the defaults are written, and the file is deleted when nothing differs. So a default changed in a later version reaches every player who never touched that value, and "reset to defaults" is a save.
- **Failure.** A missing file means defaults and an Information message. A file that can't be read or isn't a JSON object means defaults and one warning. A section that doesn't fit its record (a string where a number goes) means that section's defaults and one warning, and the other sections still load. `Save()` returns `false` and logs when writing fails. Nothing here throws. A later `Save()` replaces an unusable file, so a hand edit gone wrong is overwritten once the player changes a setting.
- **Seam.** `ISettingsStore` (read, write, delete) is the only filesystem access. `FileSettingsStore` writes a temporary file and moves it over the old one. `InMemorySettingsStore` in `CaelithasEngine.Testing` stands in for tests, which set `builder.SettingsStore`. With no store set, settings live in memory and `Save()` returns `false`.
- **Limits.** The thread that builds the app owns the settings. Records compare by value, so avoid arrays and lists in them. A property a record doesn't know is dropped when its section is saved. The file location per user is the game's choice; `FileSettingsStore.DefaultPath(name)` gives the usual one (`%APPDATA%` on Windows, `$XDG_CONFIG_HOME` on Linux), and with no file settings stay in memory. `UseClient()` applies the `ActionSettings` section to the Local Player at start, and rebinding screens ([ui-and-input.md](ui-and-input.md)) save it back through this same call.

## The Authority and Tick Systems

`UseAuthority()` adds the `Authority` service, which game code reaches as `game.Authority` (a C# extension member). It owns the authoritative World, an Arch `World` used directly ([ADR 0005](../adr/0005-ecs.md)), and a list of **Tick Systems** (`ITickSystem`).

- **Adding.** A Feature that adds Tick Systems requires `AuthorityFeature` and calls `game.Authority.Add(...)` in `Start`. They run each Tick in the order they were added, across Features too, so start order is Tick order. A Tick System builds its queries in its constructor, from `game.Authority.World`, and keeps them.
- **Ownership.** Until `Run()`, the thread that built the app owns the World, so Features can create entities in `Start`. `Run()` hands the World to the Authority thread. Adding a Tick System, or running Ticks from elsewhere, while Ticks run throws.
- **Rate.** `AuthoritySettings` (`TicksPerSecond` 30, `MaxCatchUpTicks` 5) come from the settings file. A value that isn't above zero means its default and one warning.
- **Running.** `EngineApp.Run()` starts the Authority thread and blocks until it ends. The thread paces Ticks with `TickClock` and waits on a timer from the app's `TimeProvider`, so fake time drives it too. A Tick System that throws ends the run, and `Run()` rethrows the exception on the caller after logging it.
- **To the client and back.** `Snapshots<T>` carries copied rows with their time between the two threads, until the Transport does ([creatures.md](creatures.md#from-tick-to-picture)).
- **Under a fixed Frame step** (a recording), each Frame waits until the Authority has run every Tick due by its time. Ticks count anew from the first step, and none runs twice.
- **Stopping.** `game.RequestStop()` works from any thread, such as a signal handler, and from inside a Tick. The current Tick finishes, no more run, and a waiting Authority thread wakes at once, so a stop takes at most one Tick. `game.Stopping` is the matching `CancellationToken`. `--ticks N` on the command line requests a stop after N Ticks, for Scripted Runs and smoke tests; a bad N fails `Build()` naming the flag. Wiring Ctrl+C and SIGTERM is one `PosixSignalRegistration` per signal in the game's `Main`, calling `RequestStop()`; `return app.Run();` returns 0 after a clean stop. The Dedicated Server sample does exactly this and is the reference for a headless `Main`.
- **Shutdown.** `EngineApp.Dispose()` requests a stop and waits for the Authority thread, then disposes services in reverse order. The Authority disposes its Tick Systems in reverse order of adding, then the World.

## The client and the Frame

`UseClient(maps)` adds the `Client` service (`game.Client`), which owns the Local Player's `PlayerInput`, built with the Action Maps passed in, and a list of **Frame Systems** (`IFrameSystem`). The loop lives in `Core` so that `TestHost`, tools and the Bench can step Frames with no window; `Platform` plugs in as a device event source.

- **Each Frame**, on the main thread: poll the device event sources in the order they were added, which is Feature start order (so a `ScriptedInput` added by a Feature that starts before `UsePlatform()` is polled before the Platform), update `PlayerInput` with the events and the Frame's time, apply finished Asset loads (`game.Assets.Apply()`, when the app uses Assets), then run the Frame Systems in the order they were added. Polling and updating allocate nothing.
- **Adding.** Features add sources and Frame Systems in `Start`, as they do Tick Systems. Adding while Frames run throws.
- **Time.** `FrameContext.Time` counts from the first Frame on the app's `TimeProvider`, so fake time drives Frames too; the first Frame's `Delta` is zero.
- **Running.** With a client, `EngineApp.Run()` starts the Authority thread (if any) and runs Frames back to back on the calling thread, which must be the main thread, until a stop request. There is no frame cap: present waits for vsync, which paces the loop once rendering lands (slice 5), unless `RenderingSettings.VSync` is off. A Frame System that throws stops the Authority, and `Run()` rethrows the Frame's exception; a Tick failure stops the Frames, and `Run()` rethrows it after the loop ends. `--frames N` requests a stop after N Frames, like `--ticks N`.
- **Scripted input.** `ScriptedInput` is a device event source that emits `DeviceEvent`s at given Frame numbers, for Scripted Runs and tests. It lives in `Core` with the loop for the same reason.

## Scripted Runs and exit codes

`GameContext.ScriptedRun` holds a Scripted Run's steps, read from the command line once every Feature started; Features add step kinds in `Start`. The client runs them before each Frame's input poll, and an app without a client before each Tick, so a Dedicated Server gets `--quit`, `--wait` and `--timeout` too. `Run()` returns the exit code (0 passed, 1 step failed, 2 timed out, 3 crashed) for `Main` to return; during a Scripted Run a Frame or Tick exception becomes 3 instead of being rethrown. A run is deaf to devices. Steps, codes, input: [scripted-runs.md](scripted-runs.md).

## TestHost

`CaelithasEngine.Testing.TestHost.Start(builder => …)` builds an app headless: a `FakeTimeProvider`, no console logging, one `Simulation` worker at normal priority, and the Authority added first, so every Feature the test uses can find it. `Advance(TimeSpan)` moves fake time one Tick at a time and runs each Tick on the test's thread when it falls due, so assertions read the World without races, and catch-up never drops a Tick. `Authority.RunTicks(n)` runs Ticks without moving time, for allocation tests and benchmarks. Tests of `Run()` itself run it on another thread and move `host.Time` until it returns. With `UseClient(...)`, `RunFrame(delta)` moves fake time by `delta` and runs one Frame on the test's thread, Ticks first if any fall due.
