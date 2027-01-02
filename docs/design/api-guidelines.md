# API guidelines

Status: in force; some of what it describes is not built yet · Applies to every public type in every `CaelithasEngine.*` package.

The engine's API must be learnable from code, completions and short examples, without reading walls of text. That goes for people and for AI agents equally. These rules are how we get there. A reviewer can reject a public API for breaking one.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Vocabulary | Names come from [GLOSSARY.md](../../GLOSSARY.md); one concept, one name | Predictable names make completions and search work |
| Shape | Deep modules: small interfaces, sensible defaults, complexity inside | Less to learn per capability |
| Entry | Everything starts at `EngineApp.CreateBuilder(args).Use…()` and the `GameContext` | One place to discover features |
| Docs | Short XML summaries plus `<example>` code; snippets are compiled in CI | Examples beat prose and can't rot |
| Guidance | Roslyn analyzers with code fixes for engine rules | Mistakes are caught where they're typed |
| Errors | Messages say what's wrong and what to do next | Fixable without searching |
| Stability | SemVer, `PublicApiAnalyzers` from the first preview, MinVer from git tags | Breaking changes are deliberate |

## Vocabulary

We use the deep-module vocabulary: **module** (anything with an interface and an implementation), **interface** (everything a caller must know, including invariants and costs), **depth** (behaviour per unit of interface), **seam** (where an interface lives) and **adapter** (what fills a seam). One adapter makes a hypothetical seam; two make a real one. So a seam needs a second adapter before it earns its place, and a test fake counts.

## Naming

- Use glossary terms in type and member names: `OrbitalBody`, `UniversePosition`, `Recipe`, `Zone`. Never use an _Avoid_ word (`Planet` is fine only for a type that really is just planets).
- No `Manager`, `Helper`, `Util`, `Handler` or `Base` suffixes. Name the thing: `Assets`, `Sessions`, `Scatter`.
- Follow .NET casing. Two-letter acronyms stay upper case (`UI`, `XR`, `AI`, `IO`). BRUTAL's lowercase vector types (`double3`, `float4x4`) are used as they are.
- Namespaces match the package and folder: `CaelithasEngine.Universe.Rails`.
- Use SI units: metres, seconds, kilograms, kelvin. Angles are radians in maths APIs. Degrees appear only for latitude, longitude and settings shown to players, and the name says so (`latitudeDegrees`).
- Booleans read as questions (`IsSleeping`, `HasAtmosphere`). Methods that can fail without an exception use `Try…`.

## Shape

- **Few methods, simple parameters.** If a method needs more than about four parameters, it takes an options `record` with defaults, so `new ScatterOptions { Density = 0.8 }` reads as documentation.
- **Defaults are the recommended path.** `UseGameDefaults()` gives a correct, fast game. Settings exist to change a good default, never to reach one.
- **Values are immutable.** Data types are `readonly record struct` or `record`. Mutation happens through the ECS or through a clearly named owner.
- **No async in the game loop.** Loading returns a handle that fills in (`Handle<T>.IsReady`), not a `Task`. `Task` appears only at edges such as HTTP, file dialogs and start-up.
- **Hot-path overloads.** A convenient overload may exist beside a `Span<T>`/`ref` overload. The hot path is the one the docs show for per-frame use.
- **No C# events in hot paths.** React to changes through ECS queries and observers. Events are for rare things (player joined, settings changed).
- **Context objects over globals.** No static mutable state. `GameContext`, `TickContext` and `FrameContext` carry what a callback may use. That also makes tests easy.

## Dependency injection

Features create their services by hand in `Start` and add them to `GameContext.Services`. There is no container, no reflection and no runtime scanning ([ADR 0017](../adr/0017-features-wire-services-without-a-container.md)). A Feature declares the Features it needs with `FeatureCheck.Require<T>("Use…()")`, and `Build()` reports a missing one with the name of the `Use…` call that provides it. Game code receives services through the context objects: a package exposes them as extension members on `GameContext`, such as `game.Audio`. Mechanics are in [app-host.md](app-host.md).

## Documentation in code

