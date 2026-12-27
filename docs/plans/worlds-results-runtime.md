# Worlds results: generating a body during play

What the runtime lane of the [Worlds phase](worlds.md) built and measured. The briefs are in [worlds-sessions-runtime.md](worlds-sessions-runtime.md).

## W2a. The Body Map and its tiers

**Built,** headless, in `CaelithasEngine.Procedural.Bodies`; nothing uses it yet:

- **For games and stages:** `BodyGrid`, `BodyLayer<T>`, `BodyMap` with its bytes for the Asset Cache, and `BodyField` for smooth reads and a Node's lowest and highest value.
- **Inside the engine:** `BakeRegions` cuts a body into regions and mixes their solves by [ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md)'s numbers. `BakedRegion` is the result.
- **A region needn't wait for all nine solves.** A Node's ground is given out once the one to four solves it needs are there, and its bits never change after that. Cells that aren't final are NaN. When a solve arrives, a new region object is made.
- **A finished region holds 8 rows beyond its edge,** so it alone answers for its Nodes, border samples included.

**The read is smooth.** Worst case for any cell values, worked out from the weights at 12,000 places each around corners, along edges and anywhere, at 16, 64 and 1,024 cells a face. The unit is the range of the cells around and the length of a cell at a cube corner:

| | Worst | The tests allow |
| --- | --- | --- |
| Slope | 1.33 a cell, at the middle of a face's edge, where cells are smallest ¹ | – |
| Change of slope over a small step | 7.4 a cell, per cell of the step | 10 |

¹ Corrected by W2c's review; first given as 1.28.

So the slope has no jump, at edges and corners either: halve the step and its change halves.

**Where a read lands.** Layers that hold each cell's own place were read back:

| | With the bend | Cells folded over the edge as they lie |
| --- | --- | --- |
| Inside a face, 128 cells a side | 0.003 cells off | 0.003 |
| On an edge | 0.001 | 0.24 |
| Within about 3 cells of a cube corner | 0.06 | 0.24 |

The test allows 0.03 cells, and 0.12 near a corner, for 16 to 256 cells a side; at 16 the worst seen was 0.103.

### Sizes

One `float` layer, measured:

| | Cells | Bytes in the cache | Added in memory for smooth reads |
| --- | --- | --- | --- |
| Shape, 6 × 64² | 24,576 | 98 KB | 37 KB |
| Coarse map, 6 × 256² | 393,216 | 1.57 MB | 282 KB |
| A region's solve, 224² | 50,176 | 201 KB | Not read smoothly |
| A finished region, 144² | 20,736 | 83 KB | 31 KB |

A `byte` layer takes a quarter of that and a `long` layer twice as much [calc]. The design's estimate for a region counts 128² cells; with its 8 rows it is 27% more, and a solve with its margin has three times as many cells [calc].

### Speed

Laptop, one thread, Bench `BodyMap.*`, three runs, other sessions working lightly beside it. With the gradient:

| | Time |
| --- | --- |
| A read, neighbouring points as a Surface Chunk asks | 36 to 37 ns |
| A read, anywhere on the body | 55, 81 and 55 ns |
| A read around a cube corner | 199 to 232 ns |
| Bounds of a Node inside a cell | 113 to 114 ns |
| Making a 256² layer readable, once a map | 7.8 to 7.9 ms |
| Finishing a region from its nine solves, one layer | 1.1 ms, one run, outside the Bench |

For comparison, four octaves of noise with their gradient took 265 ns. Reads allocate nothing. Nothing was optimised.

## W2b. The Bake during play

