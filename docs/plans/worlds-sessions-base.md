# Worlds sessions: spikes and sea

Status: **proposed**, W0a, W0b, W1a, W1b and W1c done · Session briefs W0a to W1c of the [Worlds phase](worlds.md). Rules every session follows: [worlds-order.md](worlds-order.md#how-sessions-run). **Laptop:** M measures under a hold, C takes the GPU briefly, B needs a hold for CPU timings only, – needs none.

## W0. Two spikes and a gate

The engine must generate any body while the game runs ([planet-runtime.md](../design/planet-runtime.md)). When this was planned nothing on that path was measured: the research spans about 30 s to two hours for one whole-body map ([erosion-and-hydrology.md](../research/erosion-and-hydrology.md) section 10). So two spikes ask first how fast the coarse map is, then whether fine ground can be made one region at a time.

Both are throwaway code in `spikes/w-bake-cost/`, in double with `DetMath`'s arithmetic only, on `CubeSphere`. Runs are cut to fit 30-minute holds and taken twice, with the spread. W0b deleted the folder; commit 3dda4ee is the last that has it.

### W0a. What a Bake costs with play's threads

**Done:** on 4 threads 3.10 s at worst and smooth while the rest of the pool is idle, 4.90 s and not smooth while it is busy; x86-64-v3 gains nothing ([results](worlds-results-bake.md)).

- **Question:** can a coarse map of a whole body be ready in 5 s while someone plays?
- **What:**
  - time per stage for plates with noise, Priority-Flood with a total order, routing and accumulation, one implicit erosion step, and the moisture sweep, at 64² and 256² a face;
  - each at 1, 4 and 8 threads with below-normal priority while a synthetic load keeps the other threads busy as play does, and once with all cores, the menu's case;
  - steps until the layout settles: the share of cells whose flow still changes after 10, 25, 50, 100 and 200 steps, at two step sizes, and when 256² starts from the 64² result;
  - separate catchments in parallel: the speed-up, and whether the bits stay equal, as they should since a cell depends only on its receiver [A];
  - a few steps at 1024², multiplied and marked as extrapolated: what a whole fine map would take. **This is the time to a full Bake.** Nobody waits for it, but the fallback and the optional cooking need the number;
  - how many cells would hold a river of at least 10, 30 and 100 m, which sets the River Network's memory;
  - every stage at 256² on 8 threads once more, as NativeAOT with .NET's default instructions and for x86-64-v3 (AVX2), with the time and whether the bits are equal. A gain of 10% or more reopens the [minimum processor](../adr/0009-aot-and-trimming-first.md#the-minimum-processor-2026-12-23).
- **Not timed:** the vector River Network, lake levels and Biomes. The research puts the first two at about 1 s for a whole fine map; their slices time their own.
- **Writes:** the numbers in [planet-bake.md](../design/planet-bake.md#bake-timing-and-tiers) and [planet-runtime.md](../design/planet-runtime.md#many-bodies), with step count and step size chosen. It checks the Climate time too: the doc's old "about 1 ms" left out the moisture sweep ([planet-climate.md](../research/planet-climate.md) section 7), and corrects `climate-and-weather.md`.
- **Done when:** every stage above has a number at every size and thread count it ran at, the 5 s bar has a verdict, and so has x86-64-v3.
- **Depends on:** nothing · **Laptop:** B · **Days:** 2.

### W0b. Can a region be baked alone

- **Question:** can the ground around a landing place be made fine from the coarse map alone, always with the same result, and without visible edges?
- **What:**
  - regions as squares, and regions that follow the coarse map's watersheds;
  - the four [rules for an edge](../design/planet-runtime.md#rules-for-an-edge), each tried and either kept or replaced by one that works;
  - edge values (water in and out, level, height) from the coarse map only;
  - the same bits for nine regions in several orders, on 1 and on 4 threads;
  - time per region with any margin, at cells of about 10 km and about 5 km;
  - pictures of edges, on the ground and at the pixel size of the `orbit` view: slope across an edge, lakes and valleys cut by one, how far coarse and fine ground differ, and how far a large river's coarse and fine courses lie apart;
  - rivers in those pictures at true width, `7.2 √Q` metres, and widened to one pixel, for D4;
  - how early a landing must be asked for, at the speeds of a walk, a glider and low orbit.
- **It says honestly what fails.** Known before it starts: a region cannot equal a fine map of the whole body, because a river depends on all land upstream. The question is whether "coarse map decides, region refines" looks and behaves well enough.
- **Writes:** the shape and size of a region and the rules for its edge in `planet-runtime.md`, and the draft of the ADR for the tiers.
- **Done when:** erosion of one region has a time against its 4 s; the order test is equal to the bit; height and slope agree across every edge tried; the maintainer has seen the edge pictures and says yes or no.
- **Depends on:** W0a · **Laptop:** B · **Look:** OK · **Days:** 4.
- **Result:** yes, with neighbours mixed where they meet; four limits missed, each with an issue ([worlds-results-regions.md](worlds-results-regions.md)). The maintainer accepted it on 2026-12-24.

### The gate

| Result | What follows |
| --- | --- |
| Coarse map within 5 s, regions fast and clean | The plan as it stands |
| Coarse map too slow | Risk 1's levers: fewer steps, then 128² a face |
| Regions fail, a whole fine map fits in 15 s with play's threads. Unlikely: W0a measured 25 s on four threads for 100 steps with 70% sea, more without a sea | W2a, W2d and W5c are rewritten for one fine map per body; memory per body grows, so W2g comes sooner |
| Regions fail, and the fine map is too slow as well: the realistic fallback | The coarse map alone: large rivers, noise for the rest. W2d, W2e and W5c are dropped, W5d to W5f shrink |

"Cook it instead" is not among them. In every row any body can be generated during play.

## W1. Liquid and the sea

This lane needs no Bake. It gives the phase something to see while the Bake is built.

### W1a. The liquid seam

- **Goal:** `ISurface` answers "is there liquid here, how high does it stand, and what is it". One answer serves drawing now, and buoyancy and audio later ([water.md](../design/water.md)).
- **Scope:** `Universe/Surfaces` (`ISurface`, a liquid sample with level, `LiquidKind` and flow; the default is "none", so other Surfaces stay as they are), `Procedural/Terrain` (`TerrainRecipe` gains a sea level, 0 by default; `Estimate`'s water share reads it). Docs: `water.md`, `universe.md`, `terrain.md`.
- **Research first:** whether the query takes a direction or a Node with a buffer. Drawing wants a whole Node's levels at once and gameplay wants one point; both must give equal bits.
- **Done when:** a game can ask for the sea's level at any direction and through a whole Node without allocating; `LiquidKind.Water` carries density, viscosity, refractive index, absorption and freezing point; Recipes that don't name a sea level keep their golden hashes, Version and cache keys, so the Recipe writes the new field only when it is set. The shaders' fixed heights (sea floor below 0, shore) stay tied to a level of 0 until W7b, and the slice says so in `terrain.md`.
- **Tests:** the shoreline property (liquid shows exactly where the level is above the height); the Node answer equals the point answer to the bit; the golden terrain rows gain the liquid.
- **Depends on:** nothing · **Laptop:** – · **Days:** 2.
- **Result:** both queries, `SampleLiquid` and `BuildLiquid`; the Node's answer is the point's at every sample ([water.md](../design/water.md#the-liquid-seam)). `TerrainRecipe` gained the liquid beside the sea level, so a game brings its own or none.

### W1b. The sea, drawn

- **Goal:** the sample's sea is water, from the beach to the horizon, on today's terrain.
- **Scope:** `Rendering`: a water draw that follows the terrain's Nodes and morph, in the depth pre-pass with normals and motion, opaque; Fresnel with the sky's light, sun glitter, colour by the depth of water over the known sea floor, a soft edge and foam line at the shore, scrolling normals that ignore wind strength. Both Shading Presets. Sample: `--stop coast`, found from the start by a headless search. Docs: `water.md`, `rendering-scene.md`.
- **Research first:** a Reference Set of coasts and calm sea, with measured numbers (albedo by angle, colour by depth); how terrain renderers draw a level from the same grid without the shore flickering between Detail Levels.
- **Done when:** the maintainer approves `coast` near and at the horizon; the water passes cost at most 1.0 ms p95 at `coast` on the laptop at High, 67% to 1080p; a View with no water pays under 0.05 ms [A]; a walk into the sea keeps the eye above the water, as `GroundCamera` follows the ground today and would put it under an opaque surface; the shoreline moves less than a pixel as Nodes morph in a clip.
- **Tests:** a Gpu test on fixture terrain that the drawn shoreline follows the liquid crossing; the still-Frame allocation assertion; the motion check of N1c extended to water.
- **Goldens:** one new `water-*` pair, both presets; existing terrain goldens that show ground below 0 change on purpose.
- **Depends on:** W1a · **Laptop:** M · **Days:** 4.
- **Result:** the sea on the terrain's own Nodes, in both Shading Presets: [worlds-results-water.md](worlds-results-water.md#w1b-the-sea-drawn).

### W1c. The home body from orbit

- **Goal:** a stop above the body at which later slices are judged. `GroundCamera` can already fly by its eye height, but nobody has looked at the result as a picture.
- **Scope:** sample: `--stop orbit`, 400 km up, looking down at the coast with the limb out of the picture (its haze is an M9 row), and a descent for clips. `Rendering`: only what blocks the view: cumulus fading out with height, the ground's far colours, water without glitter noise. Anything larger becomes a follow-up. Docs: `sample-game.md`, `terrain-rendering.md`.
- **Research first:** a Reference Set of coasts and rivers from orbit from NASA's collections, under the [rules](../research/README.md#reference-sets).
- **Done when:** the maintainer accepts the view as a base for judging rivers and Biomes; its GPU Frame at `orbit` is recorded; a 20 s descent to `coast` shows no holes and no jump of the coast.
- **Tests:** the stop is reached and settles, as one more row of the existing camera-stop test (`LocalGpu`).
- **Depends on:** W1b · **Laptop:** M · **Days:** 3.
