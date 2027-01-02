# Terrain and noise

Status: noise, the terrain Surface and Surface Chunk generation built in M2 slice 14; the noise's Slang copy and float twin built in M3 slice 2; plates, drainage, rivers, Climate and Surface Classes built since (the Worlds phase, [planet-bake.md](planet-bake.md)) · Packages: `CaelithasEngine.Procedural` (noise, `TerrainSurface`), `CaelithasEngine.Universe` (`SurfaceChunkScheduler`, the selector's bounds cache)

Split out of [procedural.md](procedural.md); the Generator contract is in [generator-contract.md](generator-contract.md). This doc holds the height function of rocky bodies and how its Surface Chunks are made. The cube-sphere, Nodes and selection are in [universe-surfaces.md](universe-surfaces.md). Types: `GradientNoise`, `NoiseKey`, `Fbm`, `FloatNoise`, `NoiseProbe` (`CaelithasEngine.Procedural.Noise`); `TerrainRecipe`, `TerrainGenerator`, `TerrainSurface`, `CoarseSurface` (`…Procedural.Terrain`); `SurfaceChunkScheduler`, `SurfaceChunkOptions`, `ISurfaceChunkSink` (`…Universe.Surfaces`).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Noise | 3D gradient noise: Perlin's improved lattice (12 edge gradients, quintic fade) with its analytic gradient (Quilez) | Normals and bounds need derivatives, and these cost a few operations more; C²; ports exactly to a GPU ([research](../research/terrain-noise.md)) |
| Not OpenSimplex2 | CC0, but no derivatives, a 64-bit hash and a float reference | Kept as the fallback if the cubic lattice's axis artefacts show |
| Patent | Perlin's US 6,867,776 expired on 8 Jan 2022 | Neither Perlin-style nor simplex noise is encumbered |
| Hash | `pcg3d` (Jarzynski and Olano, MIT) on the cell's coordinates XOR a 96-bit `NoiseKey` | Counter-based: no table, no state; uint32 operations only, so a GPU twin picks the same gradients |
| Domain | Noise read at the unit direction times cells per unit | No seams at cube edges, no poles; a height is a pure function of direction |
| fBm | Lacunarity 2, gain ½; each octave its own key and an offset in [0, 1)³ | Offsets keep the octaves' zeros from lining up |
| Sea | One level from the Recipe, `SeaLevel` (0) of `Liquid` (water); null is a body without liquid, a level above `Relief` one without land | Both ends are ordinary Recipes ([body-recipes.md](body-recipes.md)) |
| Height | `BaseHeight + continents + detail`; continents are a few low-frequency octaves | A sum, so bounds add; plates, Stamps and the Bake come later ([planet-bake.md](planet-bake.md)) |
| Normals | Analytic: `n ∝ d − ∇ₜh / (R + h)` | A vertex shared by two Nodes gets one normal; no border reads |
| Bounds | Each layer sampled once at the Node's centre, the rest bounded by curvature | Conservative, shrinks with the Node, about one sample's cost |
| Bounds cost | The `DetailSelector` keeps each Node's bounding sphere between selections | Only Nodes it hasn't seen ask for bounds: some 10 to 20 a Frame while a camera moves, several hundred after a teleport (below) |
| Surface Chunk | 67² heights (65² plus a border), octahedral normals as two snorm16, exact ground points in double ([ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)) | A shared point has the same bits in every Node, so whatever is derived from it agrees along edges |
| Generation | `SurfaceChunkScheduler` on its own `StreamingScheduler`: below-normal threads, priority −distance, cancellable | Nearest first; never starves the tick |
| Integration | On the owner thread, at most 1 ms and 8 Surface Chunks per Frame | Terrain rendering uploads within it ([terrain-rendering.md](terrain-rendering.md)) |

## Noise

`GradientNoise.Sample(key, point, out gradient)` blends eight corner ramps `g · (p − corner)` by the quintic fade. The value is the same blend with or without the gradient, to the bit. Only `+ − × ÷` and floor are used, cell coordinates wrap at 2^32, and everything is `[Deterministic]` (CE0003).

**Bounds.** The worst case over every gradient choice is, per corner, the sum of the two largest components of the vector the gradient meets. A search over the cell (and over directions, for derivatives) finds the suprema, so they hold for any key:

| Bound | Supremum found | Constant | Where |
| --- | --- | --- | --- |
| Value | 1.03635 | `MaxValue` 1.04 | near (0.64, 0.5, 0.52) |
| Directional derivative | 3.75 | `MaxSlope` 3.76 | cell centre, along an axis |
| Second directional derivative | 14.47 | `MaxCurvature` 14.6 | near (0.4, 0.4, 0.5) |

They come from a random search refined by hill climbing, not a proof. A property test checks that the noise stays inside them and that its gradient matches central differences.

