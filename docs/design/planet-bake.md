# Planet Bake and Landforms

Status: designed; built are the [Body Map](#body-map) (W2a), [how stages run](#how-the-stages-run) (W2b), [plates](planet-plates.md) (W3a), [temperature and seasons](climate-and-weather.md#temperature-and-seasons) (W4a), [rain](climate-and-weather.md#wind-and-rain) (W4b), [routing with lakes](planet-drainage.md) (W5a), [volcano chains and old ranges](body-landforms.md#volcanoes) (W3b), [young ranges](body-ranges.md) (W5h), [craters](body-craters.md) (W3c), [erosion](planet-drainage.md) (W5b, W5c), [rivers](river-network.md) (W5d), [lakes](lakes.md) (W5g) and [Surface Classes](body-surface-classes.md) (W7a). The Worlds phase builds the rest ([roadmap.md](roadmap.md)) · Package: `CaelithasEngine.Procedural` (headless, so a Dedicated Server runs it)

**A body is generated from its Recipe while the game runs.** That is the main path, and any Seed must work on it. Cooking one before the game ships is an optional shortcut, and nothing may depend on it. Waits, tiers, many bodies and body types: [planet-runtime.md](planet-runtime.md).

How a rocky body gets its continents, mountains, craters, rivers, lakes and Biomes. It extends [terrain.md](terrain.md). Climate, Weather and wind are in [climate-and-weather.md](climate-and-weather.md). Water drawing and waves are in [water.md](water.md). The output is Gameplay Output ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)): equal on every machine, to the bit.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Scope | Earthlike bodies first, from any Seed and done properly. Data shapes are general (Surface Class table, `LiquidKind`, Weather Kinds). Alien presets come later, each with its own Reference Set | A bad Earth teaches nothing about Mars |
| Two kinds of work | A **Stamp** is smaller than a Body Map cell and is pure per Node, with no Bake. The **Bake** runs when a body is approached, in tiers, and is cached | Small things need no map; big things need drainage to see them ([planet-landforms.md](../research/planet-landforms.md) section 10) |
| Order | Plates and large Stamps, then temperatures, erosion, rain, drainage, then Biomes | Rain follows the slopes erosion leaves; what erosion needs of it, it works out coarsely by itself. Biomes need temperature from Climate, not from latitude |
| No thermal erosion | Dropped on the Body Map | A cell is about 10 km, so talus relaxation changes nothing visible ([erosion-and-hydrology.md](../research/erosion-and-hydrology.md) section 1) |
| Body Map | A coarse map of the whole body at 256² per face, then finer **Bake Regions** (about 1024² density) where someone goes, mixed where they meet. *Decided in [ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md). The first design had one global 1024² map* | A global fine map costs a long wait and far too much memory for hundreds of bodies |
| Rivers | A vector River Network on top of the map, read through one pure `RiverField` | Rivers narrower than a cell cannot live in the map |
| Landform split | Craters in the map above about 40 to 60 km on an Earth-size body (about 15 km on the Moon); Stamps below. Relief of 5 m or more is Gameplay Output | A cell cannot hold what it cannot sample |
| Starting points | "X-like", from measured parameters. No real-world maps ship ([ADR 0013](../adr/0013-no-real-star-catalog-in-the-repository.md) is the same stance) | Licences, and a Recipe stays small |
| Authoring | Per-layer seeds; masks and splines; pinned Landforms; what a Recipe sets wins ([body-recipes.md](body-recipes.md)) | Changing one input must not re-roll the planet ([planet-authoring.md](../research/planet-authoring.md)) |

## The pipeline

```mermaid
flowchart LR
    R[Recipe and Seed] --> P[Plates and large Stamps]
    P --> C[Temperatures]
    C --> E[Erosion]
    E --> W[Rain]
    W --> D[Drainage]
    D --> B[Biomes and Surface Classes]
    D --> N[River Network and lakes]
    B --> M[(Body Map in the Asset Cache)]
    N --> M
    M --> S[Surface Chunks: map plus Stamps plus noise detail]
```

**Gameplay Output** (in the golden hashes): heights above the 5 m relief threshold, the Body Map, the River Network and lakes, Biome and Surface Class ids. **Visual Output** (a Look Revision, never in the hashes): relief under 5 m, GPU erosion detail, foam, wet shores. Visual detail never feeds heights, collision or the liquid.

Each pass reads a layer's own hashed seed (`hash(seed, layer name)`), so changing the ocean share does not move the plates. Dependent layers still change by design: rivers follow height.

## How the stages run

`BodyBakes` in `CaelithasEngine.Procedural.Bodies`; its docs show the calls.

