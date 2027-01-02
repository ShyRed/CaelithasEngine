# Start here

Status: a tour of the code for whoever is new to it · Read it after [AGENTS.md](../AGENTS.md), which has the rules. Update it when something named here moves.

## What stands

The engine makes a game's content from numbers. Built are the app host, universe coordinates and Star Systems, planets generated while the game runs (climate, rivers, lakes, ice), forests, grass, weather, buildings, animals and people, a Vulkan renderer, physics for walking and riding, and a UI kit. The sample game CaelithasKingdoms shows them.

**Empty so far:** `AI`, `Audio`, `Audio.OpenAL`, `Editor`, `Networking`, `Networking.RakNet`, `XR`. So there is no sound, multiplayer or Editor, whatever their docs describe. `CaelithasEngine` is the meta-package, without code on purpose.

## The packages

All names start with `CaelithasEngine.` Who may use whom: [architecture.md](design/architecture.md#package-layers).

| Package | For | Open first | Doc |
| --- | --- | --- | --- |
| `Core` | App host, Assets, running Generators, exact maths, input | [Client](../src/CaelithasEngine.Core/Hosting/Client.cs), [Authority](../src/CaelithasEngine.Core/Hosting/Authority.cs), [Generator](../src/CaelithasEngine.Core/Generation/Generator.cs) | [app-host](design/app-host.md) |
| `Universe` | Positions, orbits, stars, the seam for any ground | [ISurface](../src/CaelithasEngine.Universe/Surfaces/ISurface.cs), [ReferenceFrames](../src/CaelithasEngine.Universe/ReferenceFrames.cs) | [universe](design/universe.md) |
| `Physics` | Jolt: ground, walkers, mounts | [PhysicsScene](../src/CaelithasEngine.Physics/PhysicsScene.cs), [Character](../src/CaelithasEngine.Physics/Character.cs) | [physics](design/physics.md) |
| `Procedural` | All content Generators, a folder each | [BodyRecipe](../src/CaelithasEngine.Procedural/Bodies/BodyRecipe.cs), [MeshBundle](../src/CaelithasEngine.Procedural/Meshes/MeshBundle.cs) | [procedural](design/procedural.md) |
| `Animation` | Gaits, clips, seats, swinging cloth and hair | [GaitDriver](../src/CaelithasEngine.Animation/GaitDriver.cs), `Pose` beside it | [animation](design/animation.md) |
| `Gameplay` | Only steering and herds so far | [Steering](../src/CaelithasEngine.Gameplay/Movement/Steering.cs), `Herd` beside it | [herds](design/herds.md) |
| `Platform` | Windows and devices, by SDL3 | [IPlatform](../src/CaelithasEngine.Platform/IPlatform.cs) | [platform](design/platform.md) |
| `Rendering` | Everything on the GPU; `Rendering.Fsr` is an upscaler plug-in | [Renderer](../src/CaelithasEngine.Rendering/Renderer.cs), [ViewPass](../src/CaelithasEngine.Rendering/Views/ViewPass.cs), [TerrainDraw](../src/CaelithasEngine.Rendering/Terrain/TerrainDraw.cs) | [index](design/index-rendering.md) |
| `UI` | Screens and controls, by ImGui | [Ui](../src/CaelithasEngine.UI/Ui.cs), `IScreen` beside it | [ui-kit](design/ui-kit.md) |
| `Testing` | Apps without a window, golden hashes | [TestHost](../src/CaelithasEngine.Testing/TestHost.cs), [GoldenTest](../src/CaelithasEngine.Testing/GoldenTest.cs) | [testing](design/testing-and-ci.md) |
| `Generators` | **Not content:** Roslyn analyzers and source generators | `HotPathAllocationAnalyzer` | [analyzers](analyzers/) |

## How it fits together

**A Frame** (one pass of the client, on the main thread). [KingdomsGame](../samples/CaelithasKingdoms/CaelithasKingdoms.Game/KingdomsGame.cs) adds Features, a package's switch each. `EngineApp.Run` loops `Client.RunFrameCore`: Scripted Run steps, input, finished Asset loads, then each `IFrameSystem` in the order it was added. The renderer's comes after the game's and calls `Renderer.RenderFrame`, which prepares the passes, takes a swapchain image, records uploads and runs the plan compiled from the [RenderGraph](../src/CaelithasEngine.Rendering/Graph/RenderGraph.cs). The separate Extract that some docs name isn't built: the game sets cameras, meshes and lights on the `Renderer` directly.

**A Tick** (one step of the simulation, 30 a second by default). The **Authority** has the last word on game state: it owns the ECS World and a thread, and runs each `ITickSystem`. In the sample [WalkerSystem](../samples/CaelithasKingdoms/CaelithasKingdoms/WalkerSystem.cs) moves creatures and writes rows into [Snapshots](../src/CaelithasEngine.Core/Hosting/Snapshots.cs). In a Frame [WalkerDraw](../samples/CaelithasKingdoms/CaelithasKingdoms.Game/WalkerDraw.cs) reads them two Ticks late, and a `GaitDriver` makes poses of them. The player's body, its physics and the time of day live on the main thread, not in the Tick.

**A generated planet.** A `BodyRecipe` (Seed and parameters) goes to [BodyList](../src/CaelithasEngine.Procedural/Bodies/BodyList.cs)`.Add`. [BodyBakes](../src/CaelithasEngine.Procedural/Bodies/BodyBakes.cs) runs the **Bake**, the stages in its `DefaultStages`, into a coarse map of the whole body. [BodyRegions](../src/CaelithasEngine.Procedural/Bodies/BodyRegions.cs) refines it where somebody goes; the result, `BodyGround`, is the exact ground that physics stands on. [BodyDrawing](../src/CaelithasEngine.Rendering/Bodies/BodyDrawing.cs) hands the ground to the terrain. [TerrainStreamer](../src/CaelithasEngine.Rendering/Terrain/TerrainStreamer.cs) picks **Nodes** (squares of the body's quadtree), has a **Surface Chunk** (one Node's points) built for each and puts it into the `TilePool`, from which `TerrainDraw` draws.

**A generated Asset.** A `Generator` turns a **Recipe** into output and reads nothing else. A [GenerationScheduler](../src/CaelithasEngine.Core/Generation/GenerationScheduler.cs) finds the output in the **Asset Cache** (on disk, by the hash of Recipe and version) or runs the Generator on `game.Generation`, the one pool for all generated content. `Integrate()` hands it to the main thread, where `Renderer.CreateMesh` or `CreateMaterial` queues the upload. [ForestAssets](../samples/CaelithasKingdoms/CaelithasKingdoms.Game/ForestAssets.cs) shows all of it.

**A shader change.** The `.slang` files in [shaders](../src/CaelithasEngine.Rendering/assets/engine/shaders/) are embedded in the package, so build after an edit. The game compiles them at its start and caches the result by content. A pass names its file and entry points in a `ShaderRequest`, such as `ViewPass.CullShader`; a new one also joins the list in `Renderer`'s constructor. A struct shared with C# has a twin there, such as `TerrainLook`: change both.

## The sample game

Rules and Recipes are in [CaelithasKingdoms](../samples/CaelithasKingdoms/CaelithasKingdoms/), all that draws in [CaelithasKingdoms.Game](../samples/CaelithasKingdoms/CaelithasKingdoms.Game/). There a type's file has its name:

- **Start and scene:** `KingdomsGame.Build`, then [DawnScene](../samples/CaelithasKingdoms/CaelithasKingdoms.Game/DawnScene.cs), which owns everything in play. Begin at its `Frame`; search the rest, it is long.
- **Planets:** [Planets](../samples/CaelithasKingdoms/CaelithasKingdoms.Game/Planets.cs) lists the menu's. **The home is not one of them:** it is a simpler `TerrainSurface` from `DawnWorld`, in the rules, and it alone has the forest and the grass.
- **Player:** `PlayerBody` collides, `PlayerFigure` is what one sees from behind.
- **Graphics Quality** (Low to Ultra): `QualityLevel` in `GraphicsSettings.cs`.
- **Scripted Run steps:** [DawnFeature](../samples/CaelithasKingdoms/CaelithasKingdoms.Game/DawnFeature.cs) adds the sample's.

**A run with any `--` flag is barer than the game:** no creatures, tower or player's body, unless it asks with `--walkers 3`, `--hinds 8`, `--horses 1`, `--structures` or `--on-foot`.

## See what you changed

- **A Generator:** the Preview draws it to a picture or a `.glb`, without the game or a GPU. `--list` names those it knows.
- **A look, a shader, a scene:** a Scripted Run with `--screenshot`, or `--record` for movement.
- **What a Frame costs:** the same run with `--measure 20:artifacts/edge.json` (seconds, file) in place of the screenshot.
- **What a piece of CPU code costs:** the Bench, against another commit.
- **A source Asset** in `samples/*/assets`: Cook packs them. The sample needs its Pack before its first run.

On a computer with a queue (`CLAUDE.local.md` of the main checkout) each of these goes through it. The home's stops are `edge`, `meadow`, `interior`, `close`, `coast` and `orbit`.

```bash
dotnet run -c Release --project tools/CaelithasEngine.Preview -- rock --recipe samples/CaelithasKingdoms/preview/rocks/boulder.json --seed 5 --out artifacts/boulder.png
# the Pack, after git lfs pull
dotnet run -c Release --project tools/CaelithasEngine.Cook -- samples/CaelithasKingdoms/assets --out artifacts/packs/caelithaskingdoms.cpack
# the forest's edge; for a planet put --world ice-world --go --stop land in place of --stop edge
dotnet run -c Release --project samples/CaelithasKingdoms/CaelithasKingdoms.Game -- --expect-focus Play --press Key/Enter --stop edge --settle --screenshot artifacts/edge.png --quit --timeout 600
dotnet run -c Release --project tools/CaelithasEngine.Bench -- --filter Surface.BuildChunk --compare main
```

## Where do I look for ...

Types without a link are linked above, or lie beside one that is.

| Task | Files | Doc |
| --- | --- | --- |
| Add a Generator | Follow [RockGenerator](../src/CaelithasEngine.Procedural/Rocks/RockGenerator.cs) and its tests; register it in [PreviewCatalog](../tools/CaelithasEngine.Preview/PreviewCatalog.cs) | [generator-contract](design/generator-contract.md) |
| A tree, bush or flower | [TreeRecipe](../src/CaelithasEngine.Procedural/Trees/TreeRecipe.cs) and its folder. Into the sample's forest: a layer at the end of `ForestRecipe`, then by hand what goes by a layer's number or name in `Forest`, `ForestAssets`, `PlayerBody` and `WalkerGround` | [flora-generators](design/flora-generators.md) |
| A terrain material | [GroundMaterials](../src/CaelithasEngine.Procedural/Textures/GroundMaterials.cs) makes textures, `DawnScene.GroundOf` picks the home's, `terrain.slang` draws | [terrain-materials](design/terrain-materials.md) |
| Add a planet | `Planets.Examples` | [body-recipes](design/body-recipes.md) |
| Add a Surface Class (what covers the ground at a place) | Where: [SurfaceClasses](../src/CaelithasEngine.Procedural/Bodies/SurfaceClasses.cs), or a planet's own table. Look: [WorldGrounds](../samples/CaelithasKingdoms/CaelithasKingdoms.Game/WorldGrounds.cs) | [body-surface-classes](design/body-surface-classes.md) |
| Change grass | What grows: [ForestRecipe](../samples/CaelithasKingdoms/CaelithasKingdoms/ForestRecipe.cs)`.GrassField`. How: [GrassDraw](../src/CaelithasEngine.Rendering/Views/GrassDraw.cs), `grass.slang` | [grass-blades](design/grass-blades.md) |
| The sky | [AtmospherePass](../src/CaelithasEngine.Rendering/Atmospheres/AtmospherePass.cs) and its partial files, `DawnScene.UpdateSky` | [atmosphere-and-sky](design/atmosphere-and-sky.md) |
| A Creature | Body: [AnimalPlan](../src/CaelithasEngine.Procedural/Creatures/AnimalPlan.cs). Walk: `GaitDriver`. Where it goes: `WalkerSystem` | [creatures](design/creatures.md) |
| Physics of ground | [GroundColliders](../src/CaelithasEngine.Physics/GroundColliders.cs), `GroundFriction` beside it | [characters](design/characters.md) |
| A setting | `RenderingSettings` in [RenderingFeature](../src/CaelithasEngine.Rendering/RenderingFeature.cs); the sample's `QualityLevel` and `SettingsScreen` | [app-host](design/app-host.md#settings) |
| A Scripted Run step | `AddStep` in a Feature's `Start`; Core's own are in [ScriptedRun](../src/CaelithasEngine.Core/Hosting/ScriptedRun.cs) | [scripted-runs](design/scripted-runs.md) |
| A CI failure | [ci.yml](../.github/workflows/ci.yml); a red `ci-gate` only repeats another job's failure | [ci-pipeline](design/ci-pipeline.md) |
| A golden that moved | A hash in `GoldenTest.Check`, a picture in [Goldens](../tests/CaelithasEngine.Rendering.Tests/Goldens/), or a Preview's in `samples/CaelithasKingdoms/preview` | [generator-contract](design/generator-contract.md#checking-generator-output), [gpu-tests](design/gpu-tests.md#capturing-goldens) |
| A hitch, a slow Frame, a crash | `--measure-frames` before `--measure` writes every Frame's times; a crash leaves a report | [sample-measuring](design/sample-measuring.md), [run-logs](design/run-logs.md) |

## Reading these docs cheaply

- **Index:** [docs/README.md](README.md) has a line for each doc. Read the one for your area.
- **Status lines** at the top of a doc say what is built. They can lag behind, and so can any sentence about it: **the code decides.** For why something is as it is, the doc and its [ADR](adr/) count.
- **[Plans and results](plans/README.md)** are history. Open one only when a design doc sends you there.
