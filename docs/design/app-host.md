# App host

Status: the builder, Features, contexts and schedulers are built (M0 slice 5); settings, the Tick loop and `TestHost` follow in slices 6 and 7 · Package: `CaelithasEngine.Core` (`CaelithasEngine.Core.Hosting`)

How an app is put together: the builder, Features, services, the context objects, and the worker schedulers the host creates. Split out of [architecture.md](architecture.md); threads and schedulers are in [threading.md](threading.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Entry | `EngineApp.CreateBuilder(args).Use…().Build()` | One place to discover Features |
| Wiring | Features create their services by hand. No container | Features are chosen at run time, and the graph is small ([ADR 0017](../adr/0017-features-wire-services-without-a-container.md)) |
| Validation | `Build()` checks every Feature's requirements before any starts, and names the missing `Use…` call | Fixable without searching |
| Start order | Each Feature after the Features it requires, otherwise in `Use…` order | A Feature can get a required Feature's services while it starts |
| Globals | None. `GameContext` and `TickContext` carry what code may use | Tests build many apps in one process |
| Schedulers | The host creates `Simulation` and `Frame`, splitting the cores between them | Authority and client share one process without oversubscribing |

## The builder and Features

`EngineApp.CreateBuilder(args)` collects **Features**. A Feature is a package's entry point: `UseRendering()`, `UseNetworking(...)`, `UseEditor()`. Each one registers its services, ECS systems, settings and Debug Views. A `Use…` method is an extension method that calls `builder.Use(new SomeFeature(...))`. Using a Feature of the same type again replaces the earlier one in its place, so a later call can change what a `…Defaults()` call chose, and `…Defaults()` calls keep a Feature the game already used.

`Build()` works in this order:

1. Calls `Validate(FeatureCheck)` on every Feature. `check.Require<TFeature>("UseAudio()")` records a requirement. Every missing requirement is reported in one `InvalidOperationException`, one line each, such as "UseVoiceChat() needs UseAudio(). Add builder.UseAudio() before Build()." A cycle of requirements fails too.
2. Combines the Features' `Roles` and creates the schedulers below.
3. Creates the logger factory (console provider first, then `ConfigureLogging` callbacks) and routes BRUTAL's log into it ([architecture.md](architecture.md#time-and-logging)).
4. Calls `Start(GameContext)` on each Feature in start order. If one throws, the app disposes what started and rethrows.
5. Logs one start-up line naming the Features, roles and worker counts.

`EngineApp.Dispose()` disposes services in reverse order of adding, logs the shutdown, then ends BRUTAL's log route and the logger factory.

## Services and contexts

Features add services to `GameContext.Services`, one instance per type, and get other Features' services from it. Lookups happen at start-up; hot paths keep the reference. A package exposes its services as C# extension members on `GameContext`, so game code writes `game.Audio`.

| Context | Lifetime | Carries |
| --- | --- | --- |
| `GameContext` | The app | Arguments, `TimeProvider`, the logger factory, roles, services, the `Simulation` and `Frame` schedulers |
| `TickContext` | One Tick, passed by `in` | The `GameContext`, the Tick number and the Tick's fixed duration |
| `FrameContext` | One Frame | Comes with the first client package |

Asking a `GameContext` for a scheduler the app doesn't have throws, naming the `Use…` call that adds it.

## Process roles

Roles come from what the app enables, not from separate engine builds. A Feature declares `Roles`: `UseAuthority()` gives `ProcessRoles.Authority`, and client Features (Platform, Rendering) will give `ProcessRoles.Client`.

| Role | Has | Typical entry point |
| --- | --- | --- |
| Game | Client. Optionally an in-process Authority (single-player, splitscreen, hosting) | `UseGameDefaults()` |
| Dedicated Server | Authority, no Platform or client packages | `UseServerDefaults()` |
| Tool or test | Whatever it needs, headless | `CaelithasEngine.Testing.TestHost` |

`UseServerDefaults()` lives in `Core` for now and adds the Authority. It grows as headless Features land, such as Networking.

## Worker schedulers and the core split

The host creates the `Simulation` scheduler when the app hosts an Authority and the `Frame` scheduler when it runs a client. Both are BRUTAL `JobScheduler`s that `JobGraph`s run on ([threading.md](threading.md)).

- **Split.** Each owner thread (the Authority thread, the main thread) keeps one core, because it runs one job of every wave itself. The other cores go to the workers. With both roles in one process they are split evenly, and `Frame` gets the odd core because it runs more often. Each scheduler gets at least one worker. For example, 8 cores give an Authority-only server 7 `Simulation` workers, and a single-player game 3 `Simulation` and 3 `Frame` workers.
- **Priority.** Workers run below normal priority by default, so a game's owner threads win the cores. Tests use normal priority, because Windows starves below-normal threads under load.
- Both come from `builder.Workers` (`WorkerOptions`). The even split is a starting point until the Bench measures real Ticks and Frames. The background workers (`Generation`, `Streaming`, `Paths`, `AI`) are not counted yet and join the budget with the first Feature that needs each.

## Seams for the next slices

- **Settings (slice 6)** attach to the builder beside `Workers` and `Time`, and Features read them in `Start`.
- **The Tick loop (slice 7)** starts in `AuthorityFeature.Start`: the Authority thread, the World and `TickClock`. It passes a `TickContext` to each system, and `EngineApp` gains `Run()`. Shutdown stays reverse order.
- **`TestHost` (slice 7)** builds an app with a `FakeTimeProvider`, normal worker priority and no console logging.
