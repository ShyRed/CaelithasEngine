# Procedural content: Scatter, Detail Levels, trees and materials

Status: Scatter and Impostors spiked (M3 slices 1a and 1b), Mesh Bundles built (M3 slice 4), the rest designed · Part of [procedural.md](procedural.md), which holds Generators, Recipes, Seeds and determinism. Package: `CaelithasEngine.Procedural`.

How Generators place content on a Surface, hand the renderer their Detail Levels and Impostor requests, and produce materials.

## Scatter
Blue-noise placement by hash-priority thinning (Matern type II: each candidate has a hash priority and loses to any higher-priority neighbour within the radius), with density, slope and biome masks. It is order-independent and pulled: a tile reads only its neighbourhood's inputs and recomputes the neighbours' candidates, so nothing is persisted.

- **CPU Scatter is authoritative** for anything with collision or gameplay meaning (trees, rocks, bushes that block, harvestables). Rendering draws those instances from the CPU result, uploaded per Surface Chunk ([rendering.md](rendering.md)).
- **GPU Scatter is for visual-only instances** (grass, flowers, small debris, ground cover). It uses the same integer hash, so it is stable, but never feeds gameplay. Where it must match the CPU (grass suppressed under trees), a parity probe checks.

**Spike result (M3 slice 1b):** placement per Surface Chunk in compute with `Seed.At` in 64-bit integers and only `precise` float adds and multiplies gave its C# twin's bits for every candidate compared (RTX 5090, lavapipe), so the parity probe can demand equality and GPU grass can recompute the CPU's trees. On the 5090 it took 0.05 ms per 1M candidates; culling into indirect draws per species and Detail Level stayed under 0.03 ms at 10M. Instances take 16 B relative to their chunk, under a hi/lo chunk offset. Drawing dominates: a forest walk of 0.82M instances drew 11.3M proxy triangles in 0.78 ms, about 5.5 ms on an RTX 4060, without shadows, leaf cards or wind. Details: [gpu-scatter.md](../research/gpu-scatter.md#5-spike-results-run-2026-12-14).

## Detail Levels and Impostors
The contract every mesh Generator honours:

| Level | Purpose | Tree budget | Rock, 1 m boulder |
| --- | --- | --- | --- |
| 0 | Hero, close up, full leaf cards | 20 000 | 8 000 |
| 1 | Mid | 6 000 | 2 400 |
| 2 | Far mesh | 1 500 | 600 |
| 3 | Shadow and last mesh | 300 | 120 |
| Impostor | Request for the renderer to bake | 0 (two triangles per instance) | Above about 2 m |

- A mesh Generator returns a **Mesh Bundle** (`MeshBundle`): four levels in the Cooked Mesh layout (one GPU path with imported meshes) in one bound, with an `ImpostorRequest` and a `PhysicsDescription`. Levels share a skeleton or SDF so silhouettes agree, and simplify from Level 0, so errors do not add up. Recipe budgets (`DetailBudgets`) beat the error bound.
- A **low-poly variant** (`DetailBudgets.LowPoly`) moves budgets down one level and flat-shades.
- Hand-off: `ImpostorRequest.For` holds spike 1a's defaults; Level 3 hands over at about 100 px tall at 1080p. The renderer bakes it on the GPU on first use and stores the atlas in the Asset Cache keyed by the bundle hash ([rendering.md](rendering.md), [assets.md](assets.md)). Missing impostors fall back to Level 3.
- Dithered cross-fade between levels is the renderer's job; the Generator only guarantees overlap-safe bounds.

**Impostor spike result (M3 slice 1a):** hemi-octahedral 12x12 at 2048 px; two BC7 textures (albedo with coverage, normal with depth; 10.67 MiB); 3 views blended, each with one parallax step, and no pixel depth; Level 3 hands over at about 100 px tall at 1080p; 100k cost 0.31 ms at 1440p ([impostors.md](../research/impostors.md#6-results-slice-1a)).

## Trees
A tree Generator (`TreeGenerator`) grows a **Tree Skeleton** from its `TreeRecipe` and returns a `TreeBundle`: the Mesh Bundle, the skeleton and the tree's wind stiffness. `TreeSpecies` holds named Recipes (broadleaf, conifer, birch).

- **Skeleton:** space colonisation for broadleaves, Weber-Penn for conifers (`TreeGrowth`), with pipe-model radii. Both run in a fixed order on `DetMath`, so they are pure ([flora-generators.md](../research/flora-generators.md)).
- **Levels by rule from the one skeleton:** limbs thickest first while the tube share of the budget lasts, fewer sides and rings per level, frames by double reflection. Leaf cards fill the rest of the budget: Level 0's cards fix the leaf sites, and each coarser level merges runs of them.
- **Silhouette, not area:** merging with leaf area kept grew the silhouette by up to 75%, so a merged card keeps its members' shadow along each axis, and each level corrects that shadow until its coverage along x, y and z matches Level 0's. Every level stays within 15% of Level 0 from every axis.
- **Wind Word:** 4 bytes per vertex in `MeshFileVertex.Color`: branch lever, phase, flutter, size ([flora-wind.md](../research/flora-wind.md)). Trunk bend comes from height and `TreeBundle.WindStiffness`, so it needs no vertex data. The renderer packs it into its foliage vertex.
- **Colliders** come from the skeleton, not the mesh (`TreeColliders`: none, trunk, or trunk plus up to 8 limbs), so they do not change with the level.
- **Cost:** 20 to 25 ms per tree on one worker thread, about half of it in `MeshDraft.ToDetailLevel`. It allocates only its output.

## Materials and textures
A material Generator (`MaterialGenerator`) runs a Texture Graph from its `MaterialRecipe` and returns a Material Bundle of linear float maps: albedo with alpha, a two-channel normal, height (for parallax occlusion mapping), and occlusion, roughness and metallic packed in glTF order. Sizes are powers of two at a resolution Detail Level (default 1024, 512, 256, 64). Templates cover bark, leaf, rock, moss, soil and grass. Materials are shading-preset neutral ([rendering.md](rendering.md)).

- **Texture Graph:** constant, noise (fBm or ridged), Worley, gradient, splat (scattered stamps), blend, warp, blur, levels, map (a colour ramp), height-to-normal, curvature and height-to-AO. Every op tiles: noise by a whole lattice period per axis, splats and neighbourhood ops by wrapping their reads and writes, so every map repeats exactly.
- **The CPU is authoritative:** golden hashes and cache keys start from the float maps. A GPU graph, if ever built, is for the Editor's preview.
- **Compression:** `MaterialTextureGenerator` builds the mips and encodes them on the Generation worker with `caelithas_texenc` (BC7 sRGB albedo, BC5 normal, BC5 height, BC7 occlusion-roughness-metallic), and the blocks go into the Asset Cache. Its Version is built from its own, the float maps' and the encoder's, so a change in any of them gives new cache keys, and one golden hash over a small leaf's blocks checks the encoder's bytes across OSes. No licence-clean GPU BC7 encoder is ready. The encoder ships in `CaelithasEngine.Procedural` ([asset-cook.md](asset-cook.md)). Cooked Assets still use Cook's own path.
- **Leaf alpha:** a leaf map is a 2 × 2 atlas of cells aligned to their size, each leaf inside a gutter of 1/64 cell. Colour is dilated into transparent texels, and each mip keeps the top level's coverage by Castaño's per-mip alpha scale at the shader's cut-off 0.5 ([material-generators.md](../research/material-generators.md#9-shipping-the-encoder-and-the-leaf-atlas-slice-5)).
