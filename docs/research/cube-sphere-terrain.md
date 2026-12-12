# Cube-sphere terrain research (M2)

Extends [large-worlds.md](large-worlds.md) section 3 (node = (face, level, x, y), CDLOD). Legend: [V] verified at the source this session, [S] secondary source, [M] unverified or from memory, [calc] computed here. Proland is BSD-3-Clause: read for ideas, no code copied.

## 1. Cube-to-sphere mapping

| Mapping | Area ratio (max/min cell) | Shape | Cost | Notes |
| --- | --- | --- | --- | --- |
| Normalised cube `(a,b,1)/len` (S2 "linear") | 5.2 [V], 5.03 at 64 cells [calc] | edge ratio 2.12 [V] | 1 sqrt | Worst |
| Spherified cube (Nowell 2005) `x*sqrt(1 - y²/2 - z²/2 + y²z²/3)` | 1.29 [calc] | edge aspect up to 1.71 [calc] | sqrt + ~12 mul | No closed-form inverse known [M]; from memory |
| S2 tangent `tan(pi/4*a)` | 1.414 [V] | edge 1.414 [V] | atan costs as much as all else combined [V] | Cell 0.30 us vs 0.087 linear [V] |
| S2 quadratic (S2 default) | 2.082 [V] | edge 1.802, diag 1.932 [V] | ~3x faster than tangent [V]; closed-form inverse with sqrt [M] | Piecewise quadratic |
| Optimised tangent / 5th-order / COBE (Zucker) | area error RMSE 0.021 / 0.021 / 0.0013, max 0.074 / 0.070 / 0.0064 (identity 0.199 / 0.476) [V] | near equal-area | 5th-order, COBE inverses iterative [V] | Tangent fastest on a GTX 1080 (0.071 vs 0.14-0.22 ms) [V] |
| Arvo exact equal-area | exactly 1 | n/a | closed form | Discontinuous across cube edges: unusable [V] |

