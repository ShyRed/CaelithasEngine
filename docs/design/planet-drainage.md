# Drainage, rivers and lakes of a body

Status: routing and lake records (W5a, [results](../plans/worlds-results-drainage.md)) and the erosion of the whole body (W5b, [results](../plans/worlds-results-erosion.md)) built; the River Network and `RiverField` designed (W5d to W5g) · Package: `CaelithasEngine.Procedural` (`Drainage`, `DrainageStage`, `Lake`, `Erosion`, `ErosionStage`)

Where water goes on a generated body, and what it leaves. Part of the [Bake](planet-bake.md); the liquid itself is in [water.md](water.md). All of it is Gameplay Output.

## Routing

| Decision | Why |
| --- | --- |
| One receiver a cell, never several | Erosion and the River Network need a tree. Spreading water over several cells suits hillslopes, not rivers |
| **Outlets:** the largest sea, and every enclosed one of at least 0.01 sr, the Caspian's share of Earth. Without a sea the lowest cell | A smaller hole below 0 would swallow the rivers of half a continent, and no later slice could fill it or dry it up. It is a hollow, and its lake may stand higher than the sea |
| **The flood goes over basins, not cells:** find each hollow's basin, then flood the graph of basins | A Priority-Flood over every cell gives the same levels, but is serial and took 8 times as long at 4 threads |
| **A total order of sills:** level, height of the sill, then cell numbers | Equal sills give way in the same order on every machine and any number of threads. Sills under water come first, so a lake has exactly one way out |
| **A lake is crossed by turning round** the way from the sill to its deepest cell ([Cordonnier, Bovy and Braun 2019](https://esurf.copernicus.org/articles/7/549/2019/)) | No search over the lake's cells, no case for level ground |
| Dry ground looks at the **water's surface** beside it, a lake's or the sea's, not at the floor beneath | A deep lake would draw in rivers that in truth run past it |
| **Amounts are whole numbers,** added up from every source downstream; at a confluence the last branch to arrive goes on | The sums don't depend on threads, and one catchment that holds most of the land needs no cutting |
| **Drops are weighed by factors fixed per cell** | See below |

**Against the grid's eight directions.** The steepest of eight neighbours is off by up to 26° on an even slope, and rivers run in parallel lines along the grid. A random factor for diagonal steps puts the mean direction right ([Fairfield and Leymarie 1991](https://doi.org/10.1029/90WR02658)). Ours depends on the Seed and the cell's number alone, and is worked out from the cell's own eight steps, so it holds where cells are rectangles or skewed and where the grid's lines bend at a cube's edge. Heights stay as they are, and water still only runs downhill. Drawing the factor anew in each step of erosion would turn a tenth of the land's cells for ever; fixed, they settle.

## Stage and layers

`body-drainage` is the last stage, on the finished ground. It reads `height` and a Seed of its own.

| Layer | Type | Holds |
| --- | --- | --- |
| `downstream` | byte | The neighbour's slot the water goes to; 255 where it ends |
| `drained` | float | The area above a cell and its own, in steradians; at an outlet all that arrives |
| `lake` | int | The lowest number of the lake's cells, −1 elsewhere |

- **`Lake.Of`** reads each lake's level, spill cell and outlet from the layers. The spill cell is the first dry one on the way out and stands exactly at the level; two lakes may share one. A lake's bounds are found from the layer by whoever needs them.
- **The original heights stay.** Water stands where a lake's level is above them.
- **In memory after the Bake:** 9 bytes a cell, 3.5 MB for the coarse map. A game needs `downstream` and `lake`; `drained` can be made again in a few ms, so W2g may drop it.
- **`SampleLiquid`** will have to ask for the lake before it says that ground below 0 is sea (W5g).

## Erosion

`body-erosion` comes after the temperatures and before the rain. It gives `height` once more, `temperature`, which goes with it, and two layers of its own.

**Rivers cut, and the crust pushes back.** A river cuts faster the more water it carries and the steeper it falls (stream power, with the root of the discharge). The crust pushes ground towards a goal, the faster the farther it lies below. Where both are equal a cell stands at `(goal + F · water below) / (1 + F)`, with `F` the cutting against the push. The goal is the height the plates gave, and more where the land around was worn down, as a lighter crust rises.

| Decision | Why |
| --- | --- |
| A balance, not a number of years with belts that rise | With real rain the years wear wet continents down to the sea, and any rise that prevents it lifts dry inland to 3 km and more |
| A body without water keeps its ground to the bit, dry land beside worn land rises with it, and the goal has a highest value | Nothing grows without limit, so deserts get no needles ([#386](https://github.com/ShyRed/CaelithasEngine/issues/386)) |
| 30 rounds of routing and cutting, from the ground the plates gave | Then the rivers' ways are settled. A start from the 64² map saves three rounds and makes the two maps no more alike |
| Cutting weakens in low country | Rivers there lay down nearly as much as they take. Without it a tenth of all land would lie at the sea's level |
| **Coasts stay.** No cell changes between land and sea, and land beside a sea of any size keeps its height, except where a large river comes out or a gorge has shore on all sides | The shore is drawn between cells, so it would move with them |
| A gorge one cell wide that erosion made is at most 300 m deep, less on small bodies: the lowest flank comes down with it, one at the sea only where there is no other | A cell is 39 km wide, so its height is a valley's and not a river bed's. Deeper ones were drawn as strings of holes; Earth has hardly any |
| Rock of different hardness, in patches and cell by cell, from the Seed and not from the plates | In even rock valleys lie side by side. A step along a plate's border would show as a straight line |
| Ground that never thaws wears more slowly the colder it is | Ice frozen to its bed hardly moves ([Koppes et al. 2015](https://www.nature.com/articles/nature15385)) |
| The rain for the rivers is worked out on 64² cells over the ground before; the finished ground gets its own rain afterwards | Rain follows slopes that erosion moves: read from the ground before, it is off by a quarter |

| Layer | Type | Holds |
| --- | --- | --- |
| `goal` | float | The height each cell is pushed towards. Finer erosion starts from it (W5c), as `height` has been worn already |
| `hardness` | byte | 128 is middling rock, 64 more wears half as fast. W5d finds waterfalls by it |

**Hollows** go where a river cuts their sill; what is left are lakes in dry or hard country. On ground that is frozen, or gets no rain, they all stay.

**What later slices have to know:**

- Rivers carry the `runoff` of the finished ground, and `drained` holds areas alone. What cut the valleys, the 64² rain, isn't kept.
- `Drainage` routes `height` anew with the same factors. On a cell in some hundred the way then differs from the last round's, where two ways are nearly equal.
- `Erosion` takes any whole body's grid. A region needs its edges held, which W5c adds.

## River Network and `RiverField`

- **River Network.** Vector, from the drainage: smoothed splines with discharge and a monotone water-surface profile that drops downstream, not one level. The Body Map's cells give the layout, large rivers from the coarse map alone; the network gives valleys and widths.
- **`RiverField`.** One pure function. It carves Surface Chunks and feeds heights, collision and `ISurface.SampleLiquid` ([water.md](water.md)). Rivers are Gameplay Output end to end, so boats, fords and swimming agree on every machine.
- **Smallest river.** A Recipe value, about 10 m wide by default. Smaller streams are valleys only.
- **Endorheic basins** get an evaporation-limited level, so an arid basin shrinks to a lake or a salt flat. On a body without a sea the one outlet is such a basin's floor, without a lake record.
- **To test there (W5d):** a river's height never rises downstream, and every river reaches a sea or a lake.
- **Waterfalls** appear at flagged hard-rock steps in v1. **Deltas** are deferred.

## Sources

[erosion-and-hydrology.md](../research/erosion-and-hydrology.md) · [planet-water-bodies.md](../research/planet-water-bodies.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) · [ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md)
