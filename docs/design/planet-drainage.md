# Drainage, rivers and lakes of a body

Status: routing and lake records built (W5a, [results](../plans/worlds-results-drainage.md)); erosion, the River Network and `RiverField` designed (W5b to W5g) · Package: `CaelithasEngine.Procedural` (`Drainage`, `DrainageStage`, `Lake`)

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

## For erosion (W5b)

- **Layer `runoff`** (`body-rain`, W4b) is in metres of water a year, for every cell as if it were land. Times `BodyGrid.Area` it is what `Accumulate` takes; it may be 0. On frozen ground it counts all snow, which there is ice and no river: W5b decides what that erodes.
- `Drainage` is made once and used in every step; its tables and memory stay. `FindOutlets` once, then `Route` and `Accumulate` with the runoff of each cell.
- An outlet's water stays where `FindOutlets` saw it: 0 at sea, the lowest ground on a body without one. Erosion must not move that cell.
- The base level at sea is 0, and a cell's step reads its receiver's `Water`, not its ground: inside a lake the ground may be higher.
- The implicit step needs cells downstream first. Cells with at least so many others above them form a trunk, closed downstream; what hangs from it runs in parallel. Count cells for that, not runoff, which may be 0 in a desert.
- The fixed factors settle more slowly than the plain steepest neighbour. W0a's 100 steps were measured without them, so W5b has to repeat that check.

## River Network and `RiverField`

- **River Network.** Vector, from the drainage: smoothed splines with discharge and a monotone water-surface profile that drops downstream, not one level. The Body Map's cells give the layout, large rivers from the coarse map alone; the network gives valleys and widths.
- **`RiverField`.** One pure function. It carves Surface Chunks and feeds heights, collision and `ISurface.SampleLiquid` ([water.md](water.md)). Rivers are Gameplay Output end to end, so boats, fords and swimming agree on every machine.
- **Smallest river.** A Recipe value, about 10 m wide by default. Smaller streams are valleys only.
- **Endorheic basins** get an evaporation-limited level, so an arid basin shrinks to a lake or a salt flat. On a body without a sea the one outlet is such a basin's floor, without a lake record.
- **To test there (W5d):** a river's height never rises downstream, and every river reaches a sea or a lake.
- **Waterfalls** appear at flagged hard-rock steps in v1. **Deltas** are deferred.

## Sources

[erosion-and-hydrology.md](../research/erosion-and-hydrology.md) · [planet-water-bodies.md](../research/planet-water-bodies.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) · [ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md)
