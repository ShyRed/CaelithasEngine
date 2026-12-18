# Planet Bake and Landforms

Status: designed, not built (the Worlds phase builds it, [roadmap.md](roadmap.md)) · Package: `CaelithasEngine.Procedural` (a stage of the terrain Generator, headless, so a Dedicated Server runs it)

How a rocky body gets its continents, mountains, craters, rivers, lakes and Biomes. It extends [terrain.md](terrain.md), whose noise and Surface Chunk path stay as they are. Climate, Weather and wind are in [climate-and-weather.md](climate-and-weather.md). Water drawing and waves are in [water.md](water.md). The output is Gameplay Output ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)): equal on every machine, to the bit.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Scope | The Earthlike home body first, done properly. Data shapes are general (Surface Class table, `LiquidKind`, Weather Kinds). Alien presets come later, each with its own Reference Set | A bad Earth teaches nothing about Mars |
| Two kinds of work | A **Stamp** is smaller than a Body Map cell and is pure per Node, with no Bake. The **Bake** runs once per body and is cached | Small things need no map; big things need drainage to see them ([planet-landforms.md](../research/planet-landforms.md) section 10) |
| Order | Plates and large Stamps, then annual Climate, then drainage with stream-power erosion, then Biomes | Erosion needs rain; Biomes need temperature from Climate, not from latitude |
| No thermal erosion | Dropped on the Body Map | A cell is about 10 km, so talus relaxation changes nothing visible ([erosion-and-hydrology.md](../research/erosion-and-hydrology.md) section 1) |
| Body Map | 1024² per face for height and drainage; 256² per face for Climate; height-corrected at full resolution | 6.3 M cells keep the Bake near the time target; Climate is smooth |
| Rivers | A vector River Network on top of the map, read through one pure `RiverField` | Rivers narrower than a cell cannot live in the map |
| Landform split | Craters in the map above about 40 to 60 km on an Earth-size body (about 15 km on the Moon); Stamps below. Relief of 5 m or more is Gameplay Output | A cell cannot hold what it cannot sample |
| Presets | "X-like", from measured parameters. No real-world maps ship ([ADR 0013](../adr/0013-no-real-star-catalog-in-the-repository.md) is the same stance) | Licences, and a Recipe stays small |
| Authoring | Per-layer seeds; masks and splines; pinned Landforms; incoherent inputs are reported as `Unmet` | Changing one input must not re-roll the planet ([planet-authoring.md](../research/planet-authoring.md)) |

## The pipeline

```mermaid
flowchart LR
    R[Recipe and Seed] --> P[Plates and large Stamps]
    P --> C[Annual Climate]
    C --> D[Drainage and erosion]
    D --> B[Biomes and Surface Classes]
    D --> N[River Network and lakes]
    B --> M[(Body Map in the Asset Cache)]
    N --> M
    M --> S[Surface Chunks: map plus Stamps plus noise detail]
```

**Gameplay Output** (in the golden hashes): heights above the 5 m relief threshold, the Body Map, the River Network and lakes, Biome and Surface Class ids. **Visual Output** (a Look Revision, never in the hashes): relief under 5 m, GPU erosion detail, foam, wet shores. Visual detail never feeds heights, collision or `Liquid`.

Each pass reads a layer's own hashed seed (`hash(seed, layer name)`), so changing the ocean fraction does not move the plates. Dependent layers still change by design: rivers follow height.

## Body Map

| Layer | Resolution | Holds |
| --- | --- | --- |
| Height and drainage | 6 × 1024² (cells about 9.8 km on an Earth-size body) | Height, flow direction, accumulation, lake ids |
| Climate | 6 × 256² | Annual temperature and precipitation, storm statistics ([climate-and-weather.md](climate-and-weather.md)) |
| Biome | 6 × 1024² | Biome and Surface Class id |

About 37 MB per body with the network ([erosion-and-hydrology.md](../research/erosion-and-hydrology.md) section 12). It is cached in the Asset Cache, keyed by the Recipe hash and the Generator Version ([asset-cache research](../research/asset-cache.md)). A Surface is **not ready** until its Bake is done: the scheduler skips its Nodes, and far views use `Estimate` from the 256² far tier (below) or from noise, marked approximate and never saved. `Estimate` reads the Body Map once it exists.

## Landforms

A **Landform** is a named feature, such as a crater, a volcano, an orogen or a canyon. Its **Stamp** is a profile with finite support and a known height range, combined into the height by its operator ([planet-landforms.md](../research/planet-landforms.md) section 8).

- **Tectonics (v1).** Voronoi plates by direction, each continental or oceanic, plus Stamps for hotspot chains and old orogens. The interface also allows stagnant lid and contraction, and a later Cortial-style simulation, without changing callers.
- **Placement.** Each kind places from `hash(seed, kind, grid cell)`: presence, centre, size and age. Every Node and the Bake apply the same rule, so no state is shared and the order of work cannot matter.
- **Order.** Stamps apply sorted by `(age, id)`. Each operator has a **Bounds rule** (a conservative height range from its support and amplitude), so `Bounds(node)` stays conservative with Stamps in it.
- **Craters.** Above about 40 to 60 km on an Earth-size body they are rasterised into the Body Map before erosion, so drainage and lakes see them. Smaller ones are Stamps per Node. Erosion skips young Stamps.
- **Gameplay threshold.** A Stamp with 5 m of relief or more is Gameplay Output; below that it is Visual.
- **Resurfacing Age.** One number per body sets crater density. It is derived (young for an active, wet body; old for a dead one) and can be overridden ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)).
- **Query.** `ISurface` can say which Landform is at a direction, as a pure function, for Scatter, sound and AI.
- **Pinned Landforms.** A Recipe can pin a Landform by name and position, like a Rails Pin. It wins; the checks report what it broke.

