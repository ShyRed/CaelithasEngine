# Rock Generators research (CaelithasEngine) - 2026-12

Date: 2026-12-14; section 8 added by M3 slice 9. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis, [meas] = measured by slice 9.

Scope: the M3 rock and boulder **Generator**: shape method, mesher, strata, UVs and masks, **Detail Levels**, collision data, `RockRecipe`, determinism and tests. The Detail Level contract, **Impostor** request and budgets table are in [procedural.md](../design/procedural.md); noise and hashing in [terrain-noise.md](terrain-noise.md); the rules for pure arithmetic in [deterministic-maths.md](deterministic-maths.md). Not here: rock **Scatter**, cliff faces on a **Surface** (terrain.md), the rock material maps.

## 1. How shipped tools and projects build rocks

**Findings**
- [V] The open ProcThreeTree (TreeGen Studio, MIT) makes rocks from one 3D field. Controls: height, width and depth, roundness, fractures, layering, porosity. Six padded UV charts sample the same field as the mesh. Output: albedo, normal, ORM and height maps, 1 to 6 levels plus optional impostors. Triangles for 20 stones: 588 (Mobile), 2 700 (Game), 23 232 (Balanced), 110 592 (Close-up). Its page names no noise function, no mesher and no collision hulls. https://github.com/SamG-Coder/ProcThreeTree and https://raw.githubusercontent.com/SamG-Coder/ProcThreeTree/main/docs/rocks.md
- [V] Far Cry 5 cliffs (Houdini, rebuilt nightly): cut the terrain by slope, remesh to even triangles, slice into strata of random thickness, split by noise into two groups with different seeds, extrude strata, add displacement, reduce triangles, cut per 64 x 64 m sector. Crumbled rocks are scattered as a point cloud below. The notes give no triangle counts and no levels. https://christianjmills.com/posts/procedural-tools-far-cry-5-notes/ (slides: https://media.gdcvault.com/gdc2018/presentations/ProceduralWorldGeneration.pdf)
- [V] Horizon Zero Dawn places rocks and trees on the GPU at run time from artist rules; the assets stay hand-made. https://gdcvault.com/play/1024700/GPU-Based-Run-Time-Procedural . Placement context only: our **Scatter** is in [procedural.md](../design/procedural.md).
- [A] Scanned (Quixel-style) rocks are a look target, not a method. Their cost is texture detail, which a baked normal and height map from the same field gives us at no extra mesh cost.

**For us**
- [A] The one-field idea fits our SDF block: mesh, UVs, maps and Impostor all read the same function, so levels agree.
- [A] The two-seed strata split is cheap and worth copying.

## 2. Shape methods

**Findings**
- [A] Displaced icosphere or cube-sphere: simplest, fast, but one topology (a ball), no overhangs, and strata or fractures need extra passes. Good for pebbles.
- [A] Convex hull of random points: hard planar facets, no cavities. Good as a base for slabs and as a collision shape, poor as a final look without displacement.
- [A] SDF (sphere or box primitives, smooth union, noise, plane cuts for fractures and strata): one function gives boulders, slabs and cliff chunks, and its gradient gives normals. Cost is meshing.
- [A] Voronoi cell fracture: cut a block into cells by seeded points. It suits cliff chunks and scree. In SDF form, the cell boundary is a plane per neighbour pair, so it fits the same field.
- [V] The Far Cry cliff method (above) is SDF-free but is a strata-and-split recipe: slice, offset, displace.

**For us**
- [A] Use one SDF Generator with a shape class (section 6). Pebbles may use a displaced icosphere path later as a fast case only if the SDF mesher misses budget.

## 3. Meshers