Sources: [S2 s2coords.h](https://github.com/google/s2geometry/blob/master/src/s2/s2coords.h) [V]; [Zucker and Higashi, JCGT 7(2) 2018](https://jcgt.org/published/0007/02/01/paper.pdf) [V].

- **Equal area is not needed.** LOD uses true node bounds: a 2:1 size spread is harmless, 5:1 is not.
- **Seams.** All mappings (Arvo excepted [V]) send the face edge `|a| = 1` to the same great-circle arc from both faces. Float rounding can differ per face, so edge and corner vertices need one canonical route (lowest face, integer lattice) [reasoned].
- **Neighbour lookup.** A 6x4 adjacency table with a rotation per edge, or map the node centre to a direction and pick the face by largest axis (as in S2 [M]); the latter needs a cheap exact inverse.
- **Restricted arithmetic ([ADR 0006](../adr/0006-pure-deterministic-generators.md)).** Tangent needs `tan/atan`, which Core's exact list does not name ([procedural.md](../design/procedural.md) line 15). Quadratic (+ - * / sqrt) and normalised cube comply.

## 2. LOD schemes

| Scheme | Mechanism | Cracks and popping | Fit |
| --- | --- | --- | --- |
| Chunked LOD, Ulrich 2002 | Quadtree of pre-built Surface Chunks | Vertical skirts [S]; geomorph per Surface Chunk [S] | Skirts show on slopes |
| CDLOD, Strugar 2010 | Quadtree by 3D distance; shared grid mesh; ranges double per level | None: every vertex morphs to the coarser grid in the last 15-30 % of its range [V] | Best fit |
| Geometry clipmaps, Losasso and Hoppe 2004 | Nested viewer-centred grids; 11 levels of 255² gave 120 fps at 59 M tri/s (2004) [V] | Blend regions [V] | Needs one planar heightmap; poor fit |
| Proland, Bruneton and Neyret | Quadtree per face (6 per planet, `deform="sphere"`); split at `dist < L * splitFactor` [V] | Not stated [M] | Same shape as ours |

Sources: [CDLOD paper](https://aggrobird.com/files/cdlod_latest.pdf) [V], [Losasso and Hoppe](https://hhoppe.com/geomclipmap.pdf) [V], [Ulrich notes](http://tulrich.com/geekstuff/sig-notes.pdf) (unreadable; [page](http://tulrich.com/geekstuff/chunklod.html) confirms only geomorphs) [S], [Proland source](https://github.com/csbrandt/proland-4.0/blob/master/src/core/sources/proland/terrain/TerrainNode.h) [V].

**CDLOD details**
- One shared grid with a 16², 32², 64² or 128² render grid independent of heightmap resolution [V]. Odd vertices slide to the midpoint of their even neighbours: 8 triangles collapse to 2, no T-junctions [V].
- A node morphs only to the next coarser level; too little range gives seams [V]. It needed 60-120 batches per frame with 7-9 levels (2010 DX9) [V]; our GPU-driven path (ADR 0003) needs one indirect draw [reasoned].
- On a sphere, morph in 3D: lerp(p, midpoint of the two even neighbours). The coarse edge is exactly that chord: watertight [reasoned; test it].
- **Selection metric.** Screen-space error `rho = eps * K / d`, `K = viewportHeight / (2 tan(fov/2))`, `eps` the node's geometric error, `d` the distance to its bounding sphere (Ulrich, Cesium) [S]. CDLOD's `range(L) = 2 * range(L-1)` is the case `eps` proportional to node size [V].

## 3. Precision

- ULP [calc]: 0.5 m at 6,000 km, 0.12 mm at 2 km, 61 um at 512-1024 m. Vertices are offsets from a double Surface Chunk origin; at levels 14-20 on a 6,000 km body (edge 575 m to 9 m) the half-diagonal is at most 0.41 km, so vertex error is under 0.1 mm (half-ULP 15 um) [calc].
- A camera offset computed in double, then floated, errs by ~6e-8 rad, far below one pixel (~9.7e-4 rad at 1080p, 60 deg vertical FOV) [calc]; [rendering.md](../design/rendering.md) line 58 agrees.
- Proland keeps camera, frustum planes and boxes as CPU `double`s [V, TerrainNode.h]; shader precision unverified [M].
- **Outerra**: no first-party tile origin scheme [M]; its [blog](https://outerra.blogspot.com/2012/11/maximizing-depth-buffer-range-and.html) confirms a log depth buffer [V]; "double tile centre plus float vertices" is only in forum posts [S]. [Elite Dangerous](https://80.lv/articles/generating-the-universe-in-elite-dangerous) keeps mm accuracy at tens of billions of mm from the planet centre via double noise and GPU "dual-float" emulation [S]. SpaceEngine avoids GPU double [V].
- Sphere sag at half-diagonal: 14 mm at level 14, 0.86 mm at 16, 0.05 mm at 18 [calc]; collision only.

## 4. Generation

- **CPU or GPU.** Heights feeding collision and gameplay are CPU, restricted arithmetic (procedural.md:42, :62, ADR 0006); GPU noise is visual-only (procedural.md:59). GPU output is not bit-exact across vendors, so it cannot back Replication-by-Recipe (procedural.md:101).
- **Normals.** Lattice-stencil normals seam at face edges. Use a pure function of direction (analytic derivatives, or central differences in a direction-derived frame). Use an RG8 octahedral normal map per Surface Chunk with more texels than vertices (section 5) [V].
- **Noise.** Sample 3D noise at `direction * frequency`: no face seams or poles. A fixed rotation per octave hides axis alignment [reasoned].
  - Patent [US 6,867,776](https://patents.google.com/patent/US6867776B2/en) (3D+ simplex) expired 2022-01-08; classic gradient noise never was [S].
  - [OpenSimplex2](https://github.com/KdotJPG/OpenSimplex2): mostly CC0, some UNLICENSE; C# port; OpenSimplex2S suits ridged noise [V]. Re-implement it.
  - Value noise with analytic derivatives and erosion-like fBm (accumulate `d`, divide each octave by `1 + dot(d,d)`): [Quilez](https://iquilezles.org/articles/morenoise/) [V]; no licence, so reuse the method only.
  - Value and gradient noise need only + - * / and `floor`; simplex adds `sqrt`. 67² samples x 8-12 octaves is ~40-55 k evaluations per Surface Chunk, ~1-3 ms per worker [M, bench].

## 5. Budgets reported by shipped implementations

| Source | Tile | Resident / per-scene | Notes |
| --- | --- | --- | --- |
| Serious Sam 4 (GDC 2019, [slides](https://gpuopen.com/gdc-presentations/2019/gdc-2019-agtd2-4-million-acres-serious-sam-4.pdf)) | 33x33 vertices, 512² texture | 9 tiles per level, 70 for 8 levels, 160 for 18 (128 km), ~350 k triangles per scene | 64 vertices per metre; GPU-generated [V] |
| SpaceEngine ([blog](https://spaceengine.org/news/blog171120/)) | 33x33 geometry, 256² texture | Max level 12 on an Earth-sized body; textures every third level [V] | Splits until under 256 px |
| Proland examples ([docs](https://proland.inria.fr/doc/proland-4.0/terrain/html/page-examples.html)) | 101² elevation (RGB32F), 97² normals | Caches of 512 tiles; planet = 6 terrains, `maxLevel=20` | [V] |

No primary source gives per-frame generation counts [M]. Proposed streaming: priority = screen-space error, then distance; out-of-frustum nodes demoted, not dropped; Zone-core collision nodes first (universe.md:106); every request has a cancellation token. Refine only when all four children are resident (rendering.md:106).

## 6. Physics hand-off

- Jolt `HeightFieldShape`: NxN regular grid, 1-16 bits per sample, one material per cell, static only [V, [docs](https://jrouwe.github.io/JoltPhysics/class_height_field_shape_settings.html), [Architecture.md](https://github.com/jrouwe/JoltPhysics/blob/master/Docs/Architecture.md)]. A cube-sphere lattice is not regular in a tangent plane (cell aspect up to 1.4-1.8), so a height field would differ from the render mesh, against "same samples and positions" (universe.md:101).
- Use `MeshShape` from the render node's vertices and triangles: 64² quads is 8,192 triangles per Surface Chunk, static, per-triangle `MaterialId`. Build on a worker; add via `AddBodiesPrepare` then `AddBodiesFinalize` (atomic) [V].
- Collision level = finest render level (6,000 km body: level 19 is 0.28 m spacing, level 20 0.14 m). Rendering finer differs by the finest octaves' amplitude: keep under ~1 cm or cap the render level.
- Zone rebase shifts static Surface Chunks by one offset (physics.md:33); store vertices relative to the Surface Chunk origin.

## Consequences for M2

**Recommendations**
1. **Mapping: S2 quadratic** in direction space, canonical edge and corner route. Area ratio ~2.1, shape ratio ~1.8, only + - * / sqrt; no tangent (`atan`). Keep it behind one `CubeSphere` type until goldens freeze.
2. **LOD: CDLOD on 6 face quadtrees, built from worker Surface Chunks.** One shared grid mesh; per-vertex 3D morph over the last 20-25 % of each range; ranges double per level; a balancing pass keeps neighbour levels within 1. No skirts; optionally a tiny debug skirt if float rounding shows hairline cracks.
3. **Surface Chunk: 65x65 height samples (64 quads) plus 1 border sample**, R32F (~17 KB), a ~128² RG8 normal tile, a 65² RGBA8 material tile. Render grid equals tile grid at the finest level; 32 quads allowed at coarse levels.
4. **Budgets (to measure):** ~10 nodes per level, 15-20 levels: 200-250 drawn nodes; a pool of 1,024 GPU tile slots (~70 MB); at most 8 Surface Chunks integrated per frame within the 1 ms budget (procedural.md:104); a 3x3 finest-level ring of collision Surface Chunks per Zone core.
5. **Precision:** double Surface Chunk origin, float vertices relative to it, double camera offset; levels 14+ give under 0.1 mm vertex error.
6. **Normals** pure in direction; 3D noise by direction; restricted arithmetic for all height octaves; GPU for visual detail only.
7. **Physics:** `MeshShape` from render vertices, not a height field.

**Confirms** universe.md:94, :100 (65x65 plus border), :106 (double noise, node-relative floats, nearest-first); rendering.md:106, :110; procedural.md:62; large-worlds.md:39-43.

**Contradicts or refines**
- universe.md:101, rendering.md:114 ("same samples and positions", heightfield or mesh): a height field cannot hold the lattice. Say "mesh shape"; keep height fields for flat or voxel bodies.
- procedural.md:15 (exact `sin/cos/exp/log/pow`): no `tan/atan`, so tangent mapping is out unless Core adds them.
- The framing "tangent-adjusted, as in S2": S2 defaults to quadratic [V].
- universe.md:106 "neighbours differ by at most 1, with geomorphing" needs an explicit balancing pass; CDLOD gives it only for well-chosen ranges [V].

**Headless tests**
- Golden hash of a Surface Chunk's height, normal and material tiles for fixed (Recipe, NodeId), per Generator version, on Windows and Linux (ADR 0006).
- Shared edge and corner vertices are bit-identical between neighbouring Surface Chunks, across face edges and at all 8 cube corners.
- With `morphK = 1` on an edge facing a coarser neighbour, fine edge positions lie on the coarse chord (no cracks), random cameras.
- Pure `Select(camera, body, params) -> node list`: covers the sphere exactly once (no overlap, no holes), neighbour level difference at most 1, monotone in distance, deterministic, zero allocation.
- Round trip `direction -> (face, u, v) -> direction` within 1e-12; area ratio under 2.2.
- Collision vertices equal render vertices; `Sample(direction)` matches at lattice points.
- A cancelled request publishes nothing (fake time, `Eventually.Until`).

**Suggested slices**
1. `CubeSphere` mapping, `NodeId`, neighbour lookup, bounds; tests for round trip and seams.
2. LOD selection plus balancing as a pure function, with a debug view.
3. `TerrainSurface` heights and normals from noise (CPU, restricted arithmetic), Surface Chunk golden hashes, Generation-scheduler integration, cancellation.
4. Renderer: shared grid, tile pool, CDLOD morph, camera-relative offsets; sample "stand on the home body at dawn".
5. Collision mesh Surface Chunks, Jolt hand-off, player standing on the Surface.
6. Streaming polish: frustum demotion, budgets, measurements, docs.