- **Each stage is a Generator of its own.** It reads the map made so far and gives new layers; one with an earlier layer's name replaces it for the stages after. Cache, shared runs, priorities and cancelling are those every Generator has.
- **All stages at 64², then all at 256².**
- **A stage's key** holds its id and Version, the parameters it picks, the grid's size and the key of the stage before it. The coarser map's key joins only if the stage says that it reads that map. A stage gets nothing its key lacks. So a change remakes the stages that depend on it and no others.
- **After a cancel or a new start,** one read takes every finished stage from the cache, and the Bake goes on after them.
- **One stage at a time,** on several threads that it [gives back](threading.md#runs-that-take-several-threads) to more urgent work.

## Body Map

| Layer | Resolution | Holds |
| --- | --- | --- |
| Height | 6 × 256² for the whole body (cells about 39 km on an Earth-size body); regions at about 10 km or finer | Metres above the sea |
| Drainage | As height | Where water goes, the area above, lake ids ([planet-drainage.md](planet-drainage.md#stage-and-layers)) |
| `young` and `core` | As height, only in bodies with volcanoes or old ranges | Where a volcano still grows, and how hard old ranges' rock is ([body-landforms.md](body-landforms.md#volcanoes)) |
| Goal and hardness | As height | Where the ground would stand without rivers, and how well rock withstands them ([planet-drainage.md](planet-drainage.md#erosion)) |
| Plates and uplift | 6 × 256² | The plate of each cell, and what belts raised ([planet-plates.md](planet-plates.md#stages-and-layers)) |
| Climate | 6 × 256² | Yearly mean of temperature and its yearly wave, rain and runoff (built), then storm statistics ([climate-and-weather.md](climate-and-weather.md)) |
| `class` | 6 × 256², a byte a cell; none with an empty table | The row of the Surface Class table (built) |

Sizes per tier are in [planet-runtime.md](planet-runtime.md#many-bodies). Each stage and region is an entry in the Asset Cache ([research](../research/asset-cache.md)). Exact ground is **not ready** until its region is done. Until then, ground is drawn from the coarse map or the shape tier; it is [for looking only](coarse-ground.md), never collided with or saved. Each tier answers `Estimate` for itself.

**Built** ([results](../plans/worlds-results-runtime.md)): `BodyGrid` (the cells of a body or of a region's window), `BodyLayer`, `BodyMap` and `BodyField`. A stage's output holds only its own layers, so the cache stores each once.

**How ground is read between cells** (`BodyField`; the formulas are in its docs):

- A quadratic spline over 3 × 3 cells, smooth in value and slope, the same bits for every Node and region that share a point.
- **At a cube face's edge** the rows of cells bend by up to 60°. The read bends its coordinate back within one cell of the edge. Nothing is blurred, so no stripe shows along an edge.
- **At the eight cube corners** it is a mean of the cells around, within about two cells.
- **What is placed by direction stands where the ground has it.** A river's course, a lake's shore or a Stamp and the ground read there agree within 0.03 cells everywhere, and within 0.12 cells near the eight corners: about 4 km on the coarse map and 1 km in a region at Earth size [calc]. So W2c, W5d and W5e need no correction, as long as they read through `BodyField` and take a cell's place from `BodyGrid.Direction`.
- **It smooths.** A read at a cell's middle isn't the cell's own value, so what must hold exactly, such as a river's level, comes from its own record.

## Landforms

A **Landform** is a named feature, such as a crater, a volcano, an orogen or a canyon. Which kinds there are and when each comes: [body-landforms.md](body-landforms.md). Its **Stamp** is a profile with finite support and a known height range, combined into the height by its operator ([planet-landforms.md](../research/planet-landforms.md) section 8).

- **Tectonics (v1).** One break-up of a first continent in closed form, on plates of very different size ([planet-plates.md](planet-plates.md)), plus Stamps for hotspot chains and old orogens. `TectonicStyle` leaves room for stagnant lid, contraction and a simulation without changing callers.
- **Placement.** Small kinds place from `hash(seed, kind, grid cell)`: presence, centre, size and age. Large ones, a few dozen a body, place from `hash(seed, kind, number)`, so that more of them only add. Every Node and the Bake apply the same rule, so no state is shared and the order of work cannot matter.
- **Order.** Kinds that replace the ground, such as craters, apply sorted by `(age, id)`. Where the highest counts, as among volcanoes, no order is needed. Each operator has a **Bounds rule** (a conservative height range from its support and amplitude), so `Bounds(node)` stays conservative with Stamps in it.
- **Craters.** Above about 40 to 60 km on an Earth-size body they are rasterised into the Body Map before erosion, so drainage and lakes see them. Smaller ones are Stamps per Node. Erosion skips young Stamps.
- **Gameplay threshold.** A Stamp with 5 m of relief or more is Gameplay Output; below that it is Visual.
- **Resurfacing Age.** One number per body sets crater density. It is derived (young for an active, wet body; old for a dead one) and can be overridden ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)).
- **Query.** `ISurface` can say which Landform is at a direction, as a pure function, for Scatter, sound and AI.
- **Pinned Landforms.** A Recipe can pin a Landform by name and position, like a Rails Pin. It wins; the checks report what it broke.

## Drainage, River Network and lakes

Routing and lake records are built (W5a), the rest is designed: [planet-drainage.md](planet-drainage.md).

## Biomes and Surface Classes

One **Surface Class** table picks what covers the ground, from Climate, height, liquid and the age of lava: a **Biome** (forest, grassland, tundra and so on) where there is life, otherwise regolith, ice or lava. The first row that fits wins, on the coarse map and later at any point of exact ground. It is C# values in the Recipe, so a game can change or leave out all of it. Built, the rows and what they mean for a saved Recipe: [body-surface-classes.md](body-surface-classes.md).

## Bake timing and tiers

Bars [A] on a laptop RTX 3070 (115 W), with the threads play has ([what a player waits for](planet-runtime.md#what-a-player-waits-for)):

| What | When | Bar |
| --- | --- | --- |
| Shape, 6 × 64² | First, for any body that may be seen | 1 s |
| Coarse map, 6 × 256², every stage | When a body is chosen or approached | 5 s after the request |
| The regions around a landing place | With the approach | 15 s after the request |
| Further regions | Ahead of the player | Never waited for |
| Any tier, again | From the Asset Cache | 0.5 s to see, 1 s to land |
| A fixed body, optional | At cook time, into a Pack | Saves the first Bake; same bits |

**Measured by the spike W0a** ([all numbers](../plans/worlds-results-bake.md#w0a-what-a-bake-costs-with-plays-threads)), on 4 threads beside the running game, for a body without a sea:

| The rest of the pool | Slowest Bake | Smooth play |
| --- | --- | --- |
| Idle | 3.10 s | Met, only just |
| Busy, the Bake keeps its threads | 4.90 s | **Not met** |
| Busy, the Bake gives way ([W2b](../plans/worlds-results-runtime.md#w2b-the-bake-during-play)) | 11.6 s | Met |

- **The spike stood in for stages that exist now.** What a Bake takes with them, up to erosion and rain, on the main machine in the running, settled game: **1.3 to 1.9 s** with 70% sea and **2.6 to 3.4 s** with 2% sea, the slowest kind ([W5b](../plans/worlds-results-erosion.md#time)). The laptop, which decides, hasn't measured it. The River Network, lake levels, Biomes and Stamps are still missing.
- **Beside a busy pool play comes first,** and the 5 s bar doesn't hold.
- **Erosion takes 30 rounds** on either map, each from its own ground, without a number of years ([how](planet-drainage.md#erosion)). Their rivers differ: large ones lie some 15 to 20 km apart.
- **Levers when it gets too slow:** 20 rounds of erosion, coarser rain for tiny seas, then 128² a face. Cooking is not one.
- **The whole body at 1024²** takes 25 s at 4 threads with 70% sea, so it can't replace the regions.
- **A landing's erosion** is that of one to four regions ([W5c](../plans/worlds-results-region-erosion.md#against-the-brief)).

## Authoring

- **Recipe inputs, starting points and checks:** [body-recipes.md](body-recipes.md). What isn't set is derived ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)).
- **Hand edits** are painted masks and splines in the Recipe, keyed by place, so a regeneration keeps them.
- **Stored form:** a Recipe stores the sparse overlay, not the merged result. [ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md)'s Format applies to body Recipes.
- **Preview tier.** The Editor's Preview rebuilds the coarse map on a parameter change.
- **Preview** draws a layer as a map: `body` with `layer`.
- **Bake Debug Views:** Biome, temperature, precipitation, wind vectors, drainage, plates, crater age.
- **Reference Sets.** NASA/JPL and other "any use" images may serve as references, with the source recorded and nothing committed. ESA images (CC BY-SA IGO) stay excluded ([research README](../research/README.md#reference-sets)). First sets: Moon craters; Earth rivers, lakes and waterfalls; cloud types; rain on surfaces and snow cover.

## Tests

- Golden hashes of each Bake stage per tier (64², 256² and a set of regions), equal on Windows and Linux, and for any order of regions.
- The [Seed corpus](planet-runtime.md#every-seed-works): what must hold for every Seed and the whole range of Recipes.
- Property tests: water never rises downstream and reaches a sea; `Bounds` with Stamps contain every sampled height; shuffling the Stamp order gives equal output.
- A Preview-tier test that a Pin or a mask survives a re-bake.
- `Sample`, `Bounds` and `RiverField` allocate nothing.

## Open questions

- How many Stamp classes can `Bounds` carry before selection (about 5,000 `Bounds` per Frame) goes over budget?
- Do glacial valleys and coastal shelves need their own pass, or do parametric terms near the snow line and sea level do?

## Sources

[planet-landforms.md](../research/planet-landforms.md) · [erosion-and-hydrology.md](../research/erosion-and-hydrology.md) · [planet-authoring.md](../research/planet-authoring.md) · [planet-water-bodies.md](../research/planet-water-bodies.md) · [planet-climate.md](../research/planet-climate.md) · [index-worlds.md](../research/index-worlds.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md) · [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)