**Findings**
- [V] Comparison on a smooth field (0fps): surface nets 272 vertices and 270 faces on a sphere against 1 140 and 572 for marching cubes. At frequency 10, 73 133 against 154 168 primitives, 124 ms against 275 ms. A reader disputes the marching cubes counts, so treat them as indicative. Dual contouring preserves sharp edges but needs Hermite data and a least-squares solve, and is the hardest to write. Surface nets are easy but bevel sharp edges and can make non-manifold vertices. https://0fps.net/2012/07/12/smooth-voxel-terrain-part-2/
- [V] Marching cubes: patent US 4,710,876 expired in 2005. The 15-case table has face and interior ambiguities, so cracks or wrong topology are possible. Marching Cubes 33 (Chernyaev 1995) fixes the topology of the trilinear interpolant. https://en.wikipedia.org/wiki/Marching_cubes
- [M] Gibson 1998, "Constrained Elastic Surface Nets" (MERL TR); Ju, Losasso, Schaefer, Warren 2002, "Dual Contouring of Hermite Data" (SIGGRAPH). The MERL PDF text was unreadable here, so no claim is checked against it. https://www.merl.com/publications/docs/TR2002-04.pdf

**For us**
- [calc] A 64^3 grid is 262 144 samples. A cheap SDF (6 primitives, 3 octaves) is about 100 ns a sample in C#, so about 26 ms, plus a meshing pass of a few ms. [A] This runs once per Recipe on a worker and is cached, so the budget is a one-off bake, not a frame cost. Measure it in the Bench.
- [A] Recommend surface nets, then snap each vertex to the surface by two Newton steps on the SDF gradient. This keeps rounded rock shapes, avoids a case table, and the cell order fixes the output order. Sharp slab edges come from the SDF (a box primitive with a small smooth radius), not from dual contouring. Revisit dual contouring only if cliff chunks look bevelled.
- [A] Surface nets on a closed field with a grid margin of one cell are watertight (every cell edge crossing yields a quad). Check manifoldness in a test and weld nothing by distance.

## 4. UVs, normals, masks

**Findings**
- [V] ProcThreeTree uses six padded charts of the 3D field, so its UVs are unwrapped but axis-based. Same URL as section 1.
- [A] Triplanar sampling needs no UVs, but costs three samples per map and blends normals. Ben Golus's write-up on triplanar normal blending was blocked here (403), so no method is cited. https://bgolus.medium.com/normal-mapping-for-a-triplanar-shader-10bf39dca05a
- [A] The surface-nets output has no seams, so triplanar suits shared tiling materials (many rocks, one set of maps). Baked per-rock maps (as ProcThreeTree) suit hero rocks only.
- [A] Normals from the SDF gradient (central differences) are smooth and need no mesh averaging. Tangents come from a triplanar axis basis, or `MikkTSpace` if UVs exist.
- [A] Moss and lichen mask: up-facing `max(0, n.y)` and curvature (Laplacian of the SDF, cavities collect moss) packed in vertex colour (R up-mask, G cavity, B strata id). A vertex mask is enough for mid and far levels; a texture is not needed.

**For us**
- [A] Default output: triplanar, no UVs, vertex colour masks, SDF normals. A `BakedUv` option is deferred until a hero rock needs it.

## 5. Detail Levels and simplification

**Findings**
- [V] `meshopt_simplify`: target error is relative (1e-2 is about 1% of the extents), `ErrorAbsolute` switches it to absolute, `LockBorder` keeps borders, `simplifyWithAttributes` takes attribute weights (normals about 1.0). MIT licence. The page says future versions may change output. https://github.com/zeux/meshoptimizer
- [V] The page documents no determinism guarantee, and says output may differ between versions. Same URL. Slice 4 read the source: [mesh-ops.md](mesh-ops.md) section 2 finds nothing OS-dependent, and the Golden Tests prove it on both OSes.

