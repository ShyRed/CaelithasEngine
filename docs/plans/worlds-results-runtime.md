# Worlds results: generating a body during play

What the runtime lane of the [Worlds phase](worlds.md) built and measured. The briefs are in [worlds-sessions-runtime.md](worlds-sessions-runtime.md).

## W2a. The Body Map and its tiers

**Built,** headless, in `CaelithasEngine.Procedural.Bodies`; nothing uses it yet:

- **For games and stages:** `BodyGrid`, `BodyLayer<T>`, `BodyMap` with its bytes for the Asset Cache, and `BodyField` for smooth reads and a Node's lowest and highest value.
- **Inside the engine:** `BakeRegions` cuts a body into regions and mixes their solves by [ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md)'s numbers. `BakedRegion` is the result.
- **A region needn't wait for all nine solves.** A Node's ground is given out once the one to four solves it needs are there, and its bits never change after that. Cells that aren't final are NaN. When a solve arrives, a new region object is made.
- **A finished region holds 8 rows beyond its edge,** so it alone answers for its Nodes, border samples included.

**The read is smooth.** Worst case for any cell values, worked out from the weights at 12,000 places each around corners, along edges and anywhere, at 16, 64 and 1,024 cells a face. The unit is the range of the cells around and the length of a cell at a cube corner, where cells are smallest:

| | Worst | The tests allow |
| --- | --- | --- |
| Slope | 1.28 a cell | – |
| Change of slope over a small step | 7.4 a cell, per cell of the step | 10 |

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