**Precision.** The CPU evaluates in double, up to 2^30 cells per radius (`TerrainGenerator.MaxCellsPerRadius`). The GPU copy and its C# float twin (`FloatNoise`) are exact only within ±2^23 cells, so a shader evaluates relative to a local origin. The Parity Probe (`NoiseProbe`) grades a GPU `Exact`, `Bounded` or `Failed` at start-up (`Renderer.NoiseParity`, 64 points) and nightly (4,096). It holds a GPU within 1e-5 of the double path for values and 1e-4 for gradients, plus a term for each octave's input rounding at large coordinates; it measured 9 to 19% of that on an RTX 5090. A periodic overload (`period` in cells) wraps the lattice for tileable textures.

## Terrain Surface

`TerrainGenerator` (Id `terrain`, Version 2: exact points instead of floats relative to an origin) checks the Recipe and returns a `TerrainSurface`. That is cheap: each octave's key and offset. Its output for golden tests is what the Surface builds: three Surface Chunks per Recipe, with their bounds and estimates. Default Recipe: 6,371 km; continents of 4 octaves from a 5,000 km cell and 3,000 m; detail of 16 octaves from a 100 km cell and 1,500 m, down to about 3 m. Heights stay within ±9.0 km (`TerrainSurface.Relief`).

- **`Bounds(node)`.** Every direction in a Node lies within the largest chord from its centre to a corner, since its edges are great circles. Per octave, `Fbm.Range` picks the tighter of two bounds:
  - the Taylor bound: the octave sampled at the centre, the summed gradient times the chord, plus `MaxCurvature · r² / 2`;
  - `MaxValue · amplitude`, without sampling.

  Coarse octaves are sampled; octaves finer than the Node are not. The range is padded by about one float ulp of the height (`|h| · 2⁻²³`, plus 1 nm), because chunk heights are floats. On the Bench camera it selects as many Nodes as the bare Bench sphere's ±2 % bounds: 3,999.
- **`Build(node, chunk)`.** The 67 × 67 directions continue `CubeSphere.LatticeDirection`'s exact fractions past the Node's edges. The border may cross a face edge; there the face's projection is extrapolated. Inner samples equal `Sample(LatticeDirection(...))` to the bit, and each point is the direction times the radius plus the height in double, so neighbours agree on shared edges.
- **`LevelError(level)`.** A bound on how far a level's drawn triangles lie from the ground, one per level from the Recipe's octaves, which selection compares with the pixel error ([terrain-detail.md](terrain-detail.md)). It is not part of the golden output.
- **`Estimate(node)`.** It takes a 3 × 3 grid of samples: the mean height, the share under the sea level as water, and albedo 0.25 for land or 0.06 for water by that share.
- **`SampleLiquid(direction)`, `BuildLiquid(node, samples)`.** The sea's level, kind and no flow, everywhere, under dry land too ([water.md](water.md#the-liquid-seam)). The Recipe writes `SeaLevel` and `Liquid` to its key only when they differ from the defaults, so older keys, goldens and Version 2 hold.

- **`SampleClass(direction)`.** None on this Surface; a generated body's ground says what covers it ([body-surface-classes.md](body-surface-classes.md#at-a-point)).

**The ground's drawn colours and plants stay tied to a level of 0,** at least until the Worlds phase's W7b, which replaces the rules for baked bodies. The ground shader's sea floor (below 0) and shore (4 to 40 m), the grass's copy of both and the far trees' lowest ground don't read the sea level. A body with another level, or with no liquid, has the right liquid but draws the wrong ground near 0 and near its shore.

Tested:
- golden Surface Chunk hashes for two Recipes, three chunks each, with their bounds and estimates, equal on Windows and Linux CI;
- a CsCheck property over Nodes at levels 0 to 24 of two Recipes: every lattice sample equals `Sample` and lies inside `Bounds`, and random points of the drawn triangles lie within `LevelError` of the ground;
- liquid shows exactly where the level is above the ground, by Node as by point, with the sea at 0, raised, over all land and absent; the liquid has golden hashes of its own;
- normals match the ground's finite-difference slope;
- every query allocates nothing.

**A generated body before its fine ground exists** is `CoarseSurface`: [coarse-ground.md](coarse-ground.md).

### Later stages

These come in later Versions, as a **Bake** per body, made while the game runs and cached in the Asset Cache ([planet-runtime.md](planet-runtime.md)). Everything that decides collision or gameplay stays CPU-deterministic. The output is a per-body **Body Map** (a coarse cube-sphere map at 6 × 256² and finer regions where someone goes, to be proven by a spike) plus pure noise and Stamp detail per Surface Chunk. The design is in [planet-bake.md](planet-bake.md); in short, the order is:

1. **Height:** Voronoi plates and large Stamps (craters, hotspot chains, old orogens) over the noise above.
2. **Climate:** annual temperature and precipitation, from flux, tilt, height and moisture transport ([climate-and-weather.md](climate-and-weather.md)).
3. **Drainage:** stream-power erosion and a flood on the Body Map, then a vector River Network and lakes, read through `RiverField` and exposed by `ISurface.SampleLiquid` ([water.md](water.md)).
4. **Biomes:** a table keyed by Climate's temperature and precipitation and by altitude, not by latitude. The Biome sets the Surface Class, the `MaterialId` and the Scatter rules.