- Every public type and member has an XML `<summary>` of three lines or fewer, in glossary words. Mechanics (layouts, call order, costs) go in `<remarks>`.
- Every type a game is expected to use has an `<example>` with compilable code. Examples live in `docs/snippets/*.cs`, are included into XML docs and the design docs by region name, and are compiled by the test suite, so they can't rot.
- Each package has a `README.md` (shown on NuGet) with a quick start of 20 lines or fewer.
- The repository root has `llms.txt`, a plain index of the docs that an AI agent can fetch first, and `AGENTS.md` for agents working in the repository.

## Analyzers

`CaelithasEngine.Generators` ships analyzers, and `CaelithasEngine.Generators.CodeFixes` their code fixes, for rules people and agents break by accident:

| Id | Rule |
| --- | --- |
| `CE0001` | A `float3` position is stored in a component or field outside a Zone-local type. Use `UniversePosition` or a `ZonePosition` |
| `CE0002` | An allocation in a method marked `[HotPath]` (LINQ, closures, boxing, `new` of reference types, string building) |
| `CE0003` | Non-deterministic API in `[Deterministic]` code: `Math.Sin/Exp/Pow`, `Random`, clocks, `Guid.NewGuid`, `Dictionary` enumeration order. Code fix: use `DetMath` or `Seed` |
| `CE0004` | A Generator's output changed without a version bump. This is reported by its golden test, with a fix-it hint |
| `CE0005` | Text that is not a safe literal passed as an ImGui format string |
| `CE0006` | A replicated component contains a type with no generated serializer |
| `CE0007` | A `[Component]` struct can't get a stable id: two share one, or it is generic. Reported by the component id generator |
| `CE0008` | A raw `ImGui.*` call in a Screen, a type that implements `IScreen` (or is nested in one). Screens draw through the UI kit |
| `CE0009` | A pause point of a Generator's run (`GenContext.PausePoint`, `ThrowIfCancelled`, `For`) inside a `lock`: work that wants the lock would wait for a run that waits for it |

Rule numbers are stable, and each has a page in `docs/analyzers/` with a bad and a good snippet. `CE0002` and `CE0003` are built (M0) and run on code marked `[HotPath]` and `[Deterministic]` (attributes in `CaelithasEngine.Core.Analysis`), and `CE0007` comes with the component id generator (M0). The `CE0003` code fix, `Math.Sin` and its relatives to `DetMath`, shipped with `DetMath` (M2). It lives in `CaelithasEngine.Generators.CodeFixes`, because the Workspaces it needs must stay out of the analyzer assembly (RS1038). `CE0005` and `CE0008` are built (M1), and so is `CE0009`. A Screen is marked by the `IScreen` interface, not an attribute or a namespace: a Screen must implement it to be shown, so the rule cannot be dodged by forgetting a mark ([research](../research/roslyn-analyzers.md)). The others wait for the packages they guard. The project targets `netstandard2.0` because Roslyn loads analyzers there ([ADR 0016](../adr/0016-target-dotnet-11.md#analyzers-target-netstandard20)).

## Errors

- Use stock exception types only (BRUTAL convention).
- The message names the problem, the value, and the fix: "OrbitalBody 'Kerra III' has no Surface generator. Call `body.UseSurface(new TerrainSurface(...))` or pick a Star System Recipe that assigns one."
- Content errors (a missing Asset, a bad Recipe field) never throw in a running game. They fall back, log once and appear in a Debug View ([architecture.md](architecture.md#assets-caching-and-errors)).

## Stability and versions

- Versions come from git tags via MinVer. All engine packages share one version, so a game updates them together.
- `Microsoft.CodeAnalysis.PublicApiAnalyzers` tracks the public surface from the first preview release. A change to `PublicAPI.Shipped.txt` is a visible review item.
- Before 1.0, minor versions may break APIs. Each break is listed in `CHANGELOG.md` with the replacement.
- `[Experimental("CEX…")]` marks APIs that may still change. Using one is a warning the game must acknowledge.

## Review checklist

- [ ] Names come from the glossary, with no suffixes like `Manager`.
- [ ] Is there a simpler signature? (Fewer parameters, an options record, a better default.)
- [ ] The `<summary>` is three lines or fewer, and an `<example>` exists for game-facing types.
- [ ] No allocation, `async` or LINQ on a per-frame or per-tick path.
- [ ] No reflection; the type is AOT- and trim-safe.
- [ ] Error messages say how to fix the problem.
- [ ] `PublicAPI.Unshipped.txt` is updated.
