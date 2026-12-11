# Features wire services by hand, without a container

The engine has no dependency-injection container. Each Feature creates its own services in `Start` and adds them to `GameContext.Services`, a registry of instances keyed by type. Before anything starts, `Build()` asks every Feature what it requires, fails with a message that names the missing `Use…` call, and starts each Feature after the Features it requires. This replaces the earlier plan of a source-generated container ([architecture.md](../design/architecture.md#the-app-host), [api-guidelines.md](../design/api-guidelines.md#dependency-injection)).

## Constraints

- No reflection, and AOT- and trim-safe ([ADR 0009](0009-aot-and-trimming-first.md)).
- Features are chosen at run time by the builder: the same game binary runs with or without an Authority, a Transport is picked from settings, and the Editor opens from a command-line flag ([ADR 0010](0010-editor-is-optional-and-trimmable.md)).
- A missing Feature is an error that names the `Use…` call that fixes it.

## Options

| Option | Licence | Fits the constraints? |
| --- | --- | --- |
| `Microsoft.Extensions.DependencyInjection` | MIT | No. It builds objects through reflection at run time. Most of it is AOT-annotated, but open generics and some patterns still warn |
| [Jab](https://github.com/pakrym/jab) | MIT | Partly. No reflection and no run-time dependency, but registrations are attributes on a `[ServiceProvider]` class and are fixed at compile time. Features picked at run time would need one container per combination, declared by the game |
| [Pure.DI](https://github.com/DevTeam/Pure.DI) | MIT | Partly. No reflection and no run-time dependency, but the composition comes from `DI.Setup()` code analysed at compile time. Same problem as Jab |
| Explicit wiring by Features | — | Yes. No dependency, nothing to generate, and run-time choice is just whether a `Use…` call was made |

Both source-generated containers could be shipped commercially. They were rejected because they don't fit the shape, not because of their licences.

## Why explicit wiring

- **The graph is small and coarse.** There is roughly one service per package (Assets, Sessions, Audio), each built from a handful of others. A container's strength is wiring deep graphs of small objects, and the engine doesn't have those.
- **Run-time choice is the point of the builder.** A compile-time container either fixes the set of Features or makes the game declare one container per combination. Both defeat `UseGameDefaults()` and command-line switches.
- **One place to read.** A Feature's `Start` shows in plain code what it creates and from what. Errors come from our own validation, with messages in our words.
- **Matches the research.** The networking and architecture research already advised explicit construction plus a small registry for engine services ([networking-and-architecture.md](../research/networking-and-architecture.md)).

## Consequences

- `Feature` has `UseCall`, `Roles`, `Validate(FeatureCheck)` and `Start(GameContext)`. `FeatureCheck.Require<TFeature>("Use…()")` checks a requirement and orders the start. Using a Feature of the same type again replaces the earlier one in its place, and `…Defaults()` calls keep Features the game already chose.
- `EngineServices` holds one instance per type. `Get<T>()` on a missing type throws, saying to use and require the Feature that provides it. `EngineApp.Dispose()` disposes services in reverse order of adding.
- Game code reaches services through the context objects. A package exposes its services as C# extension members on `GameContext` (`game.Audio`), so callers don't spell `Services.Get<…>()`. Constructor injection of game code waits until a Feature needs it.
- Lookups by type happen at start-up. Hot paths keep the references they got and never look services up per Tick or Frame.
- Some mistakes surface at `Build()` rather than at compile time. `Build()` runs first thing in every test and every Scripted Run, so they still surface early. An analyzer can check `Require` calls later if this proves weak.
- A game that wants a container for its own code can use one and hand it engine services from the `GameContext`.