Thermal erosion on the Body Map is dropped: a cell is about 10 km, so it would change nothing visible. GPU erosion may add Visual Output detail and never feeds heights or collision.

Each tier is a Surface of its own and answers `Estimate` for itself. Until a region is done, its Nodes draw coarse ground, which is never collided with or saved.

## Generation and Integration

`SurfaceChunkScheduler` owns a pool of `SurfaceChunkOptions.Chunks` buffers (64) and a `StreamingScheduler` with 2 below-normal threads. A buffer is 143.6 KB (heights, normals and double points; 89.8 KB with the float vertices before ADR 0025), so the pool takes 9.2 MB.

- `Request(node, distance)` queues a build at priority `−distance`. Asking again moves the request.
- The build is the request's decode stage. A worker gets only the Node and a buffer, and `ISurface.Build` is pure.
- `Cancel(node)` withdraws the request, whether queued, building or built. A cancelled Surface Chunk never reaches the sink. A cancelled build that is still running gives its buffer back once its `Cancelled` callback runs.
- `Integrate(sink)` hands finished chunks to an `ISurfaceChunkSink` until 1 ms (measured on a `TimeProvider`) or 8 chunks. The budget must be above zero, and the first chunk of a call always fits. A sink that throws still gets its buffer back, and the exception reaches the caller.
- A build that throws is logged once, at Error, and its Node is not built again: `Request` returns false and `HasFailed` is true until `Cancel` forgets the failure. `Stats` shows the underlying `StreamingScheduler`'s counts.

All members belong to the owner thread, and requesting, cancelling and integrating allocate nothing. Tests cover:

- nearest-first order, with a request moved while queued;
- cancels in all three states, with every buffer returned;
- a build or sink that throws, with the buffer returned and the failed Node built once;
- the budget, on a fake clock;
- zero allocation.

## Selection budget

Slice 13's 0.2 ms budget for `Surface.Select20Levels` had about 2 % headroom, with a Bench sphere whose `Bounds` cost almost nothing. A terrain `Bounds` costs 0.53 µs, because it samples about 20 octaves with gradients. About 5,300 Nodes are visited per selection, so an uncached selection took 1.69 ms.

The fix is the cache in [universe-surfaces.md](universe-surfaces.md#selection), not culling. A camera then pays only for Nodes it has not seen, so the cost depends on its speed. A steady camera takes 162 µs. One moving 20 m per Frame takes about 220 µs, which is over budget. A teleport takes 1.6 ms. Horizon and frustum demotion remain open there.

## Costs

Bench `--compare origin/main`, 3 alternating rounds, on a machine shared with other builds. `Universe.ConvertTick1000` read about 20 % slower than its documented speed.

| Benchmark | Median | Allocated |
| --- | --- | --- |
| `Surface.Select20Levels`, terrain, cached (main: bare sphere, uncached) | 162 µs (main 191 µs) | 0 B |
| `Surface.Select20LevelsBare` (cached) | 159 µs | 0 B |
| `Surface.SelectMoving` (20 m per Frame; later, plain run) | 223 µs | 0 B |
| `Surface.SelectAfterTeleport` (nothing cached) | 1.60 ms | 0 B |
| `Surface.BuildChunk` (67² samples, 20 octaves) | 3.41 ms | 0 B |
| `Surface.TerrainBounds` | 533 ns | 0 B |

`Surface.SelectMoving` was added after the review, in a plain run where the cached selection read 176 µs and the teleport 1.73 ms. A Surface Chunk costs about 0.76 µs per sample, about 38 ns per octave with its gradient. Two threads build about 580 Surface Chunks a second.

## Gotchas

- A fresh selector, or one switched to another Surface, pays the full 1.6 ms once. Keep one selector per Surface.
- The noise bounds are measured suprema with a margin. Changing the gradients or the fade means searching again.
- Heights are floats in a Surface Chunk and doubles in `Sample`. `Bounds` covers both.
- `StreamingScheduler.Dispose` runs what is still queued. `SurfaceChunkScheduler.Dispose` cancels everything first.

## Open questions

- Quilez's erosion-like fBm divides each octave by the slope so far. Bounding it needs per-octave slope bounds.
- Do the cubic lattice's axis artefacts show along the body's axes? If so, rotate the octaves or fall back to OpenSimplex2.
- After a teleport the first selection takes 1.6 ms. Should the cache warm over several Frames instead, with selection refining no deeper than its cache can answer?
- Build time is 3.4 ms per Surface Chunk. A far Node must still sample every octave, or neighbours disagree. Could a Generation thread reuse the parent's coarse octaves?

## Sources

[terrain-noise.md](../research/terrain-noise.md) (OpenSimplex2, Quilez, the patent, `pcg3d`, Perlin 2002) · [cube-sphere-lod.md](../research/cube-sphere-lod.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [PCG3D](https://github.com/markjarzynski/PCG3D) (MIT, restated, notice shipped) · Cigolle et al. JCGT 2014 (octahedral normals)
