# Drainage, rivers and lakes of a body

Status: routing and lake records (W5a, [results](../plans/worlds-results-drainage.md)) and erosion, of the whole body (W5b, [results](../plans/worlds-results-erosion.md)) and of a region (W5c, [results](../plans/worlds-results-region-erosion.md)), built; lakes, dry basins included, built (W5g, [lakes.md](lakes.md)) · Package: `CaelithasEngine.Procedural` (`Drainage`, `DrainageStage`, `Lake`, `Erosion`, `ErosionStage`, `HeldWaters`, `RegionErosionStage`)

Where water goes on a generated body, and what it leaves. The rivers it becomes are in [river-network.md](river-network.md). Part of the [Bake](planet-bake.md); the liquid itself is in [water.md](water.md). All of it is Gameplay Output.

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

## How full a lake is

Every hollow is full to its sill unless a body asks for its Climate's balance (`Lakes.Natural`): then dry basins shrink and rivers end in them. That is a stage after this one, with a page of its own: [lakes.md](lakes.md).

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
| `goal` | float | The height each cell is pushed towards. The erosion of regions reads from it how far ground may still rise |
| `hardness` | byte | 128 is middling rock, 64 more wears half as fast. W5d finds waterfalls by it |

**Hollows** go where a river cuts their sill; what is left are lakes in dry or hard country. On ground that is frozen, or gets no rain, they all stay.

**What later slices have to know:**

- Rivers carry the `runoff` of the finished ground, and `drained` holds areas alone. What cut the valleys, the 64² rain, isn't kept.
- `Drainage` routes `height` anew with the same factors. On a cell in some hundred the way then differs from the last round's, where two ways are nearly equal.
- `Erosion` takes any whole body's grid. The erosion of regions shares its balance (`Erosion.Balance`).

## Waters every region holds

`HeldWaters` lays a body's large rivers, lakes and seas out on fine cells, once for the body and from the coarse map alone. Solves of Bake Regions only look cells up, so they can't disagree ([ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md)).

