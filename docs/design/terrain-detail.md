# Terrain detail: measured error

Status: built after M3 slice 23's forest review (brief A1) · Packages: `CaelithasEngine.Universe` (`ISurface.LevelError`, `DetailView.Reach`, `FinestLevel`, `ContactLevel`, `CubeSphere.FaceStretch`, `FaceBend`), `CaelithasEngine.Procedural` (`TerrainSurface.LevelError`, `SurfaceScatter.LevelFor`), `CaelithasEngine.Rendering` (`TerrainOptions.ContactLevel`)

How far a terrain Node may be from the camera before it splits. Selection and balancing are in [universe-surfaces.md](universe-surfaces.md#selection), the morph and Skirts in [terrain-rendering.md](terrain-rendering.md), streaming in [terrain-streaming.md](terrain-streaming.md). Research: [forest-review-terrain.md](../research/forest-review-terrain.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Error | A level's error is `ISurface.LevelError(level)`: a bound on how far its drawn grid lies from the ground. Before, it was the nominal vertex spacing, `DetailView.Spacing` | Flat ground refined like rough ground: level 17 was within 1 mm of the dawn sample's ground, yet level 20 was drawn within 38 m of the eye |
| Per level, not per Node | One value per level, from the Recipe's noise spectrum | Same-level neighbours must morph alike, or the vertices they share part ([ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)); selection stays a pure function of Surface and view |
| Reach | A Node splits while the camera is within `max(MinReach · side, LevelError · scale / PixelError)` of its bounds; `MinReach` is one Node side | Balancing needs every level's range wider than its Nodes (about 0.8 sides). With error alone, which falls fourfold per level, refinement stopped at level 4 |
| Depth | `DetailView.FinestLevel`: the coarsest level whose error shows within the pixel error at the camera's clearance over the ground below it | With the floor, the side term refines to the deepest level allowed; the error decides how deep that is |
| Contact | At least `ContactLevel`, by default the Scatter's placing level (`SurfaceScatter.LevelFor`, 17 on an Earth-sized body) | Objects stand on level-17 triangles, so the ground under them is drawn at that level |
| Default | 8 px stays | The goal is fewer triangles at the same look, not a looser threshold |
| Skirts | Keep one vertex spacing of depth | They cover T-junction gaps, which the spacing sizes |

## The bound

`TerrainSurface.LevelError` comes from Taylor's bound on the drawn triangle against the ground at the same face coordinates. Its terms:

- **The bound.** `ρ²/2 · max |S''|` along a line, where `ρ` is half a quad's diagonal in face coordinates and `S = (R + h) · d`.
- **Its parts.** `S` is a sum: `(R + BaseHeight) · d` plus one `hₖ · d` per noise octave. Each octave adds its Taylor term or `2 · MaxValue · Aₖ`, its values' range, whichever is smaller. Octaves finer than the grid add their whole range. Coarse ones fall fourfold per level.
- **The projection's derivatives.** `CubeSphere.FaceStretch` (1.73) and `FaceBend` (3.4) bound them.

A CPU probe near the dawn sample's start compared the bound with the largest deviation of 27,000 random points on each level's triangles:

| Level | Spacing | Bound | Found | Found / bound |
| --- | --- | --- | --- | --- |
| 12 | 41 m | 3.9 m | 0.64 m | 0.17 |
| 14 | 10 m | 0.24 m | 39 mm | 0.16 |
| 16 | 2.6 m | 15 mm | 2.6 mm | 0.17 |
| 17 | 1.3 m | 3.8 mm | 0.39 mm | 0.10 |
| 20 | 0.16 m | 59 µm | 4.4 µm | 0.08 |

Rougher Recipes gave 0.13 to 0.19. The bound is 5 to 14 times what was found, because the noise rarely reaches its worst slope and curvature together. A chunk's own second differences (`max |Δ²| / 8`) tracked the found deviation within 20 %, so a measured per-level table could cut it further. Per-Node values are ruled out above.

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

The probe also walked 60 m in steps of 0.5 m and 0.125 m. It tracked 3,000 ground points through the selection and the morph, as the shader draws them, and took each Frame's largest jump, in pixels:

| Recipe | Before | Built | Spacing at 16 px |
| --- | --- | --- | --- |
| Dawn sample | 0.001 | 0.000 | 0.006 |
| 16 octaves to 3 m | 0.009 | 0.15 | 0.15 |
| 18 octaves to 0.2 m, 3 km high | 0.18 | 0.92 | 1.02 |

Jumps did not shrink with the step, so they are pops, not morph. A Node splits while its far vertices are still morphing: with the floor at one side, CDLOD's safe condition fails, as it already did under the spacing rule at 6 px. Each pop is at most the coarser level's deviation, seen from 3/4 of its range: up to the pixel error in the bound's terms, and a tenth to a fifth of that in deviation found. On the sample's ground it is far below a pixel.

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
- **Rendering:** streaming settles with every drawn Node beyond its reach, and eviction gives up the Node least wanted, its reach over its distance.

## Gotchas

- A Surface that does not override `LevelError` keeps the spacing. That is conservative, and still floored at one Node side.
- The floor does not scale with the window. A quad near its level's reach shows at most a 64th of the projection scale: 14.6 px at 1080p and 60°, 3.9 px at 288 px high. Small windows therefore draw more Nodes than their pixel error asks, and need more slots. A 256 × 160 View at a cube corner wants about 900. Wireframe lines run together unless that 64th is about 20 px, so the wireframe golden looks through a 24° lens.
- A full Tile Pool coarsens the floor with the error, down to half a side at twice the error. Refinement then may stop short of the camera, as below 18 px did before.
- `FinestLevel` samples the ground below the camera once a selection. A cliff beside a camera standing on flat ground can be nearer than its clearance, and drawn coarser than the error asks.

## Open questions

- A tighter per-level table would let the dawn sample stop at level 16 under the eye, if the contact level allows. It must stay pure: second differences of chunks the Surface builds for itself from the Recipe, not of whichever chunks streaming happened to build.
- Forced splits ([terrain-streaming.md](terrain-streaming.md#forced-splits)) would let the floor drop below a Node side and cut the near Nodes further, at more pop. Not measured: a floor of 0.8 sides alone gave 20 % fewer Nodes in the probe.
