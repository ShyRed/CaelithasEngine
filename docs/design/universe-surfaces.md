# Surfaces: cube-sphere, Nodes and Detail Levels

Status: built in M2 slice 13 (mapping, Nodes, selection, balancing); the terrain Surface is slice 14, its rendering slice 15 · Package: `CaelithasEngine.Universe` (headless; depends on Core only)

Split out of [universe.md](universe.md), which covers the Surface seam's place in an Orbital Body. This doc holds the geometry every Surface shares: how a direction maps to a cube face, how Nodes are named and find their neighbours, and how a camera picks the Nodes to draw. Types, in `CaelithasEngine.Universe.Surfaces`: `ISurface`, `CubeSphere`, `NodeId`, `NodeEdges`, `HeightRange`, `NodeBounds`, `SurfaceChunk`, `SurfaceEstimate`, `SurfaceSample`, `DetailView`, `DetailSelector`, `SelectedNode`.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Mapping | S2's six faces (0 to 5: +X, +Y, +Z, −X, −Y, −Z) and its quadratic projection, in direction space | Nodes of one level differ in area by at most 2.08×; only `+ − × ÷ √`, so it is exact on every machine (ADR 0006). The tangent projection needs `atan` ([research](../research/cube-sphere-lod.md#5-s2-face-maths)) |
| Seams | One canonical route for every vertex (below), no owner table | Shared edge and corner vertices are bit-identical from every Node and face |
| Node | `NodeId(face, level, x, y)`, levels 0 to 30 | S2's leaf level: about 1 cm on an Earth-sized body |
| Neighbours | Step one Node past the edge on the integer lattice, fold that square onto the face crossed into, read its position there (S2's method) | Exact at every level; no 6 × 4 rotation table |
| Bounds | `ISurface.Bounds` returns only a `HeightRange`; `CubeSphere.Bounds` turns it into a sphere | The geometry is the same for every Surface, and the selector reuses each parent's corner directions |
| Selection | Screen-space error in double: a Node splits while `error · scale / d > PixelError`, `d` its bounding sphere's distance | Error halves per level, so ranges double per level, as in CDLOD |
| Balancing | A Node splits only if all four Nodes of its level beside it exist | Neighbours differ by at most one level everywhere, at a few operations per Node and no search |
| Cracks | Each `SelectedNode` flags edges facing coarser and finer Nodes | The renderer snaps odd vertices on coarser edges fully and keeps finer edges unmorphed: watertight whatever the morph distances |
| Morph | The last 25 % of each level's range (`DetailView.MorphStart`, `MorphEnd`), by 3D distance | Inside CDLOD's 15 to 30 % ([research](../research/cube-sphere-lod.md#1-cdlod-ranges-and-morph)) |
| Culling | None in selection: the result always covers the sphere once | The renderer culls; streaming demotes Nodes out of view rather than dropping them |

## Mapping and the canonical route

Face coordinates `(s, t)` run 0 to 1. S2's quadratic projection bends them to cube coordinates `u, v` in −1 to 1, S2's face table places those on the cube, and the result is normalised. `CubeSphere.LatticeDirection(node, i, j, quads)` is vertex `(i, j)` of a Node's `quads × quads` grid. The route that makes shared vertices identical:

1. A lattice index becomes `s = (x · quads + i) / (quads · 2^level)`. Numerator and denominator are exact and the denominator is a power of two, so `s` is an exact binary fraction, the same from any level.
2. Across a face edge, the shared coordinate is `s` on one face and `s` or `1 − s` on the other, both exact. The projection's lower branch is its upper branch at `1 − s` negated, and IEEE rounding keeps that negation exact.
3. The face table only permutes and negates, so both faces hold the same three magnitudes. The length sums them in x, y, z order.
4. Adding `+0.0` makes negative zeros positive.

`CubeSphere.FaceOf` breaks an exact tie between axes towards the lower axis, unlike S2; only directions exactly on a face edge are affected. A property test checks 20,000 random Node edges on all faces and levels 0 to 20, and all 8 cube corners, bit for bit. Without step 4 it fails.

## Selection

`DetailSelector.Select(surface, view)` walks the six face quadtrees level by level and returns the leaves, coarsest first. A Node's geometric error is its nominal vertex spacing, `NodeError = (π/2) · radius / (64 · 2^level)`, a proxy that is exact for no terrain and conservative for most. `DetailView.Perspective` sets the projection scale to `viewportHeight / (2 tan(fov / 2))` with `DetMath`.

- **Balancing.** Each Node keeps its four same-level neighbours' indices, derived from its parent's in constant time. A Node splits only if all four exist. Its children then border Nodes at most one level coarser. A finer Node beside a coarse one would need its own neighbour inside the coarse one, which does not exist.
- **When balancing acts.** With honest bounds that shrink with the Node, screen-space error alone comes out balanced only at small pixel errors: up to about 8 px at 1080p and 60°. There, every level's range is several Nodes wide (CDLOD's condition). At 32 px and more the ranges shrink to about a Node, and the rule holds back hundreds of Nodes per selection. It also acts wherever bounds jump between neighbours, such as at a peak's Node. The property test covers 3 to 64 px and a 50 km spike in the bounds, and it fails if the rule is removed.
- **Morph safety.** At 1080p, a 60° field of view and up to 4 px of error, every selected Node's farthest point lies inside the coarser level's `MorphStart`. This is CDLOD's safe condition. It is measured at 0.94 of the limit and asserted by the property test. At 6 px it reaches 1.09: the morph bands overlap, and the edge flags still close every crack.
- **Capacity.** The selector owns its scratch, sized once. When a level would not fit, no Node of that level splits and `Truncated` is set. The result still covers the sphere once and is balanced.

## Costs

`Surface.Select20Levels` in Bench, Ryzen 7 9800X3D: 195 µs and 0 B per selection. The case is a camera 2 m above a 6,000 km body, 1080p, 60°, 4 px, levels to 20, and the whole sphere: 3,675 Nodes, about 190 per level. Halving the pixel error quadruples the Nodes. A selection computes 5 new directions per split Node, from the parent's cached corners. `Universe.ConvertTick1000` read 2.46 to 2.50 µs in the same runs, its documented speed, so the machine was not loaded.

## Threading

`DetailSelector` belongs to one thread, typically the render thread. `ISurface` members are pure and may run on any thread at once; selection calls `Bounds` for every Node it visits, so it must be cheap.

## Gotchas

- CsCheck samples run on many threads: a test that shares one selector across samples breaks its scratch. Make one per sample.
- `Bounds` must shrink with the Node. A Surface that returns the whole body's relief for every Node refines far too much, and balancing then has to hold it back.

## Open questions

- Frustum or horizon demotion inside selection would cut the Nodes about threefold. It must keep the whole-sphere cover and be written as a split rule, so balancing stays exact. It is likely needed before slice 14: the Bench Surface's `Bounds` costs almost nothing, but a terrain `Bounds` at about 20 ns over about 4,900 calls adds about 100 µs and breaks the 0.2 ms budget. Bench does not run in CI, so nothing enforces that budget yet.
- Should `ISurface` report a per-Node geometric error, so a plain refines less than a mountain range?

## Sources

[cube-sphere-lod.md](../research/cube-sphere-lod.md) (CDLOD ranges, morph and the safe condition; S2 faces, projection, S2 cell numbering and neighbours) · [cube-sphere-terrain.md](../research/cube-sphere-terrain.md) (mappings compared, LOD schemes, budgets) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [S2 geometry](https://github.com/google/s2geometry) (Apache-2.0; formulas restated, no code copied) · [CDLOD](https://github.com/fstrugar/CDLOD) (MIT; method only)
