# CaelithasEngine

A code-first 3D game engine in C# on [BRUTAL](https://github.com/ahwootech/BRUTAL), for games set in a universe at true scale. Walk through a dense forest, fly to the moon that hangs in the sky, and travel to any star you can see, because every star is a real, generated Star System.

> **Status: early, and growing fast.** In the sample game you can walk through a meadow and a forest, ride a horse, and visit generated planets of the home Star System. There is no multiplayer, sound, in-game Editor, AI help or VR yet, and no travel to other stars. Follow progress in [docs/design/roadmap.md](docs/design/roadmap.md).

## Highlights

These are what the engine is designed to be. Not all of it is built yet: besides what the status above names, there are no gas or voxel Surfaces, no Vehicles, and no Dialogue, Stats, saves or pathfinding.

- **Universe scale:** hierarchical coordinates from galaxy to grass blade; Orbital Bodies on Rails; every star is visitable.
- **A Surface per body:** realistic terrain, voxels or gas, as plug-in generators. Each body also has an Atmosphere.
- **Procedural first:** Generators for terrain, flora, rocks, creatures, vehicles, buildings, textures, materials, sounds and music. Each one produces Detail Levels and Impostors.
- **Massive scenes:** GPU-driven culling, batching, Impostors and streaming built in.
- **Modern rendering:** Vulkan, PBR with parallax occlusion mapping, Shading Presets (Photoreal, Anime and more), HDR and VR.
- **Multiplayer at any scale:** splitscreen, shared camera, LAN, internet, player-hosted and dedicated servers. Each player gets only what they need. RakNet by default, swappable.
- **Sound you can feel:** occlusion, computed room reverb, Speech, and positional Voice Chat that echoes in caves.
- **Game systems:** Jolt physics, flight, Vehicles and Mounts, pathfinding, Dialogue, Stats and saves.
- **Tools in the game:** an in-game Editor with Debug Views that you can switch on or off. Optional AI help from OpenAI-compatible and ComfyUI endpoints.
- **Ready for NativeAOT and trimming, and easy to learn** for people and AI agents alike.

## Repository

| Path | What |
| --- | --- |
| [docs/start-here.md](docs/start-here.md) | A tour of the code. Newcomers start here |
| [GLOSSARY.md](GLOSSARY.md) | The shared vocabulary. Look a term up; no need to read it whole |
| [docs/](docs/README.md) | Design docs, decisions (ADRs) and research |
| `src/` | Engine packages (`CaelithasEngine.*`) |
| `samples/CaelithasKingdoms/` | The showcase game ([design](docs/design/sample-game.md)) |
| `tests/` | Tests, including the package layering rules |

## Build

Requires the .NET 11 SDK (see `global.json`), on Windows x64 or Linux x64.

```bash
dotnet build
dotnet test -c Release --project tests/CaelithasEngine.Core.Tests
```

Run the tests your change can affect; CI runs the rest ([what to run locally](docs/design/running-tests.md#what-to-run-locally)).

## Licence

CaelithasEngine is [MIT](LICENSE). It is built on BRUTAL, whose [licence](https://github.com/ahwootech/BRUTAL/blob/main/LICENSE.txt) adds duties for every product built with it: credit BRUTAL, show the BRUTAL logo before gameplay, and ship BRUTAL's `NOTICE.txt`. The engine is designed to do all three for your game by default ([ADR 0001](docs/adr/0001-build-on-brutal.md)).