| Decision | Why |
| --- | --- |
| A river is **large by its water, against the body's size:** as much as runs off 5.6 · 10⁻⁴ sr of land with Earth's runoff, or off eight coarse cells where these are larger. On Earth that is a river 100 m wide | In metres hardly any river of a small moon would count, and its regions wouldn't fit together: neighbours' ground lay up to 125 m apart for one cell in a hundred on a body of 30 km, with this up to 25 m |
| Each step from coarse cell to coarse cell is the cheapest way over the fine cells of both, laid from the mouth upwards to the first cell of its own river. **Each fine cell costs up to 3.5 times as much as its way alone, by a fixed number of its own** | Two rivers never share or cross a bed before they meet, and none runs through a lake it doesn't belong to. Only where all other ways are closed one joins the water in its way. With equal costs a river on even ground is a straight line: a third of all large rivers' length ran straight for 50 km and more, on Earth's ground a sixth ([W5d](../plans/worlds-results-rivers.md)) |
| **A river lies 2.2 · relief^¾ metres below its coarse cell's mean,** with relief how far the eight cells around stand above it on average | Fitted to Earth's 17,925 coarse cells with a river of 100 m: 17 m where relief is 10 to 20 m, 361 m where it is over 640 m |
| It cuts through what stands higher ahead of it, and then never rises on the way down: one pass along each river, one back | A river that was only ever raised lay above its own ground on a third of its cells in bumpy land |
| **A cell with a piece of the sea in it sends no water on** (`HeldWaters.EndsAtTheSea`). The sea is what hangs together with it below its level, over finished ground, looked at in every fine cell and halfway to the next (`SeaReach`). A hollow without water of its own is sea as a whole where most of its low ground is | A coarse cell is wider than most bays. A river that had come to the sea [ran on in the next cell](../plans/worlds-results-rivers-sea.md#water-that-has-come-to-the-sea-is-gone-from-the-map), as wide as before. Low ground alone doesn't count, as it may lie dry between mountains. A body without a sea isn't asked |
| Lakes stand where [finer ground](lakes.md#how-far-a-lake-reaches) lets them, and rivers end at their level. Without water in the ground they keep the coarse map's | A lake that spans regions has one level in all of them |
| **Every level is the water's surface:** a river's as well as a lake's and the sea's, which stands at 0. A river's bed lies below its level by [its depth](river-network.md) | The heights the rivers are fitted to come from satellites, which see water. Ground beside a river is kept above its level (below), so water at bed plus depth would stand over the banks |

It takes 0.25 to 0.37 s once a body, on one thread, and some 11 MB as long as the body's regions are made. **A very wet body** has four times as many large rivers: with 5 m of rain 217,000 fine cells instead of 47,000 (Seed 1), 1.0 to 1.1 s and some 19 MB. These times are from before the search for a way worked on the stack, which takes a third to nearly a half less. Land without relief, or in very much rain, has far more still ([known limit](body-recipes.md#parameters)). It is done in pieces of up to some 0.1 s on the main machine: how far the sea and the lakes reach, the rivers' ways, then their curves and shores in steps of up to 0.05 s (`BodyWaters.InSteps`). So no Generation thread is held for long, and the coarse ground can be drawn before. Beside a lake noise can leave ground far below the lake's level. There a river stays below the lake, as ground may be raised only so far: 24 to 63 of some 50,000 cells of rivers lie over 100 m above their ground (four bodies).

`Drainage` routes a window of a body too, once it is told where water stands at the rim and in held cells (`HoldOutlets`). Each cell has the factors it has on the whole body, so inside both route alike.

## Erosion of a region

`region-erosion` is a solve's second stage ([exact-ground.md](exact-ground.md)): the same balance, with rivers as strong, on cells of 10 km. It gives the ridges and side valleys the coarse map is too coarse for.

| Decision | Why |
| --- | --- |
| The goal is the one coarse ground had itself | A region then needs nothing from afar |
| **No stream cuts deeper than a large river would lie there,** by the depth of [held rivers](#waters-every-region-holds) | Without it streams beside a held river cut into a lower valley: the river ran up to 1.8 km above its bank, wet basins sank by 300 m and more, and neighbours' solves disagreed |
| **What rises over coarse ground has a soft ceiling:** `C · tanh(rise / C)`, with `C` = 375 m | Without one too much land becomes peak ([#386](https://github.com/ShyRed/CaelithasEngine/issues/386)). A ceiling on the goal instead takes from high, wet mountains what rivers would have left them, and they sink |
| No cell is cut over 2,000 m below coarse ground | Fine noise makes single peaks of 3 to 4 km over a coarse map of 1 km |
| **Frost goes by the fine cell's own height,** and frozen ground hardly rises either | By the coarse map's, one line on the map divided ground cut in full from ground lifted as a whole |
| Rock differs 1.5 times as much as the coarse map says | Else steep and gentle land are more alike than on Earth |
| A gorge one cell wide is at most 500 m deep | On Earth 63 of 1.8 million cells are deeper |
| Large rivers, lakes and the sea are held, and land beside the sea keeps its height | Neighbours' solves fit together, and the shore stays where it is |
| Ground beside a held river or lake isn't cut below its level | Water doesn't stand above its banks |
| Smaller rivers come into a solve where the coarse map lets them in, and leave a lake there, with all their water | A valley doesn't start anew at the solve's rim or below a lake |

**Fitted to Earth, not derived:** 375 m, 2,000 m, 1.5 and 500 m here, and 2.2 and ¾ of the rivers' depth. All heights among them follow the body: they grow with its `Relief`, and shrink on bodies under 200 km in radius, where the finest noise does too (`HeightLimits`).

A body without water keeps its ground to the bit, and so does one without heights. On a coarse map made without erosion, rain or drainage exact ground is coarse ground. The same holds when the waters can't be laid out, and then the log says so.

## Rivers as curves

The River Network and `RiverField` have a page of their own: [river-network.md](river-network.md).

- **Endorheic basins** get an evaporation-limited level (W5g), so an arid basin shrinks to a lake or a salt flat. On a body without a sea the one outlet is such a basin's floor, without a lake record.

## Sources

[erosion-and-hydrology.md](../research/erosion-and-hydrology.md) · [planet-water-bodies.md](../research/planet-water-bodies.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) · [ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md)
