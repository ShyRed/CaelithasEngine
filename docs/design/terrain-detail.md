# Terrain detail: measured error

Status: built after M3 slice 23's forest review (brief A1) · Packages: `CaelithasEngine.Universe` (`ISurface.LevelError`, `DetailView.Reach`, `FinestLevel`, `ContactLevel`, `CubeSphere.FaceStretch`, `FaceBend`), `CaelithasEngine.Procedural` (`TerrainSurface.LevelError`, `SurfaceScatter.LevelFor`), `CaelithasEngine.Rendering` (`TerrainOptions.ContactLevel`)

How far a terrain Node may be from the camera before it splits. Selection and balancing are in [universe-surfaces.md](universe-surfaces.md#selection), the morph and Skirts in [terrain-rendering.md](terrain-rendering.md), streaming in [terrain-streaming.md](terrain-streaming.md). Research: [forest-review-terrain.md](../research/forest-review-terrain.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Error | A level's error is `ISurface.LevelError(level)`: a bound on how far its drawn grid lies from the ground. Before, it was the nominal vertex spacing, `DetailView.Spacing` | Flat ground refined like rough ground: level 17 was within 1 mm of the dawn sample's ground, yet level 20 was drawn within 38 m of the eye |
| Per level, for now | One value per level, from the Recipe's noise spectrum | The simplest form that keeps same-level neighbours' morph ranges equal, so the vertices they share stay identical ([ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)). Per-Node splits are the next step ([below](#next-step-per-node-splits)) |
| Reach | A Node splits while the camera is within `max(MinReach · side, LevelError · scale / PixelError)` of its bounds; `MinReach` is one Node side | Balancing needs every level's range wider than its Nodes (about 0.8 sides). With error alone, which falls fourfold per level, refinement stopped at level 4 |
| Least spacing | A Node whose points lie under 2 pixels apart stays whole, whatever its level's error (`DetailView.LeastSpacing`); `MinReach` goes before it | The error is one bound for the whole body, from its steepest place. On a small rugged moon from orbit it asked for 762,000 triangles of about a pixel, 33 ms on an AMD integrated GPU (RDNA 2) at Low, 1280 × 720; now 278,000 and 25 ms. At High that picture is the same to the bit; at Low, whose half grid leaves triangles of up to 4 render pixels, its finest relief is slightly softer |
| From high up | `TerrainOptions.HighReach` multiplies `MinReach`: 1 by default, 2 in the sample. It grows from 3 km over the ground in proportion to the height (W1c) | From orbit the floor decides every level and leaves an angular, shifting coast. A floor that fell faster than the height would coarsen the ground on the way down. Every range costs triangles a pixel or two wide ([measured](../plans/worlds-results-orbit.md)) |
| Depth | `DetailView.FinestLevel`: the coarsest level whose error shows within the pixel error at the camera's clearance over the ground below it | With the floor, the side term refines to the deepest level allowed; the error decides how deep that is |
| Contact | `FinestLevel` is always at least `ContactLevel`, by default the Scatter's placing level (`SurfaceScatter.LevelFor`, 17 on an Earth-sized body); a level still splits only within its reach | Objects stand on level-17 triangles. Level 17 is drawn only within about 150 m of the camera; farther out an object's gap to the drawn ground is bounded only by the pixel error or the least spacing |
| Default | 8 px stays | The goal is fewer triangles at the same look, not a looser threshold |
| Skirts | Keep one vertex spacing of depth | They cover T-junction gaps, which the spacing sizes |

## What drives selection

On the dawn sample's ground at 8 px and 1080p, the floor sets every level's reach: one Node side is 1.3 to 2.9 times the error's reach at levels 0 to 11, 5.8 times at level 12 and 187 times at level 17. So there the rule is the spacing rule at about 14.6 px (a 64th of the projection scale) with depth capped at level 17, where `FinestLevel` lands on the contact level. The error term decides only on rough or mixed bodies, and per level: a flat meadow and a rough slope on one body are still triangulated alike. Per-Node splits would separate them.

## The bound

`TerrainSurface.LevelError` comes from Taylor's bound on the drawn triangle against the ground at the same face coordinates. Its terms:

- **The bound.** `ρ²/2 · max |S''|` along a line, where `ρ` is half a quad's diagonal in face coordinates and `S = (R + h) · d`.
- **Its parts.** `S` is a sum: `(R + BaseHeight) · d` plus one `hₖ · d` per noise octave. Each octave adds its Taylor term or `2 · MaxValue · Aₖ`, its values' range, whichever is smaller. Octaves finer than the grid add their whole range. Coarse ones fall fourfold per level.
- **The projection's derivatives.** `CubeSphere.FaceStretch` (1.73) and `FaceBend` (3.4) bound them.
- **Coarse ground** (`CoarseSurface`) adds the map's own term, and the noise's terms in their product with its strength ([coarse-ground.md](../research/coarse-ground.md#how-far-a-drawn-grid-lies-from-it)). Its steepest place sets the error of the whole body: about a third more Nodes near the ground than on the dawn sample's ([counts](../plans/worlds-results-runtime.md#w2c-ground-from-the-coarse-map)).
- **Its inputs are estimates.** Taylor's step is exact, but the noise's `MaxSlope` and `MaxCurvature` come from a hill-climb, and the two projection bounds from finite differences. The property test below is what shows the bound holds.

A CPU probe near the dawn sample's start compared the bound with the largest deviation of 27,000 random points on each level's triangles:

| Level | Spacing | Bound | Found | Found / bound |
| --- | --- | --- | --- | --- |
| 12 | 41 m | 3.9 m | 0.64 m | 0.17 |
| 14 | 10 m | 0.24 m | 39 mm | 0.16 |
| 16 | 2.6 m | 15 mm | 2.6 mm | 0.17 |
| 17 | 1.3 m | 3.8 mm | 0.39 mm | 0.10 |
| 20 | 0.16 m | 59 µm | 4.4 µm | 0.08 |

Rougher Recipes gave 0.13 to 0.19. The bound is 5 to 14 times what was found, because the noise rarely reaches its worst slope and curvature together. A chunk's own second differences (`max |Δ²| / 8`) tracked the found deviation within 20 %, so a measured per-level table could cut it further.

## The half grid

At every second row and column (`TerrainGrid.Half`) a Node draws the triangles of the level above it, so its ground lies about four times as far off. `TerrainStreamer` keeps both promises, but where the least spacing decides: there the error may show more than the pixel error, by its bound.

- **Contact:** the contact level and `MaxLevel` go one deeper, as level 18's half grid is level 17's full one. It reaches half as far. On an Earth-sized body level 18 starts to morph at about 57 m, where level 17 does at about 115 m on the full grid. Past that an object's gap is bounded by the pixel error alone, in pixels of the render size, not the output's.
- **Error:** selection and eviction weigh a level at a quarter of the pixel error. On the dawn sample the floor still decides every reach at 1280 × 720 output and 50 % (calculated: the error's reach is at most 0.94 of the floor's). At 1080p output it decides at some levels, up to 1.4 times the floor, and at 2160p up to 2.8 times, so more Nodes draw there and the saving shrinks.

## Node counts and pops

The same probe ran the selector's rule over the whole sphere at 1080p, 60° and 8 px, 1.7 m above the dawn sample's ground:

| Rule | Nodes | Within 2 km | Finest level |
| --- | --- | --- | --- |
| Spacing (before) | 1,638 | 588 | 20 |
| Spacing at 16 px | 714 | 285 | 20 |
| Error alone | 39 | 3 | 4 (balancing stalls) |
| Error, floor 0.8 sides | 522 | 161 | 17 |
| Error, floor 1 side (built) | 654 | 192 | 17 |

On a Recipe of 16 detail octaves down to 3 m, the rule refines to level 19 under the eye: 708 Nodes against 1,602.

The probe also walked 60 m in steps of 0.5 m and 0.125 m along the ground, 1.7 m up. Each step it reselected and placed 3,000 fixed ground points as the shader draws them: on the deepest selected Node holding each point, morphed by `TerrainMorph`. It took each step's largest change in a point's projected position, in pixels, net of the camera's own motion:

| Recipe | Before | Built | Spacing at 16 px |
| --- | --- | --- | --- |
| Dawn sample | 0.001 | 0.000 | 0.006 |
| 16 octaves to 3 m | 0.009 | 0.15 | 0.15 |
| 18 octaves to 0.2 m, 3 km high | 0.18 | 0.92 | 1.02 |

Jumps did not shrink with the step, so they are pops, not morph. A Node splits while its far vertices are still morphing: with the floor at one side, CDLOD's safe condition fails, as it already did under the spacing rule at 6 px. Each pop is at most the coarser level's deviation, seen from 3/4 of its range: up to the pixel error in the bound's terms (4/3 of it at most), and a tenth to a fifth of that in deviation found. On the sample's ground it is far below a pixel. The probe was not committed; rerun it with this method after a change to the reach or the morph.

**At both grids** ([#410](https://github.com/ShyRed/CaelithasEngine/issues/410)), at Low's 360 rendered lines, with selection as `TerrainStreamer` runs it: only in view, at 16:9, and coarser once the sample's Tile Pool of 2,048 slots runs short. Sixteen walks per ground, points up to 3 km away. The pop is the change of selection alone, in rendered pixels; both step lengths agree within 0.01, except in the last row's right half, whose jump at 3 m reads 3.5 and 3.1.

| Ground | Full | Half |
| --- | --- | --- |
| Dawn sample | 0.02 | 0.13 |
| 16 octaves to 3 m, 1.5 km high | 0.04 | 0.11 |
| 16 octaves to 3 m, 5 km high | 0.15 | 0.32 |
| 18 octaves to 0.8 m, 3 km high | 0.09 | 0.24 |
| 18 octaves to 0.2 m, 3 km high ¹ | 0.55 | 0.45; **3.5** where the pool runs short |

¹ Built from a 25 km first wavelength, since the table above does not record its own. At 1080 lines on the full grid it gives 0.59, where that table has 0.92.

- **The half grid's hand-overs stay under half a pixel** on every ground: about 2 to 3 times the full grid's, but for the dawn sample, whose largest is a hill 2.7 km away.
- **The one jump past a pixel is the pool's.** On the roughest ground the half grid asks for about 2,600 slots, where the full one asks for 1,240. In 2 of the 16 walks the pool ran short on the way, and `TerrainStreamer` then took the deepest level away in one Frame, 3.5 and 2.1 pixels within 10 m of the eye. With 4,096 slots the largest pop there is 0.18. The sample's ground uses 890 slots, so the game does not show it. A game with such ground at `TerrainGrid.Half` needed about 3,000 slots, and some 3,500 [calc] since Nodes split farther out of view ([why](terrain-streaming.md#out-of-view)) (`TerrainOptions.PoolSlots`, 0.1 MB each; [#424](https://github.com/ShyRed/CaelithasEngine/issues/424)).

## GPU

A throwaway test, not committed, drew the dawn sample's ground on an RTX 5090. Setup:

- 1920 × 1080 at 60°, 1.7 m up, 8 px, 2,048 slots, settled.
- Facing two headings, then a 60 m walk.
- Terrain time is the Views pass with the terrain less without it: the median of six rounds of 30 Frames. The runs alternated with `main`, two each.

| | `main` | Measured error |
| --- | --- | --- |
| Nodes selected | 1,146 to 1,149 | 606 to 627 |
| Nodes in view | 471 to 498 | 216 to 219 |
| Triangles in view | 4.10M to 4.33M | 1.88M to 1.91M |
| Shadow casters, the whole selection | 10.0M triangles | 5.3M to 5.5M |
| Resident | 1,530 to 1,862 | 834 to 862 |
| Terrain in the Views pass | 1.16 to 1.29 ms | 0.54 to 0.75 ms |
| Views pass on the walk, p50 | 1.30 to 1.34 ms | 0.78 ms |

That is 55 % fewer triangles in view, 46 % fewer casters, and about half the terrain's GPU time. Slice 23's forest walk will re-measure the whole Frame.

## Tests

- **Universe:** `DetailSelectorTests`' property covers 3 to 64 px. Every selected Node lies beyond its level's reach unless balancing holds it back. The Node under the camera reaches `FinestLevel` or lies beyond its reach, which fails with `MinReach` 0. CDLOD's safe condition holds at up to 4 px. `CubeSphereTests` checks the two derivative bounds by finite differences.
- **Procedural:** `TerrainSurfaceTests` puts 64 random points of random triangles within `LevelError` of `Sample`, on Nodes at levels 0 to 24 of two Recipes. It fails with the bound divided by 20. A flat Recipe selects coarser and fewer Nodes than a rough one.
- **Rendering:** streaming settles with every drawn Node beyond its reach, and eviction gives up the Node least wanted, its reach over its distance. With a 100-slot pool, selection sheds levels yet still reaches the finest level it keeps under the camera.

## Gotchas

- A Surface that does not override `LevelError` keeps the spacing. That is conservative, and still floored at one Node side.
- **Known limit: small Views.** The floor does not scale with the window, and cannot drop below the 0.8 sides balancing needs. A quad near its level's reach shows at most a 64th of the projection scale: 14.6 px at 1080p and 60°, 3.9 px at 288 px high. A small View therefore draws about as many Nodes as a large one: a 160 px View over-refines about threefold, and at a cube corner wants about 900 slots. Wireframe lines run together unless that 64th is about 20 px, so the wireframe golden looks through a 24° lens.
- A full Tile Pool coarsens the error and the floor together, the floor down to 0.85 sides. Past that, each coarsening step sheds the deepest level selection goes to, up to eight times the pixel error (`TerrainStreamer`). The ground under the camera then draws coarser than the Scatter's level, and objects may float or sink, but refinement still reaches the depth kept.
- `FinestLevel` samples the ground below the camera once a selection. A cliff beside a camera standing on flat ground can be nearer than its clearance, and drawn coarser than the error or the least spacing asks.

## Next step: per-Node splits

Per-Node errors were not built, but they are not ruled out. Only per-Node morph ranges would part shared vertices. Either of these keeps them identical:

- **Per-Node split decisions with per-level morph ranges.** A Node splits when its own error, measured over its bounds, shows. Morph ranges stay per level, so neighbours still morph a shared vertex alike.
- **Per-edge ranges.** Each edge takes the larger range of the two Nodes beside it, flagged like `SelectedNode.CoarserEdges`.

Selection stays pure either way: `ISurface.Bounds(node)`, a height range, is already per Node and a function of the Surface alone. A per-Node error must be the same: computed from the Recipe, never from whichever Surface Chunks streaming happened to build.

## Open questions

- A tighter per-level table would let the dawn sample stop at level 16 under the eye, if the contact level allows. It must stay pure: second differences of chunks the Surface builds for itself from the Recipe, not of whichever chunks streaming happened to build.
- Forced splits ([terrain-streaming.md](terrain-streaming.md#forced-splits)) would let the floor drop below a Node side and cut the near Nodes further, at more pop. Not measured: a floor of 0.8 sides alone gave 20 % fewer Nodes in the probe.
