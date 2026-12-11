# CaelithasEngine.Core

App host, schedulers and job graph, ECS world, time, settings, Assets and the Asset Cache, Actions, saves and deterministic maths.

## Quick start

```csharp
using CaelithasEngine.Core.Hosting;
using Microsoft.Extensions.Logging;

// A Dedicated Server: an Authority with the Simulation scheduler, logging to the console.
using var app = EngineApp.CreateBuilder(args)
    .UseServerDefaults()
    .Build();

var log = app.Context.Logging.CreateLogger("MyServer");
```

Settings are records with defaults in code. `SettingsFile("settings.json")` adds an optional JSON file that overrides only what differs, and a Feature takes its section in `Start` with `game.Settings.Section(...)`.

A package adds its Feature with a `Use…` extension method on `EngineAppBuilder`. `Build()` fails with a message naming any `Use…` call a Feature needs and the app lacks.

Part of [CaelithasEngine](https://github.com/ShyRed/CaelithasEngine). Design: see the repository's `docs/design/`, starting with `app-host.md`.
