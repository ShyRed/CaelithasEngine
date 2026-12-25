# CaelithasEngine.Core

App host, schedulers and job graph, ECS world, time, settings, Assets and the Asset Cache, Actions, saves and deterministic maths.

## Quick start

```csharp
using CaelithasEngine.Core.Hosting;

// A Dedicated Server: an Authority that ticks at 30 Hz, logging to the console.
using var app = EngineApp.CreateBuilder(args)
    .UseServerDefaults()
    .Use(new MovementFeature())             // its Start calls game.Authority.Add(new MoveSystem(...))
    .Build();

app.Run();                                  // until app.Context.RequestStop(), or --ticks N
```

The Authority owns the World (Arch, used directly) and runs each Feature's Tick Systems in order every Tick. Mark component structs `[Component]` to give them stable ids for saves and Replication.

Settings are records with defaults in code. `SettingsFile("settings.json")` adds an optional JSON file that overrides only what differs, and a Feature takes its section in `Start` with `game.Settings.Section(...)`.

Every run keeps a Run Log on the player's computer, and a crash leaves a Crash Report beside it. Nothing is sent. `RunLogFolder("logs")` moves them, `RunLog = null` turns them off, and `game.RunLog.SetFact("Quality", "High")` adds a fact to both.

Actions are what code reads instead of devices. Declare an `ActionMap` and its `ButtonAction`, `AxisAction` and `Axis2DAction` fields once; each Local Player's `PlayerInput` keeps a context stack of Maps (`input.Push(Menu.Map)`), reads the Frame's `DeviceEvent`s in `Update`, and answers `input.Pressed(Gameplay.Jump)` or `input.Value(Gameplay.Move)` with dead zones applied. Rebinds save as an `ActionSettings` section.

Generators are pure: a `Generator<TRecipe, TOutput>` turns a Recipe (a record struct implementing `IRecipe`, holding a `Seed`) into content, and `generator.Key(recipe)` keys the Asset Cache. Child Seeds come from `seed.Derive("trunk")` and `seed.At(i)`, never from `Random`. In `[Deterministic]` code, `DetMath.Sin` and its relatives give the same bits on every OS; analyzer CE0003 offers the rewrite from `Math`.

A package adds its Feature with a `Use…` extension method on `EngineAppBuilder`. `Build()` fails with a message naming any `Use…` call a Feature needs and the app lacks.

Part of [CaelithasEngine](https://github.com/ShyRed/CaelithasEngine). Design: see the repository's `docs/design/`, starting with `app-host.md`.
