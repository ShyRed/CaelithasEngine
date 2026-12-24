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