**For us**
- [A] Pin the meshoptimizer version in the hash of the Generator version, so a library update bumps the version and the goldens (ADR 0006).
- [A] Do not take level N from level N-1 by simplifying the simplified mesh. Simplify each level from level 0 with a growing absolute error, so error does not add up. Use `ErrorAbsolute` with the error in metres (a fraction of the rock size), and read back the achieved error for the bundle.
- [A] Keep silhouettes: weight normals, keep strata id and masks as attributes, and make Level 3 (shadow) from the surface-nets grid at half resolution only if simplification stalls at its target.
- [calc] Budgets, from procedural.md's tree table ratio (1 : 0.3 : 0.075 : 0.015): hero boulder (about 1 m) 8 000, 2 400, 600, 120 triangles. Pebble 400, 150, 50, 20. Cliff chunk (about 4 m) 16 000, 5 000, 1 200, 250. [A] ProcThreeTree's 588 to 2 700 triangles per rock is the same order as our Level 1 to 2.
- [A] Impostor: a rock needs one only when it is above about 2 m and seen over 100 m. Otherwise Level 3 is the last level.

## 6. Collision

**Findings**
- [V] Jolt convex hull settings: hull tolerance default 1e-3, higher tolerance means fewer vertices; input points need not be hull vertices; no documented point limit. https://jrouwe.github.io/JoltPhysics/class_convex_hull_shape_settings.html
- [V] CoACD: MIT licence, SIGGRAPH 2022 (TOG 41(4)); stochastic, so a fixed `--seed` is needed; C++ with CMake. https://github.com/SarahWeiii/CoACD
- [V] V-HACD: BSD-3-Clause; archived, the page recommends CoACD. https://github.com/kmammou/v-hacd

**For us**
- [A] A rock is mostly convex. Level 3 vertices go to Jolt as one convex hull with a tolerance of 1% of the size. Concave chunks (an arch, a cliff face) use a few hulls from our own SDF split: cut at the Voronoi planes already in the Recipe, then hull each cell. This is pure C#, needs no native tool, and is deterministic.
- [A] Do not ship CoACD or V-HACD in the runtime. Allow CoACD (MIT) as a cook-time tool only if the cell split proves too coarse; fix its seed from the Recipe Seed.

## 7. RockRecipe, bundle, determinism, tests

