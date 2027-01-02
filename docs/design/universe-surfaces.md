# Surfaces: cube-sphere, Nodes and Detail Levels

Status: built in M2 slice 13 (mapping, Nodes, selection, balancing); the terrain Surface (slice 14) and its rendering (slice 15) built since · Package: `CaelithasEngine.Universe` (headless; depends on Core only)

Split out of [universe.md](universe.md), which covers the Surface seam's place in an Orbital Body. This doc holds the geometry every Surface shares: how a direction maps to a cube face, how Nodes are named and find their neighbours, and how a camera picks the Nodes to draw. Types, in `CaelithasEngine.Universe.Surfaces`: `ISurface`, `CubeSphere`, `NodeId`, `NodeEdges`, `HeightRange`, `NodeBounds`, `SurfaceChunk`, `SurfaceEstimate`, `SurfaceSample`, `LiquidSample`, `LiquidKind`, `DetailView`, `DetailSelector`, `SelectedNode`, and slice 14's `SurfaceChunkScheduler`, `SurfaceChunkOptions` and `ISurfaceChunkSink`. The terrain Surface and its noise are in [terrain.md](terrain.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Mapping | S2's six faces (0 to 5: +X, +Y, +Z, −X, −Y, −Z) and its quadratic projection, in direction space | Nodes of one level differ in area by at most 2.08×; only `+ − × ÷ √`, so it is exact on every machine (ADR 0006). The tangent projection needs `atan` ([research](../research/cube-sphere-lod.md#5-s2-face-maths)) |
| Seams | One canonical route for every vertex (below), no owner table | Shared edge and corner vertices are bit-identical from every Node and face |
| Node | `NodeId(face, level, x, y)`, levels 0 to 30 | S2's leaf level: about 1 cm on an Earth-sized body |
| Neighbours | Step one Node past the edge on the integer lattice, fold that square onto the face crossed into, read its position there (S2's method) | Exact at every level; no 6 × 4 rotation table |
| Bounds | `ISurface.Bounds` returns only a `HeightRange`; `CubeSphere.Bounds` turns it into a sphere | The geometry is the same for every Surface, and the selector reuses each parent's corner directions |
| Selection | A Node splits while its bounding sphere is within its level's reach: `max(side, min(LevelError / PixelError, spacing / LeastSpacing) · scale)`, down to `FinestLevel` ([terrain-detail.md](terrain-detail.md)) | The side floor keeps every range wider than its Nodes, as balancing and CDLOD need, and on smooth ground it sets the reach at every level; rough ground widens it by its error, and the error caps the depth ([terrain-detail.md](terrain-detail.md#what-drives-selection)) |
| Balancing | A Node splits only if all four Nodes of its level beside it exist | Neighbours differ by at most one level everywhere, at a few operations per Node and no search |
| Cracks | Each `SelectedNode` flags edges facing coarser and finer Nodes, and those facing a Node of its level that ends its morph elsewhere, with the range both take | The renderer snaps odd vertices on coarser edges fully and keeps finer edges unmorphed: watertight whatever the morph distances |
| Morph | The last 25 % of a Node's range (`SelectedNode.MorphEnd`: its level's, on ordinary ground), by 3D distance | Inside CDLOD's 15 to 30 % ([research](../research/cube-sphere-lod.md#1-cdlod-ranges-and-morph)) |
| Culling | None in selection: the result always covers the sphere once | The renderer culls; streaming demotes Nodes out of view rather than dropping them |
| Bounds cache | The selector keeps each Node's bounding sphere between selections: four-way, four times its capacity, per Surface | A terrain `Bounds` samples noise (0.5 µs); a moving camera meets few new Nodes per Frame |
| Surface Chunk | Heights, octahedral normals (two snorm16) and exact ground points in double, each 67² with the border ([ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)) | Shared points identical in every Node; consumers encode them for their own precision |
| Generation | `SurfaceChunkScheduler`: nearest first on below-normal threads, cancellable, at most 1 ms and 8 Surface Chunks integrated per Frame | Slice 7's priority queue; never starves the tick |

## Mapping and the canonical route

Face coordinates `(s, t)` run 0 to 1. S2's quadratic projection bends them to cube coordinates `u, v` in −1 to 1, S2's face table places those on the cube, and the result is normalised. `CubeSphere.LatticeDirection(node, i, j, quads)` is vertex `(i, j)` of a Node's `quads × quads` grid. The route that makes shared vertices identical:

1. A lattice index becomes `s = (x · quads + i) / (quads · 2^level)`. Numerator and denominator are exact and the denominator is a power of two, so `s` is an exact binary fraction, the same from any level.
2. Across a face edge, the shared coordinate is `s` on one face and `s` or `1 − s` on the other, both exact. The projection's lower branch is its upper branch at `1 − s` negated, and IEEE rounding keeps that negation exact.
3. The face table only permutes and negates, so both faces hold the same three magnitudes. The length sums them in x, y, z order.
4. Adding `+0.0` makes negative zeros positive.

`CubeSphere.FaceOf` breaks an exact tie between axes towards the lower axis, unlike S2; only directions exactly on a face edge are affected. A property test checks 20,000 random Node edges on all faces and levels 0 to 20, and all 8 cube corners, bit for bit. Without step 4 it fails.

## Selection

`DetailSelector.Select(surface, view)` walks the six face quadtrees level by level and returns the leaves, coarsest first. A level's geometric error is `ISurface.LevelError`, a bound on how far its drawn grid lies from the ground; a Surface that measures none keeps the nominal vertex spacing, `DetailView.Spacing = (π/2) · radius / (64 · 2^level)`. A Node splits while the camera is within `DetailView.Reach` of its bounding sphere, at least one Node side, and only down to `DetailView.FinestLevel`, which one `Sample` below the camera decides ([terrain-detail.md](terrain-detail.md)). A Node whose own ground is rougher (`ISurface.NodeError`) splits from farther away and deeper, and those around it as far as balancing needs ([per-Node splits](terrain-detail.md#per-node-splits)). `DetailView.Perspective` sets the projection scale to `viewportHeight / (2 tan(fov / 2))` with `DetMath`.

- **Balancing.** Each Node keeps its four same-level neighbours' indices, derived from its parent's in constant time. A Node splits only if all four exist. Its children then border Nodes at most one level coarser. A finer Node beside a coarse one would need its own neighbour inside the coarse one, which does not exist.
- **When balancing acts.** Balancing refines under the camera only while each level's range is wider than about 0.8 of its Nodes' side, since the neighbours' parents must split too. Error alone shrinks fourfold per level on smooth ground and stalls there, so `DetailView.MinReach` floors every range at one side. The rule also acts wherever bounds jump between neighbours, such as at a peak's Node. The property test covers 3 to 64 px and a 50 km spike in the bounds, and it fails if the rule is removed. It also fails if the floor is removed: the Node under the camera then stops short of `FinestLevel`.
- **Liquid counts as ground.** What is seen of a Node is the higher of its ground (`Bounds`) and its liquid (`LiquidBounds`), so its sphere holds that; a camera under the liquid's level gets the ground alone, and crossing the level drops the bounds cache. Over a deep ocean the ground's sphere would lie kilometres under the water the camera sees ([water.md](water.md)).
- **Morph safety.** At 1080p, a 60° field of view and up to 4 px of spacing error, every selected Node's farthest point lies inside the coarser level's `MorphStart`. This is CDLOD's safe condition, asserted by the property test. Wider ranges than that are not safe: at 6 px of spacing, and wherever the side floor sets the range, a splitting Node's far vertices may still be morphing. The edge flags still close every crack, and the pop is at most the coarser level's error at 3/4 of its range ([terrain-detail.md](terrain-detail.md#node-counts-and-pops)).
- **Bounds cache.** Each Node's bounding sphere is kept between selections in a four-way set-associative cache of four times the capacity (1.8 MB at 8,192), the least recently used way replaced, keyed by Node and stale once the Surface instance changes. Only the reference invalidates it: a Surface whose heights could change in place would need a version stamp in the key. `ISurface` is pure, so the cache never changes what is selected; the property test selects once from elsewhere, swaps Surfaces, and compares with a fresh selector. A hit also skips the sphere's maths, so the bare Bench sphere got faster too.
- **Gate.** An `IDetailGate` passed to `Select` is asked about each Node that error would split and whose neighbours exist, with its bounding sphere; a refusal works like the error test failing, so the result stays balanced. Terrain rendering's streamer refuses until a Node's four children are resident ([terrain-streaming.md](terrain-streaming.md#streaming)).
- **Capacity.** The selector owns its scratch, sized once. When a level would not fit, no Node of that level splits and `Truncated` is set. The result still covers the sphere once and is balanced.

## Costs

`Surface.Select20Levels` in Bench: a camera 2 m above a 6,000 km body, 1080p, 60°, 4 px, levels to 20, the whole sphere. Slice 13 measured 195 µs and 0 B for 3,675 Nodes on a Ryzen 7 9800X3D, with a Bench sphere whose bounds cost almost nothing. Slice 14 runs it on the terrain Surface (3,999 Nodes, about 5,300 visited): 1.69 ms uncached, 162 µs with a steady camera against main's 191 µs in alternating runs, about 220 µs with a camera moving 20 m per Frame, and 1.60 ms after a teleport, when nothing is cached ([terrain.md](terrain.md#costs)). Halving the pixel error quadruples the Nodes. A selection computes 5 new directions per split Node, from the parent's cached corners.

## Generation

`SurfaceChunkScheduler` builds one Surface's Chunks on its own `StreamingScheduler` (2 below-normal threads), at priority `−distance`, so the nearest Node runs first and a repeated request moves. Its owner requests and cancels as selection changes and calls `Integrate(sink)` once per Frame. A cancelled Node, queued, building or built, never reaches the sink. Each request holds one of 64 buffers until it is integrated or its build ends. Requesting, cancelling and integrating allocate nothing. A build that throws is logged once and not retried until its Node is cancelled.

## Threading

`DetailSelector` and `SurfaceChunkScheduler` belong to one thread, typically the render thread. `ISurface` members are pure and may run on any thread at once. Selection calls `Bounds` for every Node it visits that its cache does not hold, and Generation threads call `Build`.

## Gotchas

- CsCheck samples run on many threads: a test that shares one selector across samples breaks its scratch. Make one per sample.
- One selector per Surface: switching Surfaces drops the bounds cache, and the next selection pays every `Bounds` again.
- `Bounds` must shrink with the Node. A Surface that returns the whole body's relief for every Node refines far too much, and balancing then has to hold it back.

## Open questions

- Frustum or horizon demotion inside selection would cut the Nodes about threefold. It must keep the whole-sphere cover and be written as a split rule, so balancing stays exact. Slice 14 met the budget with the bounds cache instead, but only for a steady camera: a fast one costs about 220 µs and a teleport 1.6 ms. Bench does not run in CI, so nothing enforces the budget.
- `NodeError` is never less than the level's. Letting it be would draw plains with fewer Nodes than mountains, but changes the picture.

## Sources

[cube-sphere-lod.md](../research/cube-sphere-lod.md) (CDLOD ranges, morph and the safe condition; S2 faces, projection, S2 cell numbering and neighbours) · [cube-sphere-terrain.md](../research/cube-sphere-terrain.md) (mappings compared, LOD schemes, budgets) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [S2 geometry](https://github.com/google/s2geometry) (Apache-2.0; formulas restated, no code copied) · [CDLOD](https://github.com/fstrugar/CDLOD) (MIT; method only)
