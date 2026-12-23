# Worlds sessions: spike, sea and Body Map

Status: **proposed**, none started · Session briefs W0 to W2c of the [Worlds phase](worlds.md). Rules every session follows: [worlds-order.md](worlds-order.md#how-sessions-run). **Laptop:** M measures under a hold, C takes the GPU briefly, B needs a hold for CPU timings only, – needs none.

## W0. Spike: what a Bake costs

- **Question:** how long does each stage of a Bake take on the laptop's CPU, how many erosion steps does the drainage layout need, and does that layout look like rivers from orbit? The research spans about 30 s to two hours ([erosion-and-hydrology.md](../research/erosion-and-hydrology.md) section 10), and nothing is measured on our code.
- **What:** throwaway code in `spikes/w-bake-cost/`, in double with `DetMath`'s arithmetic only, on `CubeSphere`:
  - time per cell for Voronoi plates with noise, Priority-Flood with a total order, routing and accumulation, one implicit stream-power step, and the moisture sweep on 256²;
  - each at 256², 512² and 1024² a face. A step's cost is uniform, so a few steps at 1024² are measured and multiplied, never an hour-long run;
  - steps until the layout settles: the share of cells whose flow direction still changes, at 10, 25, 50, 100 and 200 steps and at two step sizes. This runs at 256² and 512², and at 1024² only as far as a 30-minute hold allows; the result says how the count grows with size and that 1024² is extrapolated;
  - how many land cells would hold a river of at least 10, 30 and 100 m, which sets the River Network's memory;
  - the levers, in this order: fewer, larger steps; eroding at 256² first and refining at 1024²; solving separate catchments in parallel, which should give the same bits since a cell depends only on its receiver [A];
  - pictures at the pixel size of the `orbit` view, with rivers at true width, `7.2 √Q` metres, and widened to one pixel, for decision D4.
- **Not timed:** the vector River Network, lake levels and Biomes. The research puts rivers and lakes at about 1 s and a table lookup at milliseconds; W5b, W5c and W7a time their own.
- **Writes:** the result per stage in [planet-bake.md](../design/planet-bake.md#bake-timing-and-tiers), with map size, step count and step size chosen, and the gate's verdict. It also corrects the doc's "Climate costs about 1 ms", which leaves out the moisture sweep ([planet-climate.md](../research/planet-climate.md) section 7).
- **Gate (D1):** in the [budget table](worlds.md#budgets). Above 5 min with every lever, the phase stops here and the maintainer chooses from the [descope order](worlds-risks.md#descope-order).
- **Done when:** the table has a number for every stage listed above and every size it ran at, taken twice under a hold with the spread; the verdict is written; the spike's folder is deleted in the same pull request once its answer is in the doc.
- **Depends on:** nothing · **Laptop:** B · **Days:** 2.

## W1. Liquid and the sea

This lane needs no Bake. It gives the phase something to see while the Bake is built.

### W1a. The liquid seam

- **Goal:** `ISurface` answers "is there liquid here, how high does it stand, and what is it". One answer serves drawing now, and buoyancy and audio later ([water.md](../design/water.md)).
- **Scope:** `Universe/Surfaces` (`ISurface`, a liquid sample with level, `LiquidKind` and flow; the default is "none", so other Surfaces stay as they are), `Procedural/Terrain` (`TerrainRecipe` gains a sea level, 0 by default; `Estimate`'s water share reads it). Docs: `water.md`, `universe.md`, `terrain.md`.
- **Research first:** whether the query takes a direction or a Node with a buffer. Drawing wants a whole Node's levels at once and gameplay wants one point; both must give equal bits.
- **Done when:** a game can ask for the sea's level at any direction and through a whole Node without allocating; `LiquidKind.Water` carries density, viscosity, refractive index, absorption and freezing point; Recipes that don't name a sea level keep their golden hashes, Version and cache keys, so the Recipe writes the new field only when it is set. The shaders' fixed heights (sea floor below 0, shore) stay tied to a level of 0 until W7b, and the slice says so in `terrain.md`.
- **Tests:** the shoreline property (liquid shows exactly where the level is above the height); the Node answer equals the point answer to the bit; the golden terrain rows gain the liquid.
- **Depends on:** nothing · **Laptop:** – · **Days:** 2.

### W1b. The sea, drawn

- **Goal:** the sample's sea is water, from the beach to the horizon, on today's terrain.
- **Scope:** `Rendering`: a water draw that follows the terrain's Nodes and morph, in the depth pre-pass with normals and motion, opaque; Fresnel with the sky's light, sun glitter, colour by the depth of water over the known sea floor, a soft edge and foam line at the shore, scrolling normals that ignore wind strength. Both Shading Presets. Sample: `--stop coast`, found from the start by a headless search. Docs: `water.md`, `rendering-scene.md`.
- **Research first:** a Reference Set of coasts and calm sea, with measured numbers (albedo by angle, colour by depth); how terrain renderers draw a level from the same grid without the shore flickering between Detail Levels.
- **Done when:** the maintainer approves `coast` near and at the horizon; the water passes cost at most 1.0 ms p95 at `coast` on the laptop at High, 67% to 1080p; a View with no water pays under 0.05 ms [A]; a walk into the sea keeps the eye above the water, as `GroundCamera` follows the ground today and would put it under an opaque surface; the shoreline moves less than a pixel as Nodes morph in a clip.
- **Tests:** a Gpu test on fixture terrain that the drawn shoreline follows the liquid crossing; the still-Frame allocation assertion; the motion check of N1c extended to water.
- **Goldens:** one new `water-*` pair, both presets; existing terrain goldens that show ground below 0 change on purpose.
- **Depends on:** W1a · **Laptop:** M · **Days:** 4.

### W1c. The home body from orbit

- **Goal:** a stop above the body at which later slices are judged. `GroundCamera` can already fly by its eye height, but nobody has looked at the result as a picture.
- **Scope:** sample: `--stop orbit`, 400 km up, looking down at the coast with the limb out of the picture (its haze is an M9 row), and a descent for clips. `Rendering`: only what blocks the view: cumulus fading out with height, the ground's far colours, water without glitter noise. Anything larger becomes a follow-up. Docs: `sample-game.md`, `terrain-rendering.md`.
- **Research first:** a Reference Set of coasts and rivers from orbit from NASA's collections, under the [rules](../research/README.md#reference-sets).
- **Done when:** the maintainer accepts the view as a base for judging rivers and Biomes; its GPU Frame at `orbit` is recorded; a 20 s descent to `coast` shows no holes and no jump of the coast.
- **Tests:** the stop is reached and settles, as one more row of the existing camera-stop test (`LocalGpu`).
- **Depends on:** W1b · **Laptop:** M · **Days:** 3.

## W2. The Bake's frame

### W2a. The Body Map

- **Goal:** the grid every stage writes and every Surface Chunk reads.
- **Scope:** `Procedural`, a new `Bodies` folder: layers over 6 faces at a chosen size; the neighbour table across face edges and the eight corners, built once; a smooth read at any direction with its gradient; a pyramid of lowest and highest values for `Bounds`; bytes for the Asset Cache. Docs: `planet-bake.md` (real memory per layer; the 37 MB cover height and network only).
- **Research first:** a read that is smooth across face edges and still a function of the direction alone. The face must follow from the direction by one fixed rule, or two Nodes would see different bits at a shared point and break [ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md).
- **Done when:** W0's sizes work; a read is continuous in value and gradient across edges and corners within a stated bound; the pyramid contains every read; the write and read round trip is exact.
- **Tests:** those four as properties over random directions, edges and corners oversampled; a golden hash on both OSes; reads allocate nothing.
- **Depends on:** W0 · **Laptop:** – · **Days:** 3.

### W2b. The Bake in stages on the Generation pool

- **Goal:** a Bake that runs beside a playing game: started, paused while the Authority is behind, cancelled and resumed at the last finished stage.
- **Scope:** `Core/Generation` (a chain of stages, each with its own key, Version and cache entry; pause points inside a long stage), `Procedural/Bodies` (the first stage: height, from today's continent noise), Bench. Docs: `planet-bake.md`, `generator-contract.md`, `progressive-content-kinds.md` (the Bake's row).
- **Prerequisite:** [#291](https://github.com/ShyRed/CaelithasEngine/issues/291), since a Bake is the longest run the pool will ever hold.
- **Keys:** a stage's key includes the full key of the stage before it. A Recipe nested in another does not carry the inner Generator's Version, so without this a changed early stage would leave stale later ones in the cache.
- **Decide first:** each stage a Generator that reads the one before, or one Generator with stages. The first fits the contract, the second changes it and then needs an ADR (open decision O1 in [worlds-order.md](worlds-order.md#open-design-decisions)).
- **Research first:** how a stage runs parallel parts without holding every pool thread, if W0 found that it needs them.
- **Done when:** a second launch reads the Bake from the Asset Cache and runs no stage; a cancelled Bake resumes after its last finished stage; changing a late stage reuses the early ones, and a Version bump in an early stage remakes every later one; no run goes more than 2 s without a pause point on the laptop; Surface Chunks keep their kept threads while a Bake runs.
- **Tests:** those behaviours with a fake stage and fake time, in the existing scheduler test class.
- **Depends on:** W2a · **Laptop:** B · **Days:** 4.

### W2c. The baked Surface

- **Goal:** `TerrainSurface` stands on a Body Map: the map gives the large shape, noise finer than about two cells gives the rest, stronger where the map is steep.
- **Scope:** `Procedural/Terrain` (the Recipe names a Bake or none; `Sample`, `Build`, `Bounds`, `LevelError`, `Estimate`), readiness (no Nodes until the Bake is done), a sample run option that opens the baked body in place of today's. Docs: `terrain.md`, `terrain-detail.md`, `planet-bake.md`.
- **Prerequisite:** [#281](https://github.com/ShyRed/CaelithasEngine/issues/281), or a flaky terrain-streaming test hides real failures here.
- **Research first:** the Level Error of an interpolated map; what amplitude the noise needs at the joint so neither a smooth nor a doubled band shows.
- **Done when:** Recipes without a Bake keep their golden hashes and cache keys; the baked body draws at `orbit` and on the ground without cracks; `Bounds` hold every sample; Node counts at the start and `orbit` are recorded against the unbaked body; chunk cost meets the [budget](worlds.md#budgets).
- **Tests:** the existing Surface properties (samples inside `Bounds`, triangles inside `LevelError`, normals against slopes, no allocation) gain a baked Recipe as a row; one golden at 64² a face.
- **Depends on:** W1a, W2b · **Laptop:** B, C · **Days:** 4.