**For us**
- [A] `RockRecipe` fields: `Seed`, `ShapeClass` (Boulder, Slab, Pebble, CliffChunk), `Size` (metres, three axes ratio), `Roundness`, `Roughness` (noise amplitude and octaves), `Fractures` (cell count 0..8), `Strata` (count, thickness variance, tilt, two-seed split), `Porosity` (optional), `LowPoly`, `DetailBudgets`.
- [A] Bundle: vertex and index buffers per level (position, SDF normal, tangent, colour masks), bounds per level, achieved error per level, switch-distance hint, `ImpostorRequest`, Level 3 convex hull and optional cell hulls, mass and centre of mass from the voxel volume.
- [A] Determinism traps: iterate cells in a fixed x, y, z order; no `Parallel.For` with float reduction (sum volume per slab, then in slab order); no fused multiply-add differences, so use the restricted arithmetic and the project hash for noise; no `Dictionary` order for vertex dedupe (use the cell index as the vertex id); sort hulls by cell id; meshoptimizer version in the Generator version. If marching cubes is ever used, keep one table and never regenerate it.
- [A] Tests (few): one golden hash per shape class at Level 0 and Level 3, a property test that every level is closed and manifold with bounds containing it, one budget test (triangle count within each level's budget, error within 1% of size), one test that the same Recipe on two thread counts gives equal hashes.

## 8. Answers from slice 9: an exact hull, manifold nets, simplifier folds

**Findings**
- [V] Shewchuk: orientation tests reduce to the sign of a determinant, and a fully robust convex hull needs only an exact orientation test. A floating-point determinant can have the wrong sign near zero. https://people.eecs.berkeley.edu/~jrs/papers/robustr.pdf , https://www.cs.cmu.edu/~quake/robust.html
- [S] Quickhull (Barber, Dobkin, Huhdanpaa 1996) gets robustness from tolerances and merged "thick" facets, not exactness. https://dl.acm.org/doi/pdf/10.1145/235815.235821 (Qhull's pages failed TLS here).
- [V] Jolt: `ConvexHullShapeSettings` takes any points, interior ones included, and builds its own hull with `cMaxPointsInHull` 256. `mHullTolerance` defaults to 1e-3. `ConvexHullBuilder` takes a vertex limit and floating-point tolerances, so its result is not exact. https://raw.githubusercontent.com/jrouwe/JoltPhysics/master/Jolt/Physics/Collision/Shape/ConvexHullShape.h , https://raw.githubusercontent.com/jrouwe/JoltPhysics/master/Jolt/Geometry/ConvexHullBuilder.h
- [V] Melax's vertex-limited hull in Bullet adds the point farthest above a face until `vlimit` runs out, then stops. Points left outside are ignored, so a limited hull need not hold its input. https://raw.githubusercontent.com/bulletphysics/bullet3/master/src/LinearMath/btConvexHull.cpp
- [V] 0fps: surface nets "can create non-manifold vertices", while marching tetrahedra always give manifolds. Same URL as section 3.
- [S] Nielson's Dual Marching Cubes (2004) and Manifold Dual Contouring (Schaefer, Ju, Warren 2007, https://dl.acm.org/doi/10.1109/TVCG.2007.1012) place one vertex per marching-cubes patch, not per cell. No source read here proves the result always manifold.
- [V] meshoptimizer: `meshopt_simplify` "follows the topology" but checks no global manifold property. `simplifySloppy` ignores topology. https://github.com/zeux/meshoptimizer
- [meas] Over 800 rocks, one vertex per patch (crossing edges joined along cell faces, an ambiguous face pairing each inside corner's two edges) left one raw mesh with an edge on four quads: a handle a cell thin. The simplifier left folds (two triangles on the same three vertices facing opposite ways) in 1 level in 100. At Roughness 1 it also pinched vertices into two fans.

**For us**
- [A] Hull: snap points to a 65,536-step grid, so every orientation is the exact sign of a 64-bit determinant (differences below 2^17, normals below 2^35, plane tests below 2^54). Add farthest points first, as Quickhull and Melax do, up to `PhysicsDescription.MaxHullPoints` (64, within Jolt's 256). Then scale about the vertices' mean by the least factor that brings every Level 0 vertex inside, plus 10 ppm. The result holds every level, as their vertices come from Level 0. This replaces "Level 3 vertices with a 1% tolerance" (section 6), as a hull of Level 3 does not hold Level 0.
- [A] Mesher: one vertex per patch. Check each raw mesh and level closed and manifold (sorted corners: each directed edge once with a twin, each vertex one fan), and each level of positive volume: meshoptimizer can simplify a closed mesh to a tetrahedron turned inside out. If the raw mesh fails, mesh a grid shifted by a fraction of a cell; from the third grid, drop noise octaves and strata relief, as detail finer than a cell makes the handles. Drop folds after each simplification. If a level still fails, simplify to 90% and 80% of its budget, then fall back to a convex hull within the budget, on Level 0 vertices and not grown, so the collider still holds it.
- [meas] Budgets: a cliff chunk at 16,000 needs about 1 KiB of scratch per triangle of Level 0's budget, so a rough one passed the Generation Scheduler's 16 MiB. Its default budgets are 12,000, 3,600, 900 and 180 (the tree ratios), and rough rocks coarsen their grid to fit.

## Choices this drives

- **Mesher:** surface nets with one vertex per patch and SDF gradient snapping, checked manifold (section 8); no dual contouring or marching cubes at first. Recorded in [procedural-content.md](../design/procedural-content.md#rocks).
- **Levels:** every level is simplified from Level 0 by `meshopt_simplify` with absolute error; budgets as in section 5 (the cliff chunk's as in section 8), stored in `RockRecipe.Details`. The budgets table has a rock column.
- **Surface:** triplanar with vertex colour masks; no UVs by default.
- **Collision:** one exact convex hull from Level 0, grown to hold it (section 8); Voronoi-cell hulls only if concave chunks need them; CoACD only as an optional cook tool.
- **Dependencies:** meshoptimizer (MIT) only. Credit it in [third-party-notices.md](third-party-notices.md).
