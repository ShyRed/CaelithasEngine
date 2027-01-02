# CaelithasEngine: overview

Status: partly built; this page describes the design, the [README](../../README.md) says what works today and the [roadmap](roadmap.md) what comes when · Owner of this doc: whoever changes a goal, principle or package

CaelithasEngine is a code-first 3D engine in C# (.NET 11) on the [BRUTAL](https://github.com/ahwootech/BRUTAL) framework, for Windows and Linux. It is aimed at games set in a universe at true scale: walk through a dense forest, fly to the moon that hangs in the sky, and travel to any star you can see, because every star is a real, generated Star System. Words in **bold** below are defined in [GLOSSARY.md](../../GLOSSARY.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Foundation | C# on BRUTAL, .NET 11, Windows and Linux | Allocation-free foundations and maintained native bindings ([ADR 0001](../adr/0001-build-on-brutal.md), [ADR 0016](../adr/0016-target-dotnet-11.md)) |
| Authoring | Code first: scenes are C#, and Recipes and settings are data | Diffable, testable, friendly to AI agents |
| Distribution | Layered NuGet packages plus a meta-package | Games take only what they use. Backends can be swapped |
| Scale | Hierarchical Universe Positions with Zones | Galaxy to grass blade with float GPUs and single-precision Jolt ([ADR 0002](../adr/0002-hierarchical-coordinates-and-zones.md)) |
| Content | Pure, deterministic Generators | Cache, stream and network by Recipe ([ADR 0006](../adr/0006-pure-deterministic-generators.md)) |
| Play modes | Always an Authority, even in single-player | One code path ([ADR 0004](../adr/0004-single-player-is-an-in-process-authority.md)) |

## Goals

1. **Universe scale without seams.** Galaxies, Star Systems and **Orbital Bodies** on **Rails** share one coordinate model, from galaxy to blade of grass ([universe.md](universe.md)).
2. **Every Orbital Body brings its own Surface.** A **Surface** generator is a plug-in: realistic terrain on one body, voxels on another, a gas giant next door ([universe.md](universe.md), [procedural.md](procedural.md)).
3. **Procedural first.** **Generators** for terrain, flora, rocks, creatures, vehicles, textures, materials, sounds and music ship with the engine. Every Generator produces its own **Detail Levels** and asks the renderer to bake **Impostors** ([procedural.md](procedural.md)).
4. **Massive scenes.** GPU-driven culling, batching, Detail Levels, Impostors and streaming are built in, not left to the game ([rendering.md](rendering.md)).
5. **Modern rendering by default.** Physically based materials with parallax occlusion mapping, **Shading Presets** (Photoreal, Anime and more), HDR output and VR ([rendering.md](rendering.md)).
6. **Multiplayer at any scale.** Splitscreen, shared camera, LAN, internet, player-hosted and Dedicated Server, with no fixed player limit. Each player receives only their **Interest** ([networking.md](networking.md)).
7. **Sound you can feel.** Occlusion, computed room reverb, **Speech** and positional **Voice Chat** ([audio.md](audio.md)).
8. **Ready-made game systems.** Physics, flight, **Vehicles** and **Mounts**, pathfinding, **Dialogue**, **Stats** and saves ([physics.md](physics.md), [gameplay.md](gameplay.md)).
9. **Tools inside the game.** An **Editor** and **Debug Views** that a game turns on or off, plus AI help from OpenAI-compatible and ComfyUI endpoints ([editor-and-tools.md](editor-and-tools.md), [generative-ai.md](generative-ai.md)).
10. **Easy to learn, for people and for AI agents.** It has a small, predictable API, names from the glossary, and code samples instead of prose ([api-guidelines.md](api-guidelines.md)).

## Non-goals

- **No web or mobile platforms** for now. macOS is not a target, even though BRUTAL partly runs there.
- **No scene file format as the source of truth.** Scenes are code. The Editor edits **Recipes** and settings, which are data, and can copy what you build as C#.
- **No n-body orbital simulation.** Orbital Bodies move on Rails only. Ships and projectiles are simulated near the bodies that matter to them.
- **No general-purpose visual scripting.**
- **No FBX import.** FBX needs a proprietary SDK; use glTF 2.0. An OBJ importer may come later.
- **No AI-generated content shipped by the engine itself.** Generative AI helps developers and drives optional in-game features, and its output is always treated as untrusted data.

## Principles

These settle arguments. If a design breaks one, its doc says why.

