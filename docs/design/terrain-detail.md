# Terrain detail: measured error

Status: built after M3 slice 23's forest review (brief A1) · Packages: `CaelithasEngine.Universe` (`ISurface.LevelError`, `NodeError`, `DetailView.Reach`, `NodeReach`, `FinestLevel`, `ContactLevel`, `CubeSphere.FaceStretch`, `FaceBend`), `CaelithasEngine.Procedural` (`TerrainSurface.LevelError`, `SurfaceScatter.LevelFor`), `CaelithasEngine.Rendering` (`TerrainOptions.ContactLevel`)

How far a terrain Node may be from the camera before it splits. Selection and balancing are in [universe-surfaces.md](universe-surfaces.md#selection), the morph and Skirts in [terrain-rendering.md](terrain-rendering.md), streaming in [terrain-streaming.md](terrain-streaming.md). Research: [forest-review-terrain.md](../research/forest-review-terrain.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Error | A level's error is `ISurface.LevelError(level)`: a bound on how far its drawn grid lies from the ground. Before, it was the nominal vertex spacing, `DetailView.Spacing` | Flat ground refined like rough ground: level 17 was within 1 mm of the dawn sample's ground, yet level 20 was drawn within 38 m of the eye |
| Per level | One value per level for the body as a whole, from the Recipe's noise spectrum | Ground is about as rough everywhere, and same-level neighbours then morph alike |
| Per Node | Where a Node's ground is rougher, `ISurface.NodeError` says so, and it splits from farther away ([below](#per-node-splits)) | One value per level would refine the whole planet for a river's channel |
| Reach | A Node splits while the camera is within `max(MinReach · side, LevelError · scale / PixelError)` of its bounds; `MinReach` is one Node side | Balancing needs every level's range wider than its Nodes (about 0.8 sides). With error alone, which falls fourfold per level, refinement stopped at level 4 |
| Least spacing | A Node whose points lie under 2 pixels apart stays whole, whatever its level's error (`DetailView.LeastSpacing`); `MinReach` goes before it | The error is one bound for the whole body, from its steepest place. On a small rugged moon from orbit it asked for 762,000 triangles of about a pixel, 33 ms on an AMD integrated GPU (RDNA 2) at Low, 1280 × 720; now 278,000 and 25 ms. At High that picture is the same to the bit; at Low, whose half grid leaves triangles of up to 4 render pixels, its finest relief is slightly softer |
| From high up | `TerrainOptions.HighReach` multiplies `MinReach`: 1 by default, 2 in the sample. It grows from 3 km over the ground in proportion to the height (W1c) | From orbit the floor decides every level and leaves an angular, shifting coast. A floor that fell faster than the height would coarsen the ground on the way down. Every range costs triangles a pixel or two wide ([measured](../plans/worlds-results-orbit.md)) |
| Depth | `DetailView.FinestLevel`: the coarsest level whose error shows within the pixel error at the camera's clearance over the ground below it | With the floor, the side term refines to the deepest level allowed; the error decides how deep that is |
| Contact | `FinestLevel` is always at least `ContactLevel`, by default the Scatter's placing level (`SurfaceScatter.LevelFor`, 17 on an Earth-sized body); a level still splits only within its reach | Objects stand on level-17 triangles. Level 17 is drawn only within about 150 m of the camera; farther out an object's gap to the drawn ground is bounded only by the pixel error or the least spacing |
| Default | 8 px stays | The goal is fewer triangles at the same look, not a looser threshold |
| Skirts | Keep one vertex spacing of depth | They cover T-junction gaps, which the spacing sizes |

## What drives selection

On the dawn sample's ground at 8 px and 1080p, the floor sets every level's reach: one Node side is 1.3 to 2.9 times the error's reach at levels 0 to 11, 5.8 times at level 12 and 187 times at level 17. So there the rule is the spacing rule at about 14.6 px (a 64th of the projection scale) with depth capped at level 17, where `FinestLevel` lands on the contact level. The error term decides only on rough or mixed bodies, and per level: a flat meadow and a rough slope on one body are still triangulated alike. Per-Node splits separate only ground much rougher than the rest, never smoother ground.

## The bound

`TerrainSurface.LevelError` comes from Taylor's bound on the drawn triangle against the ground at the same face coordinates. Its terms:

- **The bound.** `ρ²/2 · max |S''|` along a line, where `ρ` is half a quad's diagonal in face coordinates and `S = (R + h) · d`.
- **Its parts.** `S` is a sum: `(R + BaseHeight) · d` plus one `hₖ · d` per noise octave. Each octave adds its Taylor term or `2 · MaxValue · Aₖ`, its values' range, whichever is smaller. Octaves finer than the grid add their whole range. Coarse ones fall fourfold per level.
- **The projection's derivatives.** `CubeSphere.FaceStretch` (1.73) and `FaceBend` (3.4) bound them.
- **Coarse ground** (`CoarseSurface`) adds the map's own term, and the noise's terms in their product with its strength ([coarse-ground.md](../research/coarse-ground.md#how-far-a-drawn-grid-lies-from-it)). Its steepest place sets the error of the whole body: about a third more Nodes near the ground than on the dawn sample's ([counts](../plans/worlds-results-runtime.md#w2c-ground-from-the-coarse-map)).
- **Its inputs are estimates.** Taylor's step is exact, but the noise's `MaxSlope` and `MaxCurvature` come from a hill-climb, and the two projection bounds from finite differences. The property test below is what shows the bound holds.

A CPU probe near the dawn sample's start compared the bound with the largest deviation of 27,000 random points on each level's triangles. Found over bound was 0.17 at level 12 (0.64 of 3.9 m), 0.16 at 14, 0.17 at 16, 0.10 at 17 (0.39 of 3.8 mm) and 0.08 at 20.

Rougher Recipes: 0.13 to 0.19. The bound is 5 to 14 times what was found, because the noise rarely reaches its worst slope and curvature together. A chunk's own second differences (`max |Δ²| / 8`) tracked it within 20 %, so a measured table could cut it further.

## The half grid

At every second row and column (`TerrainGrid.Half`) a Node draws the triangles of the level above it, so its ground lies about four times as far off. `TerrainStreamer` keeps both promises, but where the least spacing decides: there the error may show more than the pixel error, by its bound.

- **Contact:** the contact level and `MaxLevel` go one deeper, as level 18's half grid is level 17's full one. It reaches half as far. On an Earth-sized body level 18 starts to morph at about 57 m, where level 17 does at about 115 m on the full grid. Past that an object's gap is bounded by the pixel error alone, in pixels of the render size, not the output's.
- **Error:** selection and eviction weigh a level at a quarter of the pixel error. On the dawn sample the floor still decides every reach at 1280 × 720 output and 50 % (calculated: the error's reach is at most 0.94 of the floor's). At 1080p output it decides at some levels, up to 1.4 times the floor, and at 2160p up to 2.8 times, so more Nodes draw there and the saving shrinks.

## Under the Render Scale

The pixel error and the least spacing count **rendered** pixels, so at a 50 % Render Scale they are twice as large in the output ([#204](https://github.com/ShyRed/CaelithasEngine/issues/204)). Measured, the drawn ground still lies at most 1.5 output pixels off at 1080p and 2.2 at 2160p, 99 % of it within one ([W2h](../plans/worlds-results-node-splits.md)). Counting output pixels would cost up to three times the Nodes on the setting for the weakest GPUs, for less than a pixel. So the rule stays.

## Node counts and pops

The same probe ran the selector's rule over the whole sphere at 1080p, 60° and 8 px, 1.7 m above the dawn sample's ground:

| Rule | Nodes | Within 2 km | Finest level |
| --- | --- | --- | --- |
| Spacing (before) | 1,638 | 588 | 20 |
| Error alone | 39 | 3 | 4 (balancing stalls) |
| Error, floor 1 side (built) | 654 | 192 | 17 |

On a Recipe of 16 detail octaves down to 3 m, the rule refines to level 19 under the eye: 708 Nodes against 1,602.

The probe also walked 60 m along the ground in steps of 0.5 m and 0.125 m, 1.7 m up, and took each step's largest change in the projected position of 3,000 fixed ground points, drawn as the shader does, net of the camera's own motion. It was 0.000 px on the dawn sample (0.001 before), 0.15 on 16 octaves to 3 m (0.009) and 0.92 on 18 octaves to 0.2 m, 3 km high (0.18), about as at a spacing of 16 px.

Jumps did not shrink with the step, so they are pops, not morph. A Node splits while its far vertices are still morphing: with the floor at one side, CDLOD's safe condition fails, as it already did under the spacing rule at 6 px. Each pop is at most the coarser level's deviation, seen from 3/4 of its range: up to the pixel error in the bound's terms (4/3 of it at most), and a tenth to a fifth of that in deviation found. On the sample's ground it is far below a pixel. The probe was not committed; rerun it with this method after a change to the reach or the morph.

**At both grids** ([#410](https://github.com/ShyRed/CaelithasEngine/issues/410)), at Low's 360 rendered lines, selected as `TerrainStreamer` does it, over sixteen walks a ground: the half grid's largest hand-over is 0.11 to 0.45 rendered pixels, mostly 2 to 3 times the full grid's (0.02 to 0.55).

- **The one jump past a pixel is the pool's.** On the roughest ground, 18 octaves to 0.2 m and 3 km high, the half grid asks for about 2,600 slots, where the full one asks for 1,240. In 2 of the 16 walks the sample's pool of 2,048 ran short on the way, and `TerrainStreamer` then took the deepest level away in one Frame: 3.5 and 2.1 pixels within 10 m of the eye. With 4,096 slots the largest pop there is 0.18.
- **The sample's ground uses 890 slots,** so the game does not show it. A game with such ground at `TerrainGrid.Half` needs some 3,500 [calc], since Nodes split farther out of view too ([why](terrain-streaming.md#out-of-view)) (`TerrainOptions.PoolSlots`, 0.1 MB each; [#424](https://github.com/ShyRed/CaelithasEngine/issues/424)).

## GPU

Measured error against the spacing rule before it, on the dawn sample's ground (RTX 5090, 1080p, 1.7 m up, 8 px, settled): 55 % fewer triangles in view (1.9M against 4.1 to 4.3M), 46 % fewer shadow casters, and about half the terrain's time in the Views pass (0.54 to 0.75 ms against 1.16 to 1.29 ms).

## Tests

- **Universe:** `DetailSelectorTests`' property covers 3 to 64 px. Every selected Node lies beyond its level's reach unless balancing holds it back. The Node under the camera reaches `FinestLevel` or lies beyond its reach, which fails with `MinReach` 0. CDLOD's safe condition holds at up to 4 px.
- **Procedural:** `TerrainSurfaceTests` puts 64 random points of random triangles within `LevelError` of `Sample`, on Nodes at levels 0 to 24 of two Recipes.
- **Per Node:** the selection property has ground with one trench of random depth, width and place as a row, and so has the property that Nodes draw a shared edge with the same bits. A `Gpu` test holds the shader to its CPU mirror around a trench.
- **Rendering:** streaming settles with every drawn Node beyond its reach, and eviction gives up the Node least wanted, its reach over its distance. With a 100-slot pool, selection sheds levels yet still reaches the finest level it keeps under the camera.

## Gotchas

- A Surface that does not override `LevelError` keeps the spacing. That is conservative, and still floored at one Node side.
- **Known limit: small Views.** The floor does not scale with the window, and cannot drop below the 0.8 sides balancing needs. A quad near its level's reach shows at most a 64th of the projection scale: 14.6 px at 1080p and 60°, 3.9 px at 288 px high. A small View therefore draws about as many Nodes as a large one: a 160 px View over-refines about threefold, and at a cube corner wants about 900 slots. Wireframe lines run together unless that 64th is about 20 px, so the wireframe golden looks through a 24° lens.
- A full Tile Pool coarsens the error and the floor together, the floor down to 0.85 sides. Past that, each coarsening step sheds the deepest level selection goes to, up to eight times the pixel error (`TerrainStreamer`). The ground under the camera then draws coarser than the Scatter's level, and objects may float or sink, but refinement still reaches the depth kept.
- **Known limit: a full Tile Pool and rough ground.** The levels a short pool sheds count from `FinestLevel`. High over ground with channels, their Nodes are deeper than that, so the first step sheds all of that at once, and where they took a third of the pool the scale may swing: none, all, none.
- `FinestLevel` samples the ground below the camera once a selection. A cliff beside a camera standing on flat ground can be nearer than its clearance, and drawn coarser than the error or the least spacing asks.

## Per-Node splits

Something deep and narrow, such as a river's channel, is far rougher than the ground around it. `ISurface.NodeError(area, level)` is the error of a level's grid within one Node. It comes from the Recipe alone and is the level's own unless a Surface says otherwise. **No Surface does yet;** a body's river channels will be the first. While no root is rough (`DetailView.IsRoughAnywhere`), selection asks no other Node.

- **A rough Node reaches as far as its own error shows** (`DetailView.NodeReach`), and may go deeper than `FinestLevel`.
- **The Nodes around it split a level less deep.** A Node splits only beside four Nodes of its level, so alone it would be held back. So a Node also asks its eight neighbours how rough their ground is one and two levels finer, and reaches a Node side farther than they need. In some 4,400 random views of a trench 7 still held a Node back, none nearer than 0.67 of its reach.
- **The deepest Nodes lie in the channel or right beside it.** Around them the levels ramp down one by one.
- **Morph ranges are per Node:** each morphs by the reach of the Node it was split from (`SelectedNode.MorphEnd`).
- **No Node splits half morphed.** All levels too coarse for a channel are off by the same, its depth, so one reaches only a Node's side farther than the next. With the usual band, the last quarter of the range, a Node would be up to 0.64 morphed when it splits, and the channel would jump. So its band starts where its children can split no more (`SelectedNode.MorphStart`) ([measured](../plans/worlds-results-node-splits.md)).
- **An edge between two Nodes of a level that differ takes one range, the smaller** (`MixedEdges`, `EdgeEnds`; `MixedCorners`, `CornerEnds`), so the vertices they share stay identical ([ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)). The smaller, as the edge has to be morphed when the less rough Node hands over, and that one's error holds on it too.
- **Ordinary Nodes pay nothing in the shader.** Those with such an edge are drawn by the pipelines for changing ground (`HasStep`); in the others the test alone cost an AMD integrated GPU 0.1 ms. Siblings share their range, so a Node has at most two such edges, a byte each in its record, rounded down by up to an eighth. A corner has one too, of all Nodes that meet there.
- **During a step of the ground** the larger error of before and after counts, so a new channel is fine enough before it shows.

**A Node counts as rough from twice its level's error on.** Without that, a net of rivers cost up to 40 % more Nodes, as each, however shallow, made the Nodes around it reach a side farther; with it, up to 5 % ([measured](../plans/worlds-results-node-splits.md)). What stays under that limit may show up to twice the pixel error: a channel narrower than the grid's quads is missed by its whole depth, so there the bound is no overestimate as it is for noise.

## Open questions

- A tighter per-level table would let the dawn sample stop at level 16 under the eye, if the contact level allows. It must stay pure: from chunks the Surface builds for itself.
- Forced splits ([terrain-streaming.md](terrain-streaming.md#forced-splits)) would let the floor drop below a Node side and cut the near Nodes further, at more pop. Not measured: a floor of 0.8 sides alone gave 20 % fewer Nodes in the probe.
