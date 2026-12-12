# Cube-sphere LOD and face maths (M2 slice 13)

Primary-source follow-up to [cube-sphere-terrain.md](cube-sphere-terrain.md). Legend: [V] verified at the source this session, [S] secondary source, [M] memory/unverified, [calc] computed here. Both sources are permissive (CDLOD MIT, S2 Apache-2.0): formulas are restated, no code is copied.

## 1. CDLOD ranges and morph

Sources: [paper](https://aggrobird.com/files/cdlod_latest.pdf), [CDLODQuadTree.cpp](https://github.com/fstrugar/CDLOD/blob/master/source/BasicCDLOD/CDLODQuadTree.cpp), [CDLODQuadTree.h](https://github.com/fstrugar/CDLOD/blob/master/source/BasicCDLOD/CDLODQuadTree.h), [CDLODTerrain.vsh](https://github.com/fstrugar/CDLOD/blob/master/source/BasicCDLOD/Shaders/CDLODTerrain.vsh). Repo licence: MIT [V, [LICENSE](https://github.com/fstrugar/CDLOD/blob/master/LICENSE)].

| Item | Value | Tag |
| --- | --- | --- |
| Why ranges double | A child has 4x the triangles per area, so the distance must change by about 2 for even triangles per screen area (paper, "LOD distances and morph areas") | [V] |
| Paper rule | Each level's range is 2x the previous; the last range is the view distance | [V] |
| Code rule | `LODLevelDistanceRatio` r: widths of successive bands scale by r. Total = sum of r^i; `sect` = viewDist / total; range of level k from the finest = running sum of `sect * r^i` | [V] |
| Ratio in demo data | `LODLevelDistanceRatio = 2.0` in both shipped `.ini` files; demo rejects values outside 1.5-16 | [V] |
| Morph area | "usually the last 15%-30%" of each range (paper) | [V] |
| `morphStartRatio` default | 0.66 in the constructor, 0.667 in the header comment | [V] |
| Morph end | `morphEnd[L] = range[L]` | [V] |
| Morph start | `morphStart[L] = prev + (morphEnd[L] - prev) * ratio`, where `prev` is the previous level's morph START (not its end), starting from 0 | [V] |
| Morph factor | `morphK = clamp((d - mStart) / (mEnd - mStart), 0, 1)`, with `d` = 3D distance from camera to the unmorphed vertex. The code lerps `mEnd` 1% towards `mStart` so K reaches 1 slightly early | [V] |
| Vertex move | Vertices with an odd grid index slide to the even neighbour `(i - i/2, j - j/2)` by `morphK`; at 1 the mesh equals the coarser level | [V] |

Because `prev` is the previous morph start, real morph bands are a little wider than 33 % of the gap between ranges [calc from code]. Slice 13 may use the plain form (`morphStart = range * (1 - m)`) instead.

## 2. CDLOD selection

- **Traversal [V].** Recursive from the root. Each node has a 3D box. Skip a node if its box misses the sphere of radius `range[L]` around the camera (the parent covers it). Frustum-miss means "handled, select nothing".
- **Split test [V].** If the box also intersects the sphere of `range[L-1]` (next finer), recurse into the four children. Otherwise select the node.
- **Partial selection [V].** A node is selected only over those children that were not selected or culled themselves. The paper says this allows an earlier level exchange and gives the speed-up.
- **Frustum [V].** Box-vs-planes test while descending; a node fully inside skips the test for its children. Shadow cameras cull with their own frustum but select with the main camera.
- **Distance is 3D [V]**, so observer height needs no special case.

## 3. Neighbours differ by at most one level

- **Paper [V].** One node can morph between exactly two levels (its own and the next coarser). Too small a range gives seams, called "granularity issues". The fix is a larger range, fewer levels or a deeper tree.
- **Debug check in the code [V].** For every selected node of level above 0: the farthest point of its box from the camera must not exceed `morphStart` of the next coarser level (flag `m_visDistTooSmall`). Paraphrase: the whole node must finish inside the not-yet-morphing part of the coarser range.
- **Why it gives the rule [calc].** If every node of level L lies inside `morphStart[L+1]`, no vertex ever needs the level L+2 grid, so a neighbour can only be L-1, L or L+1.
- The paper says the check is "overzealous": a warning is not a seam, but it is the safe condition. It is not enforced by selection itself, only by choosing ranges, so we need our own balancing pass (see section 6).

## 4. Spheres

- The CDLOD paper has no spherical or planetary text [V: searched the whole text for sphere, planet, globe, curvature]. It morphs `xy` only and takes `z` from a heightmap.
- Our own plan is a per-vertex morph in 3D (see cube-sphere-terrain.md section 2) [reasoned].
- Screen-space error as the metric [V for formula only]: Cesium computes `error = geometricError * height / (distance * sseDenominator)` ([Cesium3DTile.js](https://github.com/CesiumGS/cesium/blob/main/packages/engine/Source/Scene/Cesium3DTile.js)). `sseDenominator` is `2 tan(fov/2)` [M]. The 3D Tiles spec only says geometric error is combined with distance and resolution; it gives no formula ([spec](https://github.com/CesiumGS/3d-tiles/blob/main/specification/README.adoc), "Geometric error") [V]. Ulrich's notes were not readable (see sibling doc) [S].

## 5. S2 face maths

Sources: [s2coords.h](https://github.com/google/s2geometry/blob/master/src/s2/s2coords.h), [s2coords_internal.h](https://github.com/google/s2geometry/blob/master/src/s2/s2coords_internal.h), [s2cell_id.cc](https://github.com/google/s2geometry/blob/master/src/s2/s2cell_id.cc), [cell hierarchy guide](https://s2geometry.io/devguide/s2cell_hierarchy).

**Faces [V].** `FaceUVtoXYZ`:

| Face | xyz(u,v) | U axis | V axis | Normal W |
| --- | --- | --- | --- | --- |
| 0 | (1, u, v) | (0,1,0) | (0,0,1) | +X |
| 1 | (-u, 1, v) | (-1,0,0) | (0,0,1) | +Y |
| 2 | (-u, -v, 1) | (-1,0,0) | (0,-1,0) | +Z |
| 3 | (-1, -v, -u) | (0,0,-1) | (0,-1,0) | -X |
| 4 | (v, -1, -u) | (0,0,-1) | (1,0,0) | -Y |
| 5 | (v, u, -1) | (0,1,0) | (1,0,0) | -Z |

(i,j), (s,t), (u,v) are right-handed on every face; `(face,u,v,w)` is a right-handed frame [V]. Face from a point: largest `|component|`, plus 3 if negative [V].

**Quadratic projection (S2 default) [V]:**
- ST to UV: `s >= 0.5 ? (4s^2 - 1)/3 : (1 - 4(1-s)^2)/3`.
- UV to ST: `u >= 0 ? 0.5*sqrt(1 + 3u) : 1 - 0.5*sqrt(1 - 3u)`.
- Header table: area ratio 2.082, edge ratio 1.802, diagonal ratio 1.932 (linear 5.200/2.117/2.959, tangent 1.414/1.414/1.704). Uses only + - * / sqrt.

**Levels [V].** `kMaxCellLevel = 30`; `kLimitIJ = 2^30`. `STtoIJ(s) = clamp(floor(2^30 * s), 0, 2^30 - 1)`; a leaf `i` starts at `s = i / 2^30`. A cell of level L spans `2^(30-L)` leaf steps per side.

**Cell id [V].** 3 face bits, 2 bits per level (Hilbert position), a trailing 1 bit as level marker. Face curves link into one loop; odd faces are mirrored. Orientation has two flags (swap, invert); small tables map subcell to position and give the child's orientation change. Hilbert order is not needed by us [reasoned]: we key nodes by (face, level, x, y).

**Neighbours [V].** `FromFaceIJWrap`: clamp `(i,j)` to `[-1, 2^30]`, convert to (u,v), clamp just outside +-1, make XYZ with `FaceUVtoXYZ`, project back with `XYZtoFaceUV` (new face, new u,v), then ST, then IJ. `GetEdgeNeighbors` applies this to the four offsets of one cell size, using a fast path when still on the face. Vertex neighbours give 3 cells at the 8 cube corners.

**Licence [V].** S2 is Apache-2.0 ([LICENSE](https://github.com/google/s2geometry/blob/master/LICENSE)). The mapping is maths, restated here in our own code. A NOTICE or licence header is needed only if source is copied [M: legal reading, not advice]. Credit S2 in a code comment.

## Consequences for slice 13

1. **Range ratio:** 2.0, as in CDLOD's data [V] and the paper. Keep it a tunable constant; allow up to 3 if the condition below fails.
2. **Morph region:** the last 25 % of each range (inside the paper's 15-30 %); `morphK = clamp((d - mStart) / (mEnd - mStart), 0, 1)` with `d` the 3D camera-to-vertex distance. Use the plain form: `mStart = range * 0.75`.
3. **Balancing rule** (superseded: slice 13 balances inside selection, see [universe-surfaces.md](../design/universe-surfaces.md)): after selection, check for each node that its farthest box point is within `morphStart` of the next coarser level. Then add a pass that splits any node whose neighbour is more than one level finer, until stable. Test: neighbour difference at most 1 for random cameras.
4. **Face table:** use the S2 table above verbatim (faces 0-5 = +X, +Y, +Z, -X, -Y, -Z), so any S2 knowledge applies.
5. **Mapping:** quadratic ST/UV formulas above; with `s = 0.5*(a+1)` where `a` is the face-local coordinate in [-1,1]. Round-trip test to 1e-12.
6. **Canonical edge and corner rule** (superseded: slice 13 gets bit-identical vertices from one arithmetic route, no owner face, see [universe-surfaces.md](../design/universe-surfaces.md)): a shared edge or corner vertex is computed once, from the lowest face index touching it, on the integer lattice; the other faces copy that result. S2 does not give this (it clamps and re-projects); this is our rule [reasoned].
7. **Neighbour lookup:** S2's method: step the integer index by one cell; if it leaves `[0, 2^L)`, build the point just outside the edge, find the face by the largest axis, convert back. It is exact on integer lattices and needs no 6x4 rotation table. Corners give only 3 neighbours.
8. **Selection metric** (superseded: slice 13 selects by screen-space error, whose ranges double per level as CDLOD's do): keep distance ranges (CDLOD) for slice 13; the screen-space-error form (`eps * H / (d * 2 tan(fov/2))`) is the later option for per-node geometric error.
9. **Licence note:** record in the code comment that formulas come from S2 (Apache-2.0) and CDLOD (MIT); no NOTICE entry unless code is copied.
