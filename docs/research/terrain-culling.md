# Terrain culling research (CaelithasEngine) - 2026-12

Date: 2026-12-14. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: M3 slice 13: horizon bounds for a Node with relief, the 2:1 balance, eviction order. Cesium's basic horizon test is in [gpu-driven-culling.md](gpu-driven-culling.md#8-terrain-nodes); CDLOD ranges and the safe condition in [cube-sphere-lod.md](cube-sphere-lod.md).

## 1. Cesium's occludee point with relief

**Findings**
- [V] Cesium tests one point per tile, not a sphere. Everything is in scaled space, where the ellipsoid is the unit sphere. With camera `c`, `h2 = |c|^2 - 1`, `vt = q - c` and `d = -(vt.c)`, the point `q` is hidden if `d > h2` and `d^2/|vt|^2 > h2`. With the camera inside (`h2 < 0`) it is hidden if `d > 0`: https://github.com/CesiumGS/cesium/blob/main/packages/core/Source/EllipsoidalOccluder.js
- [V] The point lies on a direction `n` from the centre (the tile's centre, normalised in scaled space). For each vertex `v` with `m = max(1, |v|)`, `cos a = v̂.n` and `cos b = 1/m`, the needed distance is `1/cos(a + b)`. The point is `n` times the largest of these. If any value is negative (`a + b` past 90°), there is no point and the tile is never horizon-culled. Vertices below the surface count as on it. Same file; derivation: https://cesium.com/blog/2013/05/09/computing-the-horizon-occlusion-point/
- [V] Heightmap tiles build the point from all vertices, skirts included (`HeightmapTessellator.js`). Without one, `computeOccludeePoint` uses the four corners at the maximum height. Heights come from the mesh, else the header, else the nearest ancestor: https://github.com/CesiumGS/cesium/blob/main/packages/engine/Source/Scene/GlobeSurfaceTileProvider.js
- [V] quantized-mesh stores the point in its header, "ellipsoid-scaled". Its min and max heights may be looser than the vertices: https://github.com/CesiumGS/quantized-mesh

**For us**
- [A] Our bodies are spheres: scaled space is one division and the test is exact. `TerrainEye.BelowHorizon` now tests each Node's bounding sphere against one body-wide ball. For coarse Nodes near the horizon the sphere rises well above the Node's maximum height, so Cesium's point is tighter. Measure the Nodes each keeps.

## 2. Terrain below the occluder

**Findings**
- [V] Since 2019 (PR #8397), when a tile's minimum height is below 0, Cesium shrinks the ellipsoid by that height (`radii + minimumHeight`). It uses the shrunk ellipsoid both to build the tile's point and to scale the camera at test time (`...PossiblyUnderEllipsoid`). One global ellipsoid was rejected for its extra draws and because providers may not know the global minimum: https://github.com/CesiumGS/cesium/pull/8397
- [V] Not strictly conservative: the real occluder is the lowest ground along the sight line, not the tile's own. The review notes a tile above the ellipsoid can be culled wrongly when lower terrain lies between; "admittedly a bit contrived". Same PR.
- [V] The skirts are not part of the tile's `minimumHeight`: it is taken before they are lowered (`HeightmapTessellator.js`).

**For us**
- [A] One ball per body at its lowest ground is strictly conservative while the drawn surface stays above it. `TerrainStreamer` already uses the lowest root `Bounds.Min`. Keep it.
- [calc] The drawn surface dips below the vertices: flat triangles by up to `s^2/(4r)`, morph chords (span `2s`) by `s^2/(2r)`, for vertex spacing `s` at radius `r`. The worst is a level-0 facet (level 0 never morphs): `s = (π/2) r / 64` gives `1.5e-4 r`, about 1 km on an Earth-sized body. A wrong cull stays within about the pixel error, since `NodeError` exceeds the sag. Accept it, or lower the ball by the coarsest selected level's sag.
- [calc] A camera 2 m above a 6,371 km ball has `h2 ≈ 6e-7`, about 5 float ulps at 1.0. Keep the test on the CPU in double; the GPU must not repeat it in float.

## 3. Outerra and Proland

**Findings**
- [V] Outerra: no first-party post on horizon culling or per-tile height bounds was found. The nearest (2012) is frustum culling: each tile is an axis-aligned box in its own sheared space, the planes moved there by the inverse transpose, the far plane unused: https://outerra.blogspot.com/2012/11/view-frustum-culling-of-sphere-mapped.html
- [S] Cesium's terrain roadmap (issue #526, via search results) cites that post for a better occludee point.
- [V] Proland (INRIA, BSD) on a sphere treats the horizon as one more plane per tile. The normal is the camera position `C` (from the planet centre) and the offset is `w = sqrt((|C|^2 - rm^2)(rM^2 - rm^2)) - rm^2`, with `rm = R + min(0, zmin)` and `rM = R + zmax`. A tile is hidden when all its hull points satisfy `C.p + w <= 0`. The hull is the four corners at `zmin` on the sphere, plus the same corners scaled by `f = sqrt(dx^2 + dy^2 + dz^2) / (zmin + R)`, which covers the bulge and `zmax`. https://github.com/LarsFlaeten/Proland_dev/blob/master/core/sources/proland/terrain/SphericalDeformation.cpp (mirror of the INRIA release)
- [V] Proland also keeps a 256-bin horizon line of front-to-back occluder boxes while the camera is below the root's `zmax`. Tiles read `zmin`/`zmax` back from the GPU and inherit the parent's range until then (`TerrainNode.cpp`, `TerrainQuad.cpp`, `TileSamplerZ.cpp`).

**For us**
- [A] Proland's plane is the same geometry in closed form, with the tile's own `rm`, so section 2's caveat applies.
- [A] With a fixed body-wide `rm`, Cesium's point is computed once per Node and cached beside its bounds; Proland's form needs a square root per Node per Frame. Prefer the point.
- [A] Inheriting a parent's range is unsafe where finer levels add relief; ours come from `ISurface.Bounds` per Node.

## 4. CDLOD culling and bounds

**Findings**
- [V] The reference `LODSelect` tests each Node's box (min and max height from the heightmap, parents taking the union of their children) against the frustum planes. A Node fully inside skips the test for its children, and children outside the frustum are dropped from the parent's draw. The quadtree has no occlusion or horizon code: https://github.com/fstrugar/CDLOD/blob/master/source/BasicCDLOD/CDLODQuadTree.cpp
- [V] The morph moves a vertex's x and y, then samples the height again at the moved point, filtered while morphing. A morphed vertex therefore stays inside the Node's box. There are no skirts: https://github.com/fstrugar/CDLOD/blob/master/source/BasicCDLOD/Shaders/CDLODTerrain.vsh
- [M] The paper's text could not be extracted this session.

**For us**
- [A] Our morph moves odd vertices onto chords, which sag below the ends on a sphere (section 2), so bounds need slack below only. Frustum and Hi-Z bounds must contain the skirts; the horizon point need not, as lower points never raise it.

## 5. Keeping the 2:1 balance

**Findings**
- [V] Three ways, from Pajarola's survey (UCI-ICS-02-01): https://www.ifi.uzh.ch/dam/jcr:ffffffff-82b7-d340-0000-00001b05348a/UCI-ICS-02-01.pdf
  - **Propagate.** Sivan and Samet split parents (the survey adds neighbours too); ROAM and RTIN force a neighbour's split first. Per Evans et al., a split at level `l` forces no finer split and at most two triangles per coarser level, so it ends.
  - **Dependencies.** Lindstrom et al. 1996 follow the dependency chain and activate every ancestor.
  - **Saturate.** Pajarola's RQT raises each error to the maximum along the dependency graph. A plain top-down pass then yields a restricted quadtree without "forced splits".
- [V] SOAR (Lindstrom and Pascucci 2001) makes saturation view-dependent. It saturates the error, `δ*_i = max(δ_i, max_j δ*_j)`, and nests the balls, `r_i = max_j(|p_i - p_j| + r_j)`. It tests the projected error at the nearest point of the ball, and the same nested balls drive frustum culling. The paper calls following dependency chains inefficient: https://computing.llnl.gov/sites/default/files/Visualization%20of%20Large%20Terrains%20Made%20Easy.pdf
- [V] No primary source found measures the extra Nodes that forcing adds.

**For us**
- [calc] Forcing in our quadtree: a level-`L` split needs its four same-level neighbours. Two are siblings, so at most two coarser Nodes must split per level climbed. Each adds three Nodes, so forcing costs at most 6 Nodes per level climbed.
- [calc] Saturation for Node balance: the Nodes whose split needs a Node of width `W` to split lie within about `0.8 W` of its centre. Summed over the levels, the nested ball is at most about `1.6 W` larger. Error already doubles per level, so only the ball needs nesting.
- [A] Saturation is stateless and order-free but adds a ring of Nodes everywhere; forcing adds only the minimum but is a fix-up pass. Both lift the pixel-error floor. The residency gate still needs the refusal rule as a backstop.

## 6. Eviction in shipped streamers

**Findings**
- [V] CesiumJS globe: every tile the traversal visits, culled and level-0 ones included, goes to the list's head. `trimTiles` frees from the tail while the count exceeds `tileCacheSize` (default 100), stops at the first tile used this Frame (so it may overrun) and skips tiles still loading. Pure LRU, no screen-error priority: https://github.com/CesiumGS/cesium/blob/main/packages/engine/Source/Scene/TileReplacementQueue.js , `QuadtreePrimitive.js`
- [V] CesiumJS 3D Tiles: tiles touched this Frame move behind a sentinel; unloading runs from the least recently used up to it while memory exceeds `cacheBytes` (default 512 MiB): https://github.com/CesiumGS/cesium/blob/main/packages/engine/Source/Scene/Cesium3DTilesetCache.js
- [V] cesium-native: a tile no view references joins `TileUnloadQueue`, an "LRU list of tiles eligible for content eviction", unloaded while data exceeds `maximumCachedBytes`, under a time budget. A referenced child references its parent, so the path to the root survives: https://github.com/CesiumGS/cesium-native/blob/main/Cesium3DTilesSelection/src/TilesetContentManager.cpp , `Tile.cpp`
- [V] id Tech (van Waveren 2012, §5.2): finer mip pages go first, then the least recently used; the coarsest page is "pinned down" as a fallback. Thrashing is met by budget (§3.5): above a high-water mark of resident pages seen the feedback LOD bias rises, below a low-water mark it falls: https://mrelusive.com/publications/papers/Software-Virtual-Textures.pdf
- [V] Unreal virtual textures: each pool evicts the "least recently seen tile"; each texture usually locks one page; an oversubscribed pool raises a mip bias: https://dev.epicgames.com/documentation/en-us/unreal-engine/virtual-texture-memory-pools-in-unreal-engine

**For us**
- [A] None orders victims by screen-space error. All protect what this Frame used, pin the coarsest data, and meet oversubscription by coarsening requests (our pixel-error budget). Van Waveren's finest-level-first is the cheap stand-in for priority.
- [A] Cesium protects visited but culled tiles for the current Frame only; ours stay one Frame more, so a turning View does not evict them.

## Choices this drives

1. Horizon: keep one occluder ball per body at its lowest root minimum (strictly conservative, unlike Cesium's per-tile one). Optionally lower it by the coarsest selected level's sag. Test in double on the CPU.
2. Try a cached Cesium-style point per Node (corners and centre direction at its maximum height; none past 90°) against today's bounding-sphere test, counting the Nodes kept.
3. Frustum and Hi-Z bounds contain skirts and the morph's sag below; horizon points use maximum heights only.
4. Balance: try forced splitting (at most 6 Nodes per level climbed) and nested-ball saturation (about 1.6 Node widths); keep the refusal rule behind the gate. Adopt whichever fits the default pool at 1440p.
5. Eviction: untouched first, then lowest screen-error priority, then LRU (or finest level first, as a simpler tie-break). Roots pinned, ancestors protected, culled Nodes held one Frame more. Oversubscription stays with the pixel-error budget.
6. Licences [V]: CesiumJS and cesium-native are Apache-2.0, CDLOD is MIT, Proland is BSD. Write our own code from the maths.
