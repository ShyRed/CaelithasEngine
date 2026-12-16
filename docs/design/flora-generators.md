# Flora Generators: trees, bushes and grass

Status: trees built (M3 slice 7), bushes and grass built (M3 slice 8) · Part of [procedural.md](procedural.md); Detail Levels, Mesh Bundles and Impostor requests are in [procedural-content.md](procedural-content.md#detail-levels-and-impostors), the renderer's side in [foliage.md](foliage.md). Package: `CaelithasEngine.Procedural`.

## Trees
A tree Generator (`TreeGenerator`) grows a **Tree Skeleton** from its `TreeRecipe` and returns a `TreeBundle`: the Mesh Bundle, the skeleton and the tree's wind stiffness. `TreeSpecies` holds named Recipes (broadleaf, conifer, birch).

- **Skeleton:** space colonisation for broadleaves, Weber-Penn for conifers (`TreeGrowth`), with pipe-model radii. Both run in a fixed order on `DetMath`, so they are pure ([flora-generators.md](../research/flora-generators.md)).
- **Levels by rule from the one skeleton:** limbs thickest first while the tube share of the budget lasts, fewer sides and rings per level, frames by double reflection. Leaf cards fill the rest of the budget: Level 0's cards fix the leaf sites, and each coarser level merges runs of them.
- **Silhouette, not area:** merging with leaf area kept grew the silhouette by up to 75%, so a merged card keeps its members' shadow along each axis, and each level corrects that shadow until its coverage along x, y and z matches Level 0's. Every level stays within 15% of Level 0 from every axis.
- **Wind Word:** 4 bytes per vertex in `MeshFileVertex.Color`: branch lever, phase, flutter, size ([flora-wind.md](../research/flora-wind.md)). Trunk bend comes from height and `TreeBundle.WindStiffness`, so it needs no vertex data. The renderer packs it into its foliage vertex; `Renderer.CreateMesh(TreeBundle, ...)` carries the stiffness ([foliage.md](foliage.md)).
- **Colliders** come from the skeleton, not the mesh (`TreeColliders`: none, trunk, or trunk plus up to 8 limbs), so they do not change with the level.
- **Cost:** 20 to 25 ms per tree on one worker thread, about half of it in `MeshDraft.ToDetailLevel`. It allocates only its output.

## Bushes
`BushGenerator` grows a `BushRecipe` on the tree code and returns a `TreeBundle` ([small-flora.md](../research/small-flora.md)). `BushSpecies` holds the sample's shrub.

- **Skeleton:** space colonisation from several stems that rise from one root, splayed out, into a crown that starts near the ground; `ShellBias` keeps the crown's points out of its core, so the leaves form a shell. The trunk is a stub at the root, so every stem is an order-1 limb that sways.
- **Two levels and an Impostor:** a near mesh (2,400 triangles by default) and one far mesh (700), merged from the near mesh's leaves to cast its silhouette, which is Levels 1 to 3 alike within Level 3's budget. Bushes are small and many; a third mesh would cost memory and little else. A low-poly far mesh (175 triangles) covers only 85 to 88% of its near mesh. Levels that are the same object are one mesh: the renderer uploads it once and treats the levels as one, so it never draws it twice across a fade band.
- **Colliders:** one upright capsule around the stems when the bush `Blocks`, otherwise mass only. **Cost:** about 4.4 ms per bush.

## Grass
`GrassGenerator` turns a `GrassRecipe` into one **Clump**'s Mesh Bundle: no colliders and no Impostor, since GPU Scatter places it as visual-only ([small-flora.md](../research/small-flora.md)). `GrassSpecies` holds a meadow clump, wild flowers and ground cover.

| Level | Blades | Meadow clump (16 blades) |
| --- | --- | --- |
| 0 | 7 vertices: rows at 0, 1/3, 2/3 and the tip, on a quadratic Bezier | 80 triangles |
| 1 | 5 vertices: rows at 0, 1/2 and the tip | 48 |
| 2 | 4 vertices, straight; every second blade, twice as wide | 16 |
| 3 | A card: two crossed upright planes of three spikes with the blades' area, opaque | 6 |

- **No alpha test:** blades and the card are opaque geometry, drawn two-sided; only flower heads have a second slot. Flowers are stems with petal stars of 5, 4, 3 and 1 petals that keep their area; ground cover is short, wide blades lying low.
- **Wind Word:** as on trees; the lever rises linearly from root to tip and the shader squares it. Phase varies a little inside a clump; the instance's position hash gives the rest.
- **Budgets** (`DetailBudgets.Grass`, 96, 64, 32 and 12) hold the sample's clumps. A clump that does not fit, whose budgets rise, or whose card would cost no less than Level 2 (under 7 bare blades) is refused, and so is a low-poly request. **Cost:** 24 to 35 µs per clump.