## Drainage, River Network and lakes

- **Drainage.** Stream-power incision on the Body Map in fixed order, with Priority-Flood plus ε and a total order on ties (cell index), so equal-height sills always pick the same outlet ([Barnes et al. 2014](https://arxiv.org/abs/1511.04463)). The neighbour table crosses face edges and is built once.
- **River Network.** Vector, from the drainage: smoothed splines with discharge and a monotone water-surface profile that drops downstream, not one level. The Body Map's 10 km cells give the layout; the network gives valleys and widths.
- **`RiverField`.** One pure function. It carves Surface Chunks and feeds heights, collision and `ISurface.Liquid` ([water.md](water.md)). Rivers are Gameplay Output end to end, so boats, fords and swimming agree on every machine.
- **Smallest river.** A Recipe value, about 10 m wide by default. Smaller streams are valleys only.
- **Lakes.** Each filled depression is a record (level, spill cell, outlet, bounds); the original heights stay in the map. **Endorheic basins** get an evaporation-limited level, so an arid basin shrinks to a lake or a salt flat.
- **Waterfalls** appear at flagged hard-rock steps in v1. **Deltas** are deferred.

## Biomes and Surface Classes

One **Surface Class** table, keyed by Climate's annual temperature and precipitation, by altitude and by the Liquid Kind, picks what covers the ground: a **Biome** (forest, grassland, tundra and so on) where there is life, otherwise regolith, ice, lava plain or dune sea. Each row sets the `MaterialId`, physics friction, footstep sound and the Scatter rules. The row shape is general; **v1 ships only the Earthlike rows**, with Biomes from a Whittaker-style table. Tables are C# values in the Recipe, so a preset can swap them.

## Bake timing and tiers

| Case | When the Bake runs | Target |
| --- | --- | --- |
| Pinned bodies (the home world, its moon) | At cook time, into the Asset Cache | Free at runtime |
| Any other body | At first visit, behind a loading state, then cached | Under 30 s on the desktop for an unvisited Earth-size body |
| Far tier | A coarse 256² Bake | About 2 s, for `Estimate` and orbit views |

The figures are not measured: the research puts a full Bake between about 30 s and two hours ([erosion-and-hydrology.md](../research/erosion-and-hydrology.md) section 10). **The first slice of the Worlds phase is therefore a measuring spike that gates the rest.** If it misses 30 s, the levers are fewer and larger implicit steps, a smaller map for far bodies, and the cook-time path for more bodies. Climate costs about 1 ms per body and does not matter here.

## Authoring

- **Recipe inputs:** tilt, spin, pressure, ocean fraction, and Aridity and Storminess biases. Flux comes from Rails; the rest is derived ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)). Incoherent values are reported as `Unmet`, never clamped or refused.
- **Hand edits** are painted masks and splines in the Recipe, keyed by place, so a regeneration keeps them.
- **Presets** are C# values: `BodyPresets.Earthlike with { … }`. A Recipe stores the sparse overlay, not the merged result. [ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md)'s Format applies to body Recipes.
- **Preview tier.** The Editor's Preview rebuilds the 256² tier on a parameter change.
- **Bake Debug Views:** Biome, temperature, precipitation, wind vectors, drainage, plates, crater age.
- **Reference Sets.** NASA/JPL and other "any use" images may serve as references, with the source recorded and nothing committed. ESA images (CC BY-SA IGO) stay excluded ([research README](../research/README.md#reference-sets)). First sets: Moon craters; Earth rivers, lakes and waterfalls; cloud types; rain on surfaces and snow cover.

## Tests

- Golden hashes of each Bake stage per Body Map tier (256² and 1024²), equal on Windows and Linux.
- Property tests: river heights never rise downstream; every river reaches a sea or a lake; `Bounds` with Stamps contain every sampled height; shuffling the Stamp order gives equal output.
- A Preview-tier test that a Pin or a mask survives a re-bake.
- Allocation tests on `Sample`, `Bounds` and `RiverField` queries.

## Open questions

- What does a Bake really cost? The spike answers it, per stage, on both machines.
- Is 1024² enough near a landing site, or does a river-heavy region need a finer tile?
- How many Stamp classes can `Bounds` carry before selection (about 5,000 `Bounds` per Frame) goes over budget?
- Do glacial valleys and coastal shelves need their own pass, or do parametric terms near the snow line and sea level do?

## Sources

[planet-landforms.md](../research/planet-landforms.md) · [erosion-and-hydrology.md](../research/erosion-and-hydrology.md) · [planet-authoring.md](../research/planet-authoring.md) · [planet-water-bodies.md](../research/planet-water-bodies.md) · [planet-climate.md](../research/planet-climate.md) · [index-worlds.md](../research/index-worlds.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md) · [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)
