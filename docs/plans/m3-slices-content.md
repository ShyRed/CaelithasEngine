# M3 slices: flora, rocks and Scatter

Status: planned · Slices 7 to 10 of the [M3 plan](m3-procedural-core.md). Other slices: 1a and 1b in [m3-slices.md](m3-slices.md), 2 to 4 in [m3-slices-building-blocks.md](m3-slices-building-blocks.md), 5 and 6 in [m3-slices-materials.md](m3-slices-materials.md), 11 to 16 in [m3-slices-rendering.md](m3-slices-rendering.md), and 17 to 23 in [m3-slices-forest.md](m3-slices-forest.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

All four are headless: they live in `Procedural`, add to `CaelithasEngine.Procedural.Tests`, and register a Preview command (slice 6). Each Generator gets golden hashes per stage on Windows and Linux, a budget test per Detail Level, and a contact sheet of 16 Seeds in its pull request for review.

### 7. Tree Generator

- `TreeGenerator` from a `TreeRecipe`, as [flora-generators.md](../research/flora-generators.md) recommends:
  - **Skeleton:** two builders behind one Generator: Weber–Penn for conifers, space colonisation for broadleaves (and bushes in slice 8). Both are written from the papers, because Blender's Sapling and Arbaro are GPL. Space colonisation stays deterministic with `DetMath`, a fixed iteration order and sums in index order.
  - **Mesh:** branch tubes with parallel-transport frames and bark UVs that tile along the branch; leaf cards or clusters with the leaf material's atlas.
  - **Detail Levels:** all four from the one skeleton, within the tree budgets (20,000, 6,000, 1,500 and 300 triangles by default), so silhouettes and bounds agree; plus the `ImpostorRequest`.
  - **Wind weights** baked before any reduction, as one 4-byte word in a 32-byte foliage vertex: branch lever weight, phase, flutter and size. Trunk bend needs no per-vertex data. No pivot textures in M3.
  - **Reduction:** Levels drop thin limbs, use 8, 6, 4 and 3 sides, and merge leaf cards with their area kept, so silhouettes and shadows agree.
  - **Colliders:** capsules fitted to the skeleton, not the mesh: 4 to 6 on the trunk and up to 8 on limbs, in the bundle's `PhysicsDescription` (used from M4).
- Species presets for the sample: a broadleaf, a conifer and a birch-like tree, each a Recipe in C#.
- Measured:
  - golden hashes for skeleton, each level and the wind data;
  - every level within its budget and above 70% of it, each smaller than the last, and each level's projected area within 15% of Level 0's from six axes (1,000 Seeds per species, `Slow`);
  - wind invariants: weight 0 at the root, rising along a limb, no flutter on bark;
  - a pooled rebuild allocates nothing;
  - generation time per tree in Release in Preview's report (targets: skeleton under 5 ms, meshing under 3 ms).
- Depends on 4; uses slice 5's bark and leaf materials by Recipe, not by code.
- [procedural.md](../design/procedural.md#building-blocks) names the wind word, the skeleton-fitted colliders and the area-kept leaf merge.
- Research first: SpeedTree's wind and Unreal's Pivot Painter 2, which the write-up read only as summaries, to check the 4-byte word is enough.

**Result:** `TreeGenerator` (Version 1) in `CaelithasEngine.Procedural.Trees` grows broadleaf and birch skeletons by space colonisation and conifers by Weber–Penn, and meshes all four levels by rule from the one skeleton. Every level lands on its budget: 20,000, 6,000, 1,500 and 300 triangles (low-poly 6,000, 1,500, 300 and 74), with 11 to 14 capsules per tree. Golden hashes pin the skeleton, each level and the wind words of all three species; the `Slow` property test passes 1,000 Seeds per species and a low-poly row; wind and collider invariants pass; a warm rebuild allocates only its output. In Release on one thread a whole tree takes 20 to 25 ms (`Tree.<Species>` in the Bench tool): the skeleton 0.1 ms (Weber–Penn) to 3 ms (space colonisation), our meshing and coverage about 6 ms, over the 3 ms target, and slice 4's `ToDetailLevel` about 13 ms for the four levels. Research: SpeedTree's and Pivot Painter's pages were mostly unreachable, but Unity's shaders and a Pivot Painter write-up show they store directions per level; Crysis and Unity ship 4-byte words, so the Wind Word stays 4 bytes in `MeshFileVertex.Color` for M3, and the renderer packs it ([flora-wind.md](../research/flora-wind.md)). Deviations: the area-kept leaf merge covered up to 75% more than Level 0, so merged cards keep their members' shadow per axis and each level corrects it until its coverage matches Level 0's ([flora-generators.md](../research/flora-generators.md#4-detail-levels-from-one-skeleton)); silhouettes are checked from three axes, since an orthographic silhouette is the same from the opposite side; the parallel-transport frames are computed by double reflection; and there is no Preview command or contact sheet, because slice 6 is not merged.

### 8. Bush and grass Generators

- `BushGenerator` on the tree skeleton code: many stems from the ground, dense leaf clusters, two Detail Levels and an Impostor request.
- `GrassGenerator`: a clump of blades with 7, 5 and 4 vertices per blade, then a card, with wind weight `t²` along the blade in the shader; plus flowers and small ground cover as variants. [rendering.md](../design/rendering-scene.md#scatter-rendering) gains the blade levels. Its instances are visual-only and placed by GPU Scatter (slice 19).
- Measured: golden hashes, budgets per level, generation time.
- Depends on 7.
- Research first: Ghost of Tsushima's grass (GDC 2021, read only as a summary); how many blades per clump keeps a meadow dense at 1M instances.

**Result:** `BushGenerator` and `GrassGenerator` (Version 1 each) in `CaelithasEngine.Procedural`. A bush grows on the tree code: space colonisation from 7 stems rising out of one root, with a stub for a trunk so every stem sways, and the tree mesher builds a near mesh of 2,400 triangles and one far mesh of 700 that serves Levels 1 to 3 before the Impostor. A grass Clump is 16 Bezier blades of 7, 5 and 4 vertices (80, 48 and 16 triangles, Level 2 keeping every second blade at twice the width), then an opaque card of six spikes (6 triangles) with the blades' area; flowers add petal-star heads in a second slot, and ground cover is short, wide, low blades. Every vertex carries the Wind Word, the grass lever linear along the blade. Golden hashes pin a bush's skeleton, both levels and wind, and every level of the three grass kinds; the `Slow` property tests pass 1,000 Seeds per kind on budgets (and the bush on its silhouette); wind invariants pass; a warm run allocates only its output. Bench (Release): 4.4 ms per bush, 24 to 35 µs per Clump. Research in [small-flora.md](../research/small-flora.md): Horizon's whole-clump levels are 10 to 36 triangles, which moved Level 2 from 32 to 16 triangles, and a bush budget of 0.7 to 2k, which moved Level 0 from 4,000 to 2,400. Carried over from slices 7 and 9: Preview commands `tree`, `bush`, `grass` and `rock`, which repaint the Wind Word and rock masks as colours, and 16-Seed contact sheets of every species and Shape Class in the sample's previews (2.3 MB of PNGs). Deviations: the grass wind is a Wind Word rather than computed from UV, so grass and trees share one wind path; a low-poly bush's 175-triangle far mesh covers only 85 to 88% of its near mesh, so the silhouette test leaves it out; and grass has no low-poly variant. Five new test methods.

### 9. Rock Generator

- `RockGenerator` from a `RockRecipe`, as [rock-generators.md](../research/rock-generators.md) recommends:
  - one signed distance field per rock, with shape classes Boulder, Slab, Pebble and Cliff Chunk; strata from a second Seed;
  - meshed by surface nets, vertices snapped along the field's gradient, normals from the gradient;
  - Detail Levels simplified from Level 0 by meshoptimizer with an absolute error (rock budgets 8,000, 2,400, 600 and 120 triangles, ours to tune);
  - triplanar texturing, no UVs by default; vertex-colour masks for up-facing (moss), cavity and strata;
  - a convex hull per rock as its collider.
- Measured: golden hashes per shape class; every level closed and manifold (a property test); budgets; the same output on 1 and 8 threads.
- Depends on 2 and 4.
- Research first: see [rock-generators.md](../research/rock-generators.md); open is a pure convex hull in C# that is exact under `DetMath` rules.
- **Result:** `RockGenerator` (version 1) is built as [procedural-content.md](../design/procedural-content.md#rocks) describes. Golden hashes pin each level and the physics for all four Shape Classes. Property tests check that every level is closed and manifold, and that the hull holds every level. A `Slow` test runs 1,000 Seeds and checks that each level keeps its budget, is smaller than the last and stays closed, and that Level 0 reaches at least half its budget. Eight concurrent generations give the same bytes as one. Mean triangles per level over 800 default rocks: Boulder 8,000, 2,400, 600 and 120; Slab about 7,000, 2,400, 600 and 120; Pebble 400, 150, 50 and 20; Cliff Chunk 11,000 to 12,000, 3,600, 900 and 180. In Release on a busy desktop, Bench medians per rock are Boulder 88 ms, Slab 63 ms, Pebble 3 ms and Cliff Chunk 106 ms. Most of that is surface nets and Level 0's simplification, at 30 to 40 ms each for a Boulder; Levels 1 to 3 take 4 to 13 ms each and the hull 8 to 11 ms. Deviations:
  - Cliff Chunk budgets are 12,000, 3,600, 900 and 180, so the rock stays within 16 MiB of scratch.
  - The hull is exact on 16-bit quantized points, built from Level 0 with at most 64 vertices, then grown about its centroid until it holds every point. It is not built from Level 3 with a tolerance.
  - meshoptimizer can fold a mesh onto itself, so `MeshDraft` gained `DropFolds`. Each level is checked for being closed and is retried at 90% and 80% of its budget, then falls back to a convex hull of its source's vertices, not grown, so the collider still holds it. Surface nets retry on a shifted grid, and from the third grid on with a calmer field.
  - "The same output on 1 and 8 threads" is tested as eight concurrent generations against one.
  - The Preview command and the 16-Seed contact sheet wait for slice 6.

### 10. CPU Scatter

- In `Procedural`: authoritative Scatter over a Surface, by hash-priority thinning (Matérn type II), with density, slope, altitude and biome masks, as [procedural.md](../design/procedural-content.md#scatter) designs it.
- Pulled per Surface Chunk: a Node reads only its neighbourhood's inputs and recomputes the neighbours' candidates; nothing is stored.
- Layers per kind (trees, bushes, rocks) with a minimum spacing each, and exclusion between layers (no rock inside a trunk).
- Output per Surface Chunk: instance positions on the exact ground, orientation, scale and variant, ready to upload.
- Measured:
  - minimum spacing holds (a property test);
  - shuffled Node order gives the same instances (order independence);
  - golden hashes per Surface Chunk on both OSes;
  - Scatter for one Surface Chunk allocates nothing and costs under 1 ms at forest density (Bench).
- Depends on 2.
- Research first: Horizon Zero Dawn's placement (Guerrilla, GDC 2017) and Ghost of Tsushima's; how far the neighbourhood must reach for a 3 m spacing on the finest Nodes.
- **Result:** built as planned, with two deviations. (1) No biome mask: terrain has no biomes yet, so the masks are density, altitude and slope; a biome mask joins when terrain.md's biomes land. (2) Exclusion between layers runs after the spacing's thinning, so an excluded survivor still suppresses its own layer: the reach stays clearance plus one spacing, at the cost of slightly fewer bushes next to trees. `ScatterGenerator` makes a `SurfaceScatter`, which places a Node from the 3 × 3 Surface Chunks around it (`ScatterGround`) into a reused `ScatterChunk` of 16 B `ScatterInstance`s, on the triangles the renderer draws. It places at level 17 (76 m Nodes) on Earth, with one candidate per cell of a lattice per face and fixed-point distances. Across a face edge the neighbouring face's lattice folds on, and only one face keeps candidates at each cube corner. The spacing in cells is set per Node from the lattice's stretch, so it holds in metres everywhere ([cpu-scatter.md](../research/cpu-scatter.md#8-design-and-results-slice-10)). The spacing property test passes inside a face, across a face edge and around a cube corner; breaking the fold's offset turn fails it. Shuffled Node order gives the same words, and a golden over three Nodes passes on Windows and Linux. Bench (Release, shared machine, noise about 44 %): one Node at forest density (trees 3 m, bushes 1.5 m at 0.4 with 1 m clearance, rocks 2 m at 0.1 with 1.5 m) places in 0.60 ms mid-face and 0.52 ms at a cube corner, 0 B. That is 160 trees, 443 bushes and 21 rocks per Node mid-face: 377, 1,062 and 60 a hectare. At a face edge's middle it is 250 trees a hectare, and at a corner 208, because the lattice's anisotropy lowers Matérn II's cap there. Matérn II caps density at about 1/(π · spacing²), so the exit criterion's 400 trees a hectare needs a spacing of about 2.9 m mid-face and about 2.2 m near a corner (slice 23). Four new test methods.