1. **Code first, data second.** Everything can be set up from C#. Data files (Recipes, settings, imported Assets) are inputs that code names, not hidden wiring.
2. **Pure Generators.** The same Recipe always gives the same output, on any machine and thread. That is what makes caching, streaming and networking cheap ([ADR 0006](../adr/0006-pure-deterministic-generators.md)).
3. **One code path for every way to play.** Single-player runs a real **Authority** in-process. LAN, internet and Dedicated Server reuse it ([ADR 0004](../adr/0004-single-player-is-an-in-process-authority.md)).
4. **Seams only where something varies.** **Transports** and the audio backend have seams because there are several real adapters. Physics is Jolt, with no seam ([codebase-design vocabulary](api-guidelines.md#vocabulary)).
5. **Hot paths allocate nothing.** Per frame, per tick, per entity, per packet: tests check it ([architecture.md](architecture.md#memory)).
6. **One owner per piece of state.** Each piece of state belongs to exactly one thread, and other threads get immutable inputs and results back through queues ([threading.md](threading.md)).
7. **AOT and trimming ready.** No runtime reflection and no runtime code generation, only source generators ([ADR 0009](../adr/0009-aot-and-trimming-first.md)).
8. **Measure, don't guess.** GPU timing, allocation checks and a benchmark tool exist before features that need them.
9. **Usable with any device.** Every UI action works with mouse, keyboard and gamepad, and shows the right **Glyphs** ([ui-and-input.md](ui-and-input.md)).
10. **Licence-clean.** The engine is MIT. Every dependency, Asset and sound has a known licence that allows shipping, and BRUTAL's attribution terms are met by default ([ADR 0001](../adr/0001-build-on-brutal.md)).

## Packages

The engine is to ship as NuGet packages under `CaelithasEngine.*`. A game references the meta-package `CaelithasEngine` for the default set, or picks packages one by one. Dependency rules and threading are in [architecture.md](architecture.md). The table says what each package is for, not what it has today: `Audio`, `Audio.OpenAL`, `Networking`, `Networking.RakNet`, `AI`, `Editor` and `XR` are still empty, and `Templates` does not exist yet.

| Package | What it gives you | Headless |
| --- | --- | --- |
| `CaelithasEngine.Core` | App host and lifecycle, schedulers and job graph, ECS world, time, events, settings, Assets and Asset Cache, Actions, saves, the Generator framework (Generator, Recipe, Seed, exact maths) | yes |
| `CaelithasEngine.Universe` | Universe Positions, Reference Frames, Zones, Rails, Galaxies, Star Systems, Orbital Bodies, Surface and Atmosphere seams | yes |
| `CaelithasEngine.Procedural` | Building blocks (noise, mesh and texture operations, Scatter) and built-in Generators for Surfaces, terrain, flora, rocks, creatures, vehicles, buildings, textures, materials, sounds and music | yes |
| `CaelithasEngine.Animation` | Skeletons, clips, blending, IK, procedural gaits for generated creatures, poses for hit tests ([animation.md](animation.md)) | yes |
| `CaelithasEngine.Physics` | Jolt per Zone, characters, Vehicles, flight model, Mounts and Seats, buoyancy, queries | yes |
| `CaelithasEngine.Networking` | Sessions, Authority, Transport seam and loopback Transport, Replication, Interest, prediction, Voice Chat routing | yes |
| `CaelithasEngine.Networking.RakNet` | RakNet Transport, LAN discovery, NAT punch-through | yes |
| `CaelithasEngine.Gameplay` | Pathfinding, Dialogue, Stats, interaction, inventory, behaviour (NPC decision making) | yes |
| `CaelithasEngine.AI` | OpenAI-compatible language model client and ComfyUI image client behind seams | yes |
| `CaelithasEngine.Platform` | Windows, displays, input devices, gamepads, microphones, clipboard, file dialogs | no |
| `CaelithasEngine.Rendering` | Vulkan renderer: render graph, GPU-driven culling, materials and Shading Presets, Detail Levels and Impostors, Surfaces, Atmosphere, Sky Objects, streaming, HDR, Views | no |
| `CaelithasEngine.Audio` | Emitters, Playbacks, buses, Room Acoustics, music director, Speech, Voice Chat playback, audio backend seam | no |
| `CaelithasEngine.Audio.OpenAL` | OpenAL Soft backend (default) | no |
| `CaelithasEngine.UI` | Dear ImGui with the engine's own HDR renderer, UI kit, Light and Dark Skins, gamepad navigation, Glyphs, on-screen keyboard | no |
| `CaelithasEngine.XR` | OpenXR session, stereo Views, tracked input | no |
| `CaelithasEngine.Editor` | In-game Editor, Debug Views, inspectors, Generator previews, gizmos, AI assist; can be trimmed out | no |
| `CaelithasEngine.Testing` | Headless test host, fake clocks, condition waits, allocation assertions, loopback Sessions with simulated latency | yes |
| `CaelithasEngine` | Meta-package: the default set for a game. It never includes `Editor`, `XR` or `AI`, which a game adds itself | no |
| `CaelithasEngine.Templates` | `dotnet new caelithas-game` and `caelithas-server` | n/a |

"Headless" means the package works in a Dedicated Server and in tests: no GPU, window, audio device or microphone.

## What a game looks like

This is a sketch of the intended feel, not a final API; parts of it, such as networking and the Editor, don't exist yet. [api-guidelines.md](api-guidelines.md) explains why it is shaped this way.

```csharp
using CaelithasEngine;

// References: CaelithasEngine (meta-package) and CaelithasEngine.Editor
var app = EngineApp.CreateBuilder(args)
    .UseGameDefaults()                       // window, renderer, audio, UI, input, physics
    .UseNetworking(net => net.UseRakNet())
    .UseEditor()                             // F1 toggles it; trimmed from shipping builds
    .Build();

app.Run<HelloPlanet>();

sealed class HelloPlanet : Game
{
    protected override void Start(GameContext game)
    {
        var universe = game.CreateUniverse(seed: 42);
        var home = universe.Home.FindBody(BodyKind.Rocky, withSurface: SurfaceKind.Terrain);

        game.Players.OnJoin(player =>
            player.Spawn(Characters.Explorer, home.SurfacePoint(latitude: 12.5, longitude: 44.1)));
    }
}
```

## Sample game

`samples/CaelithasKingdoms` is the showcase. It is to become a realistic fantasy kingdom on a planet in a generated Star System, using every engine feature, with no voxels and no terrain deformation ([sample-game.md](sample-game.md)).

## Where to go next

| You want to… | Read |
| --- | --- |
| understand packages, threads, memory, the frame and tick | [architecture.md](architecture.md) |
| write or review public API | [api-guidelines.md](api-guidelines.md) |
| know the build order | [roadmap.md](roadmap.md) |
| know why a big decision went the way it did | [docs/adr/](../adr/) |
| see the evidence behind a choice | [docs/research/](../research/) |
