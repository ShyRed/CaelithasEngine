# Flora Generators research (CaelithasEngine) - 2026-12

Date: 2026-12-14. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. [calc] = our arithmetic, [A] = analysis.

Scope: tree, bush and grass **Generators**: skeleton method, mesh, **Detail Levels** from one skeleton, wind weights in vertex data, colliders, cost, and the Recipe and bundle fields. Settled elsewhere: the level table in [procedural.md](../design/procedural-content.md#detail-levels-and-impostors); vegetation survey in [rendering.md](rendering.md) section 3. **Impostor** baking and GPU **Scatter** are out of scope.

## 1. ProcThreeTree (reference)

**Findings**
- [V] MIT licence, JavaScript on Three.js. https://github.com/SamG-Coder/ProcThreeTree (LICENSE read from the raw file). A tree is a JSON Recipe (seed plus parameters). Branch collars add rings to existing tubes. Grass and flowers are cutout cards, 2 to 8 triangles per clump (README).
- [V] A tube is a grid of rings: `rows x sides`, with a repeated seam column (`sides + 1` vertices per ring). Each level decimates the same grids by a factor. Small details are thinned first, closed stems keep at least 3 sides, and leaf cards drop from the full set to a crossed pair, then one card. https://github.com/SamG-Coder/ProcThreeTree/blob/HEAD/src/lod.js
- [V] Switch points are a percentage of viewport height with hysteresis; the last mesh hands over to a 2-triangle Impostor. Same file.
- [V] Colliders are fitted to the generated mesh: ring centre and mean radius at fixed fractions of the trunk grid (7 rings, so 6 capsules), plus up to 8 limbs ranked by `length * radius^2`, skipping limbs thinner than 0.2% of tree height or entirely below 14% of it. https://github.com/SamG-Coder/ProcThreeTree/blob/HEAD/src/colliders.js
- [V] Wind is one RGBA8 attribute per vertex: R = weight along the card or branch (0 at the root), G = phase, B = flex, A = size in metres scaled to 255. https://github.com/SamG-Coder/ProcThreeTree/blob/HEAD/src/leaf-wind.js
- [V] Grass is vertex-only. The blade root is pinned and displacement scales with `uv.y^2`. Phase is the root's world xz dotted with a fixed vector, so a tuft moves together. Tile budgets (cells, blades per cell, steps): mobile 1200, 4, 2; balanced 3200, 6, 3; high 6400, 8, 4. A blade has `2 * steps + 1` vertices and one tip. https://github.com/SamG-Coder/ProcThreeTree/blob/HEAD/src/grass.js

**For us**
- [A] Copy the shape, not the code: reduce rings and sides; fit capsules from the same data; pack wind as 4 bytes. It is MIT, so a port keeps its notice, but our skeleton is not a mesh grid, so we gain little.

## 2. Skeleton methods

**Findings**
- [V] Space colonisation: attraction points fill a crown envelope; tips grow toward nearby points; points within the kill distance `dk` are removed; limb radius follows the pipe model `r^n = r1^n + r2^n`; the skeleton is meshed as generalised cylinders. Controls: N, `dk`, radius of influence `di`, node spacing D. N = 12000 gives fine branching, N = 375 with `dk = 20D` gives a few smooth branches. Points near the envelope give shrub shells. 2007 timing: seconds to minutes at 3 GHz, strongly dependent on D. https://diglib.eg.org/bitstream/handle/10.2312/NPH.NPH07.063-070/063-070.pdf
- [V] Weber-Penn 1995: per-level parameters (down angle, rotation, branch count, length, curve resolution and curve, each with a variation), stems as near-conical tubes of `CurveRes` segments, splits, and a `Shape` function giving branch length along the trunk (0 conical, 6 inverse conical, 8 pruning envelope). https://courses.cs.duke.edu/cps124/fall01/resources/p119-weber.pdf
- [S] Blender Sapling Tree Gen implements it and is GPL. https://docs.blender.org/manual/en/3.3/addons/add_curve/sapling.html . Other mature ports are GPL (friggog/tree-gen, Arbaro); a C# port is MIT but unchecked (aidannewsome/weber-penn-net). (a GitHub issue survey, [S]: https://github.com/lobinuxsoft/kooch/issues/1447).
- [M] L-systems (Prusinkiewicz and Lindenmayer, The Algorithmic Beauty of Plants, free PDF https://algorithmicbotany.org/papers/abop/abop.pdf): parametric rewriting plus a turtle. Strong for herbs, ferns, bushes, flowers. Hard to steer toward a crown shape.

[A] Compared: Weber-Penn is cheap, direct (about 10 numbers per level) and regular, so best for conifers and stylised trees. Space colonisation looks organic and fills crowns but needs a neighbour search, so best for broadleaves and shrubs. L-systems are cheap and self-similar but hard to steer, so best for bushes, herbs and ferns.

**For us**
- [A] Keep procedural.md's choice: one tree Generator, two skeleton builders. Weber-Penn for conifers (one leader, conical `Shape`), space colonisation for broadleaves and shrubs. Bushes: space colonisation with a low envelope, many stems and shell-biased points.
- [A] Never copy Sapling or Arbaro (GPL); implement from the paper.
- [A] Space colonisation is determinism-sensitive: a point picks its nearest node, and ties and float sums change with order. Use `DetMath`, a fixed cell-grid iteration order, an integer-lattice tie-break, and sum forces in node index order. Points come from the **Seed**'s child streams.

## 3. Mesh from the skeleton

**Findings**
- [V] Runions et al. build limbs as generalised cylinders on the skeleton axes (Bloomenthal 1985, cited by the paper). Same PDF as section 2.
- [M] Parallel transport (rotation-minimising) frames avoid Frenet twist. Re-verify before citing.

**For us**
- [A] Per limb: rings at a spacing set by curvature and radius, `sides` per level, frames by parallel transport from the parent's frame. Children start inside the parent tube with a collar ring, no boolean join.
- [A] Bark UVs: `u` = angle times an integer repeat count chosen once per limb from its base radius (no shear along the limb); `v` = metres along the limb divided by the tile height; a duplicated seam vertex. 
- [A] Leaves: cards (two triangles) grouped in clusters on twigs, size and count from the leaf-area target, not per-level hand tuning. Leaves are a separate submesh because they are alpha-tested and the bark is not.
- [A] Tangents: `MeshDraft.Tangents` (slice 4) uses meshoptimizer's MikkTSpace-compatible generator and splits the seam vertex itself; see [mesh-ops.md](mesh-ops.md) section 3.

## 4. Detail Levels from one skeleton

**Findings**
- [V] ProcThreeTree's cut points scale rings, sides and leaf count together and keep a crossed card pair before a single card. Section 1.

**For us**
- [calc] Split of the 20 000 / 6 000 / 1 500 / 300 budgets, to tune per species: level 0 5 000 tube plus 15 000 leaf (7 500 cards); level 1 1 500 plus 4 500; level 2 400 plus 1 100; level 3 trunk, main limbs, few big cards.
- [A] Reduce by rule: drop limbs below radius `r_k`; sides 8, 6, 4, 3 (ring spacing grows too); merge leaf cards by a factor `m` and scale each merged card's area by `m` so the projected leaf area, and so the silhouette and the shadow, stay equal. A merged card takes the mean wind weights.
- [A] Wind weights are baked from the full skeleton before reduction, so every level moves alike.

## 5. Wind data

**Findings**
- [V] Crysis: main bend from the vertex's normalised height and a per-instance wind vector, limited to the original radius. Detail bend from vertex colour: R edge stiffness, G per-leaf phase, B leaf stiffness, A baked ambient occlusion. Four triangle waves (frequencies 1.975, 0.793, 0.375, 0.193) smoothed by `x^2 (3 - 2x)`. No byte counts given. https://developer.nvidia.com/gpugems/gpugems3/part-iii-rendering/chapter-16-vegetation-procedural-animation-and-shading-crysis
- [S] SpeedTree: weights on vertices, not bones; Global, Branch, Leaf and Frond motion; two levels of branch motion; ripple along normals. Search summaries of https://docs.speedtree.com/doku.php?id=advancewind (windgames page gave 403).
- [S] Pivot Painter 2.0 stores pivots and hierarchy in textures (a 16-bit RGBA pivot map, parent index as int-as-float, per-element random), needs a UV per element, raises the element limit from 3 000 to 30 000. Search summary of https://dev.epicgames.com/documentation/unreal-engine/pivot-painter-tool-2.0-in-unreal-engine .
- [S] Ghost of Tsushima grass (GDC 2021): cubic Bezier GPU blades, 15 vertices high, 7 low, blended at the switch; distant tiles double in size with the same blade count; texture at the far end. Summaries only. https://gdcvault.com/play/1027033/Advanced-Graphics-Summit-Procedural-Grass

**For us**
- [A] Pivot textures and a UV per element are not worth it: we know each vertex's limb and distance along it, so a lever weight is enough. Skip pivots in v1. If Preview shows limbs stretching, add a second 4-byte stream (pivot offset as 3 x unorm8 inside the tree bounds, plus a hierarchy index).
- [A] Wind word, 4 bytes (RGBA8, unorm): R `branch` weight (0 at the limb root to 1 at its tip, times limb stiffness, squared in the shader); G `phase` (per limb hash); B `flutter` (leaf edge and tip weight, 0 on bark); A `size` (limb arm length over tree height, sets the frequency, as ProcThreeTree). Trunk bend needs no data: use height over bounds, plus a per-instance stiffness and phase hash.
- [calc] Foliage vertex, 32 bytes: position f32x3 (12), normal snorm8x4 (4), tangent snorm8x4 with handedness (4), UV f16x2 (4), colour RGB plus AO unorm8x4 (4), wind unorm8x4 (4).  A tree with about 0.7 vertices per triangle over 27 800 triangles is about 0.6 MB.
- [A] Grass: blade vertices 7 near, 5 mid, then a 2-triangle card, then terrain texture. Wind weight is `t^2` along the blade, computed in the shader from UV, so grass needs no wind word. Density by distance is for Scatter: halve blades per ring, as Ghost of Tsushima does.

## 6. Colliders

**Findings**
- [V] Fitted to mesh rings (section 1).

**For us**
- [A] Fit from the skeleton, not the mesh: one capsule per trunk segment of the first 4 to 6 m, radius from the pipe model, and up to 8 limbs ranked by `length * radius^2` above a radius floor. A mesh fit would depend on `sides`. `ColliderMode`: None, Trunk, Limbs. Forest Scatter uses Trunk only.

## 7. Cost of one tree

**Findings**
- [V] Runions 2007: seconds to minutes (section 2).

**For us**
- [A] Not measured; spike targets. Weber-Penn skeleton under 0.5 ms; space colonisation (N = 2 000, cell grid) under 5 ms; meshing all four levels under 3 ms. Runs on a worker; under 10 ms per tree suffices. Use pooled buffers.

## Choices this drives

- **One `TreeGenerator`, two internal skeleton builders** (Weber-Penn, space colonisation); bushes use the second, with grass a separate `GrassGenerator`. No GPL source.
- **`TreeRecipe`:** Seed, Species (a named Recipe, not a preset), Height, Algorithm, CrownShape (envelope kind, width ratio), TrunkRadius, PipeExponent, SegmentLength, AttractionPoints, KillDistance, InfluenceRadius, Droop, LeafKind, LeafSize, LeafAreaIndex, BarkTileMetres, Sides, DetailBudgets, LowPoly, WindStiffness, ColliderMode.
- **`BushRecipe`:** Seed, Height, Spread, Stems, ShellBias, LeafKind, LeafAreaIndex, DetailBudgets, WindStiffness. **`GrassRecipe`:** Seed, BladeHeight, BladeWidth, Bend, ClumpRadius, TintVariation, BladeVertices (7, 5, 4), WindStiffness.
- **Bundle:** `FoliageBundle { Levels[4] { Vertices FoliageVertex[], Indices, Bark and Leaf submesh ranges, Bounds with sway }, SwitchHints, ImpostorRequest, Capsule[], WindParams (stiffness, trunk bend height), Hash }`. 
- **Vertex:** 32 bytes as in section 5, wind word as `branch`, `phase`, `flutter`, `size`.
- **Tests (golden and budget):** golden hash of skeleton and of each level's bytes per species, Windows and Linux; triangles at most the budget and above 70% of it for 100 Seeds per species; each level smaller than the last; projected area of each level within 15% of level 0 from six axes; wind invariants (root weight 0, rising along a limb, bark flutter 0); capsule count and radius bounds; pooled rebuild allocates nothing. Cost (ms) is shown in Preview, not asserted.
- **Design doc change:** procedural.md "Trees" and "Detail Levels and Impostors" should name the 4-byte wind word, the skeleton-fitted colliders and the leaf-area-preserving merge; rendering.md section "Scatter rendering" should note grass blade levels (7, 5, 4 vertices, then card).
