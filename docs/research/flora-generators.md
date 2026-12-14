# Flora Generators research (CaelithasEngine) - 2026-12

Date: 2026-12-14. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. [calc] = our arithmetic, [A] = analysis.

Scope: tree, bush and grass **Generators**: skeleton method, mesh, **Detail Levels** from one skeleton, wind weights in vertex data, colliders, cost, and the Recipe and bundle fields. Wind data is in [flora-wind.md](flora-wind.md). Settled elsewhere: the level table in [procedural.md](../design/procedural-content.md#detail-levels-and-impostors); vegetation survey in [rendering.md](rendering.md) section 3. **Impostor** baking and GPU **Scatter** are out of scope.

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
- [V] Runions details, re-read for slice 7: `dk` given in multiples of D (2D to 20D), `di` 8D, 17D or unlimited; pipe exponent "usually between 2 and 3"; a tip with no points stops, and the paper does not treat pulls that cancel, so a zero-length guard is ours. Same PDF.
- [V] Weber-Penn, re-read: child radius = parent radius times `(child length / parent length)^RatioPower`, capped by the parent's radius where it grows; conical `ShapeRatio` = 0.2 + 0.8r. Same PDF.
- [A] As built (slice 7): nearest-node updates run incrementally over new nodes in index order with strict `<`, so ties keep the older node; pulls are summed in point order; a duplicate-step guard stops a tip that would retrace itself.

## 3. Mesh from the skeleton

**Findings**
- [V] Runions et al. build limbs as generalised cylinders on the skeleton axes (Bloomenthal 1985, cited by the paper). Same PDF as section 2.
- [V] Rotation-minimising frames by double reflection (Wang, Jüttler, Zheng and Liu 2008, Table I): two reflections per step, only dot products, a cross product and two divisions, fourth-order accurate against second order for Bloomenthal's rotation method. https://www.microsoft.com/en-us/research/wp-content/uploads/2016/12/Computation-of-rotation-minimizing-frames.pdf

**For us**
- [A] Per limb: rings at a spacing set by curvature and radius, `sides` per level, frames by double reflection from the parent's frame (no trig, so `DetMath` is not needed). Children start inside the parent tube with a collar ring, no boolean join.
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
- [V] ProcThreeTree's `lod.js` does not keep area: survivors grow by at most `keep^-0.43`, so projected area falls to about `keep^0.14` (80% at a quarter of the cards). Section 1's file.
- [calc] Measured in slice 7, against a 160² orthographic coverage grid along x, y and z over 8 Seeds per species: merging with the area kept covered 10% to 75% **more** than Level 0, because Level 0's cards clump along twigs and overlap, and a few big cards overlap less.
- [A] As built instead: a merged card keeps its members' summed shadow along each axis (normal from the signed sums, area from their length) and moves into the crown by as much as it grew. Each coarser level then rasterises its cards on a 96² grid per axis, compares with Level 0, and scales its shadow per axis by `ratio^1.25` (clamped), up to four times, stopping within 2%. Coverage then stays within 0.97 to 1.06 of Level 0 on the 160² grid, and within 15% for every Seed of 1 000 per species.

## 5. Wind data

Trees: see [flora-wind.md](flora-wind.md) (SpeedTree, Pivot Painter, Crysis, Unity, and the Wind Word as built). Grass:

**Findings**
- [S] Ghost of Tsushima grass (GDC 2021): cubic Bezier GPU blades, 15 vertices high, 7 low, blended at the switch; distant tiles double in size with the same blade count; texture at the far end. Summaries only. https://gdcvault.com/play/1027033/Advanced-Graphics-Summit-Procedural-Grass

**For us**
- [A] Grass: blade vertices 7 near, 5 mid, then a 2-triangle card, then terrain texture. Wind weight is `t^2` along the blade, computed in the shader from UV, so grass needs no wind word. Density by distance is for Scatter: halve blades per ring, as Ghost of Tsushima does.

## 6. Colliders

**Findings**
- [V] Fitted to mesh rings (section 1).

**For us**
- [A] As built (slice 7): trunk capsules `clamp(3 + H/6, 4, 6)` up to where the trunk thins below a third of its foot radius; Limbs mode adds up to 8 order-1 limbs by `length * r^2`, skipping `r` under 0.2% of height, each from its root to 60% of its length with the radius at 30%; mass from the skeleton's frustums at 750 kg/m³.
- [A] Fit from the skeleton, not the mesh: one capsule per trunk segment of the first 4 to 6 m, radius from the pipe model, and up to 8 limbs ranked by `length * radius^2` above a radius floor. A mesh fit would depend on `sides`. `ColliderMode`: None, Trunk, Limbs. Forest Scatter uses Trunk only.

## 7. Cost of one tree

**Findings**
- [V] Runions 2007: seconds to minutes (section 2).

**For us**
- [calc] Measured in slice 7 (Release, one thread, shared machine, `Tree.<Species>` in the Bench tool): a whole tree, all four levels, colliders and skeleton, takes 20 to 25 ms. The skeleton takes 0.1 ms (Weber-Penn) to 3 ms (space colonisation, 1 200 points); slice 4's `ToDetailLevel` (cache order, meshlets) about 13 ms over the four levels; our meshing and coverage about 6 ms. It allocates only the output.
- [A] Spike targets were: Weber-Penn skeleton under 0.5 ms; space colonisation (N = 2 000, cell grid) under 5 ms; meshing all four levels under 3 ms. Runs on a worker; under 10 ms per tree suffices. Use pooled buffers.

## Choices this drives

- **One `TreeGenerator`, two internal skeleton builders** (Weber-Penn, space colonisation); bushes use the second, with grass a separate `GrassGenerator`. No GPL source.
- **`TreeRecipe`:** Seed, Species (a named Recipe, not a preset), Height, Algorithm, CrownShape (envelope kind, width ratio), TrunkRadius, PipeExponent, SegmentLength, AttractionPoints, KillDistance, InfluenceRadius, Droop, LeafKind, LeafSize, LeafAreaIndex, BarkTileMetres, Sides, DetailBudgets, LowPoly, WindStiffness, ColliderMode.
- **`BushRecipe`:** Seed, Height, Spread, Stems, ShellBias, LeafKind, LeafAreaIndex, DetailBudgets, WindStiffness. **`GrassRecipe`:** Seed, BladeHeight, BladeWidth, Bend, ClumpRadius, TintVariation, BladeVertices (7, 5, 4), WindStiffness.
- **Bundle:** `FoliageBundle { Levels[4] { Vertices FoliageVertex[], Indices, Bark and Leaf submesh ranges, Bounds with sway }, SwitchHints, ImpostorRequest, Capsule[], WindParams (stiffness, trunk bend height), Hash }`. 
- **Vertex:** 32 bytes as in [flora-wind.md](flora-wind.md) section 5. As built, the generator writes the Wind Word into `MeshFileVertex.Color` and the renderer packs it.
- **Tests (golden and budget):** golden hash of skeleton and of each level's bytes per species, Windows and Linux; triangles at most the budget and above 70% of it for 100 Seeds per species; each level smaller than the last; projected area of each level within 15% of level 0 from six axes; wind invariants (root weight 0, rising along a limb, bark flutter 0); capsule count and radius bounds; pooled rebuild allocates nothing. Cost (ms) is shown in Preview, not asserted.
- **Design doc change:** procedural.md "Trees" and "Detail Levels and Impostors" should name the 4-byte wind word, the skeleton-fitted colliders and the leaf-area-preserving merge; rendering.md section "Scatter rendering" should note grass blade levels (7, 5, 4 vertices, then card).