**Built:** `BodyBakes` makes a body from a `BodyRecipe` in the background, stage by stage ([how](../design/planet-bake.md#how-the-stages-run)), and a stage may use several pool threads, which it gives back ([how](../design/threading.md#runs-that-take-several-threads)). The only stage so far is height from today's noise. It takes 125 ms for a whole body on one thread and 63 ms on four (Bench `BodyBake.*`), too little to measure giving way with.

**How these numbers were made.** So the W0a spike's Bake stood in: commit `3dda4ee`'s stages, without a sea, as one team run in the band `Bodies`, with its own thread sharing replaced by `GenContext.For`. That was a patch to the sample, not committed. Every one of the 97 Bakes below gave the spike's hashes for its Seed (1, 3 or 7). Laptop RTX 3070 (115 W), NativeAOT, 1080p, uncapped, 20 s windows, a new launch for each side, 10 pool threads. Base: `main` with the quick Impostors ([arrival](worlds-results-arrival.md)).

### Smooth play

High. Two launches a side at each pace, with the forest settled and Bakes one after another; three a side for the arrival, with an empty cache and one Bake from Play on.

| | p95 Frame interval, without | With a Bake | Frames over 16.7 ms, without | With |
| --- | --- | --- | --- | --- |
| Walk, 3 m/s | 11.5 to 11.6 ms | 11.6 ms | 16 and 18 | 14 and 17 |
| 12 m/s | 15.9 to 16.2 ms | 16.2 ms | 64 and 68 | 66 and 71 |
| 40 m/s | 19.9 to 20.0 ms | 19.6 to 20.4 ms | 117 and 117 | 118 and 119 |
| Arrival, first 20 s | 10.8 to 10.9 ms | 10.8 ms | 6 to 10 | 7 to 15 |
| 40 m/s, 640 x 360, Low | 4.0 ms | 4.1 ms | 0 | 0 |

- **Slow Frames don't gather around the Bake:** in the arrivals 1 to 2 of them fell into its half of the window and 6 to 13 into the other.
- **The main thread takes longer beside a Bake.** Its p95 goes from 4.9 to 6.7 ms walking, from 7.8 to 9.4 ms at 40 m/s, and from 2.3 to 2.9 ms at the small size. No Frame was lost to it, as the GPU takes longer. The cause wasn't looked for.
- **Ticks:** a headless Authority at 30 Hz ran 900 Ticks with no catch-up Tick, twice with Bakes and twice without (on the base before).
- **Garbage collections** paused a settled game for 4 to 23 ms in total per Bake, and an arriving one for 59 to 65 ms, most of it from the spike's large arrays and the forest ([#398](https://github.com/ShyRed/CaelithasEngine/issues/398)).

### Surface Chunks and the forest

| | Without | With a Bake |
| --- | --- | --- |
| Surface Chunk, time to build, p50, arrivals | 10.3 to 10.7 ms | 10.2 to 10.4 ms |
| Surface Chunk, wait for a thread, p95, arrivals | 176 to 403 ms | 177 to 304 ms |
| The same at 3, 12 and 40 m/s | 56 to 97 ms | 46 to 105 ms |
| Terrain complete | 1.80 to 1.89 s | 1.81 to 1.85 s |
| Forest Visible | 2.09 to 2.19 s | 2.11 to 2.14 s |
| Forest Settled | 41.0 to 42.2 s | 41.8 to 42.5 s |

**One set doesn't fit:** at 640 x 360 the wait's p95 was 147 and 233 ms with Bakes, against 109 and 124 ms without. On the base before, the same code gave 94 and 114 ms with and 53 and 141 ms without, so two launches a side don't settle whether anything is behind it.

**The Bake's last thread gives way to ground as well.** When it stayed, all four arrivals with a Bake had longer waits (p95 258 to 388 ms) than all four without (176 to 242 ms), and the first trees came 0.4 s later. Giving way makes a Bake on arrival about 1.5 s longer.

### How long a Bake takes

| Beside it | From request to coarse map |
| --- | --- |
| A forest arriving from an empty cache | 11.2 to 11.6 s, on 1 thread |
| The same from a full cache | 8.0 to 10.2 s, then 4.7 to 6.2 s |
| A settled game at 3 and 12 m/s | 2.2 to 2.5 s |
| 40 m/s | 2.3 to 2.9 s; 3.0 to 3.2 s at the small size |

So the 5 s bar holds in a settled game and not while a forest arrives ([why that is on purpose](../design/planet-runtime.md#what-a-player-waits-for)). The longest a Bake went without a pause point was 84 ms, against the 500 ms allowed.

**Without a Bake,** the paces were first measured by themselves: with 4, 6 or 10 pool threads, 40 m/s gives the same p95 within 0.9 ms. So a smaller pool would gain nothing.

**Left open:** material runs of 2 s let nothing in ([#397](https://github.com/ShyRed/CaelithasEngine/issues/397)); regions, memory budgets and a run step that asks for a body are later slices.

## W2c. Ground from the coarse map

**Built:** `CoarseSurface`, a generated body's ground from its shape tier or its coarse map, for looking only ([coarse-ground.md](../design/coarse-ground.md)), and the sample's `--body <seed>`, which shows one from space, from orbit and from the ground. Nothing changes without the option: today's bodies keep their golden hashes and cache keys.

**The joint between map and noise.** Ground made from a map of noise with a known falloff, against the same noise without a joint: 0.1 to 0.6 dB apart over distances of a quarter to four cells. The test allows 2 dB. It fails with noise that starts at one cell (3.8 dB), is twice as strong (6.6) or a third as strong (−9.2).

**Against Earth.** 3,000 places of land a body, the coarse map of three Seeds, measured as in [real-land.md](../research/real-land.md):

| | Generated | Earth |
| --- | --- | --- |
| Mean slope on 39 km cells | 0.23 to 0.27% | 0.36% |
| Mean slope on 10 km cells | 0.43 to 0.50% | 0.85% |
| The second over the first | 1.9 to 2.0 | 2.3 (target 1.8 to 3) |
| 10 km cells off the coarse map, 99% under | 540 to 651 m | 575 m |

So the noise does what Earth does, on a map about two thirds as steep as Earth. W5b's erosion makes the map steeper, and the noise follows by itself.

**Node counts,** selected over the whole body at 1080 lines, 65° and 8 px, the middle and the most of twelve places, without the view's rule:

| Eye | The home's own ground | From the shape tier | From the coarse map |
| --- | --- | --- | --- |
| 1.7 m | 531, 657 | 528, 633 | 696 to 729, 891 |
| 10 km | 927, 1,014 | 912 to 927, 1,005 | 930 to 945, 1,020 |
| 400 km | 396, 414 | 390 to 393, 408 | 402 to 411, 426 |

About a third more near the ground: one Level Error holds for the whole body, and its steepest trench sets it. W2h's splits by Node would take that back.

**The sea.** Noise puts 2% of the land under water and lifts 1.5 to 2% of the sea floor out of it, so the share of sea stays within half a point of what the Recipe asks (69.5 to 70.0% for 70%).

**No cube edge shows:** the ground bends 0.8 to 1.4 times as much on a face's edge as six cells inside it, 1.04 on average (four Seeds, two distances).

**Weak spots of the look:**

- Land is soft and the inside of continents almost flat, until erosion.
- Everything between the shore and the snow is one green, and wide low plains are the shore's brown: colours follow the height alone until W7b.
- From 7,000 km the coast shows small teeth, a few pixels wide. They come from the drawn grid; twice the reach (`TerrainOptions.HighReach` 4) halves them.
- From there, one large Node of sea can look lighter than the rest. It moves with the reach, so it comes from how the sea is drawn, not from the ground.
- Without clouds: the sample's belong to the ground around its start. Far from it they stretch, and mountains reach into them.

**Left:**

- The change from shape to coarse map during play is W2e's and W2f's. The option shows one of the two.
- The GPU's cost on the laptop ([what it owes](worlds-order.md#the-laptop)).

## W2d. Fine ground, region by region

**Built:** a region's exact ground, headless ([exact-ground.md](../design/exact-ground.md)). `BodyRegions` makes it on the pool, `BodyGround` gives it out, and `IExactGround` in Universe is what others will ask. There is one way to read a region, fresh or from the cache ([#393](https://github.com/ShyRed/CaelithasEngine/issues/393)). `GroundAhead`, also in Universe, says which Nodes somebody needs, early enough, and whether the ground around them is Placed.

**The same ground in every order.** Seven regions around a cube corner, visited in several orders, one by one and all at once, on one thread and on four: one golden hash. The solves differ on purpose there, so a wrong mixture would show. Every point, height and normal that two regions share is equal to the bit, over cube edges and corners too.

**Level Error,** from the coarse map and what stages may change, against 200 points on each of 100 drawn Nodes a body. It holds everywhere: the largest error found is 21% of it on Earth's size, 17% at 200 km and 3% at 20 km, also with changes as rough as a stage may say. Since W2e, exact ground without changes asks for exactly the Nodes of coarse ground; as W2d built it, it took 1.3 times as many at 200 km and 1.7 times at 20 km.

**In time.** Walks from the middle of a region over an edge, a region's corner, a cube edge and a cube corner, with solves of 10 s one after another, on the regions' real cut but with a stand-in for the solving:

| | 40 m/s | Low orbit, 7.7 km/s, or 240 m/s on a moon of 200 km |
| --- | --- | --- |
| Solves of 10 s | Always Placed | Always Placed |
| Solves of 2 s, on a body of 20 km, whose regions are 4 km wide | Always Placed | – |
| Solves of 40 s | – | Late at a corner, and never called Placed before it was |

W5c promises 6 s for a corner's four, so low orbit has room to spare. A game with a solve that doesn't end keeps every Tick for 30 s of game time and reports None, then Placed once it ends. At most 179 Nodes are asked for at once, over 2,000 random places, speeds and bodies.

**What the review found:** somebody going straight up or down had no Nodes under them, as rounding gave them a direction, and was told Placed. Every third random place now moves like that.

**Not timed:** the stand-in for erosion is too light for its time to decide anything. A landing's time is W5c's to measure.

**Left:** nothing draws exact ground yet (W2e).

**W2e** has its own page: [worlds-results-ground.md](worlds-results-ground.md).

## W2h. Per-Node splits

**Built:** `ISurface.NodeError`, a Node's own reach and morph range in the selection, and one shared range along edges whose Nodes differ ([design](../design/terrain-detail.md#per-node-splits)). No Surface reports rough Nodes yet, so today's ground is selected and drawn as before; W5e's channels come first.

**A net of rivers,** 71 of 600 m by 25 m and 160 of 120 m by 6 m within 400 km, on the dawn sample's ground, in Nodes selected over the whole body (calculated on the CPU, the sample's reach from high up):

| Height | No rivers | Rivers | 24 canyons, 500 m deep and 2 km wide |
| --- | --- | --- | --- |
| 1.7 m | 552 | 573 | 675 |
| 300 m | 516 | 531 | 639 |
| 5 km | 780 | 780 | 921 |
| 50 km | 654 | 654 | 759 |
| 400 km | 390 | 390 | 390 |

At 1080p on the full grid; at Low (360 lines, half grid) rivers add up to 5 % and canyons up to 28 %. While every river counted, however shallow, the same net added up to 41 %.

**Towards a canyon,** from 60 km to 1.5 km in 3,000 steps at 1080p, 300 points of its ground, drawn as the shader does: how far each lies from the ground, and its largest jump from one step to the next, in pixels (CPU).

| Canyon | One error per level: off, jump | Per Node: off, jump |
| --- | --- | --- |
| 500 m deep, 2 km wide | 1.5, 1.0 | 1.0, 0.8 |
| 100 m deep, 300 m wide | 3.3, 2.9 | 1.8, 0.9 |
| 200 m deep, 100 m wide | 38.6, 37.4 | 5.2, 3.1 |

**Today's ground costs what it did.** On an AMD integrated GPU (RDNA 2) at Low, 1280 × 720, world 12 from orbit, which draws the most terrain, alternating launches in the GPU's faster state: a Frame takes 15.74 and 15.75 ms against 15.74 and 15.75 on `main`, the depth pre-pass 1.45 ms in all. The first version cost 0.1 ms there, as every vertex carried the path for mixed edges, even behind a branch. So only the pipelines for changing ground have it.

**The picture is unchanged:** at the home's five stops and two of the body of Seed 47, at High and at Low, it differs from `main` by no more than `main` from itself.

**Terrain's pixel error under the Render Scale** ([#204](https://github.com/ShyRed/CaelithasEngine/issues/204)). A CPU probe compared counting rendered pixels, as built, with counting output pixels: 12 places a ground, at 1.7 m, 300 m and 5 km, 4,000 points each on the drawn triangles, and how far each lies from the ground, in output pixels at 1080p.

| Ground | Scale, grid | Nodes selected | 99 % within | Largest | Nodes by output pixels | 99 % within | Largest |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Dawn sample | 50 %, full | 485 | 0.46 | 0.97 | 485 | 0.46 | 0.97 |
| | 50 %, half | 667 | 0.75 | 1.5 | 1,555 | 0.47 | 1.1 |
| Body of Seed 47, coarse | 67 %, full | 528 | 0.16 | 0.72 | 739 | 0.14 | 0.36 |
| | 50 %, half | 1,748 | 0.18 | 0.54 | 5,366 | 0.11 | 0.29 |
| A rugged moon, 1,700 km | 67 %, full | 621 | 0.19 | 0.90 | 1,028 | 0.16 | 0.64 |
| | 50 %, half | 1,765 | 0.21 | 0.70 | 5,068 | 0.11 | 0.36 |

At 2160p the largest was 2.2 output pixels, on the dawn sample's half grid.
