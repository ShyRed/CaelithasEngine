# Procedural content: Scatter, Detail Levels, rocks and materials

Status: Scatter and Impostors spiked (M3 slices 1a and 1b), Mesh Bundles built (M3 slice 4), Impostors baked and drawn (M3 slice 18), trees built (M3 slice 7), bushes and grass built (M3 slice 8), rocks built (M3 slice 9), CPU Scatter built (M3 slice 10), GPU Scatter built (M3 slice 19), the rest designed · Part of [procedural.md](procedural.md); the Generator contract, Recipes, Seeds and determinism are in [generator-contract.md](generator-contract.md). Package: `CaelithasEngine.Procedural`.

How Generators place content on a Surface, hand the renderer their Detail Levels and Impostor requests, and produce rocks and materials.

## Scatter
Blue-noise placement by hash-priority thinning (Matern type II: each candidate has a hash priority and loses to any higher-priority neighbour within the radius), with density, slope, altitude and, once terrain has biomes, biome masks. It is order-independent and pulled: a Node reads only its neighbourhood's inputs and recomputes the neighbours' candidates, so nothing is persisted.

- **CPU Scatter is authoritative** for anything with collision or gameplay meaning (trees, rocks, bushes that block, harvestables). Rendering draws those instances from the CPU result, uploaded per Surface Chunk ([rendering.md](rendering.md)).
- **GPU Scatter is for visual-only instances** (grass, flowers, small debris, ground cover). It uses the same integer hash, so it is stable, but never feeds gameplay. Where it must match the CPU (grass suppressed under trees), a parity probe checks.

### CPU Scatter

`ScatterGenerator` turns a `ScatterRecipe` (Seed, the Surface's radius, up to eight `ScatterLayer`s) into a `SurfaceScatter`. Its `Place(ScatterGround, ScatterChunk)` places one Node from the 3 × 3 Surface Chunks around it, into a buffer the caller reuses; it allocates nothing ([research](../research/cpu-scatter.md#8-design-and-results-slice-10)).

| Topic | Decision | Why |
| --- | --- | --- |
| Node | The coarsest level with a mean Node side of at most 128 m: level 17, 76 m, on Earth | A Surface Chunk's own Node; the 3 × 3 around it hold every neighbour |
| Lattice | One candidate per cell of a lattice per face and layer; cells sized so the spacing is at most 2 of the smallest cells | A neighbour lies within 2 cells along each axis: a 5 × 5 window, as in Wei 2008 |
| Hash | `Seed.At` of the cell on its own face: offset (2 × 20 bits), priority (12 bits, ties to the larger cell), density roll (12 bits); a second `Seed.At` for variant, turn and scale | Any Node recomputes any candidate; the spike's GPU twin matched it bit for bit |
| Distances | Fixed point: whole cells plus 2^-20 offsets, as 64-bit integers; a clearance across two layers' lattices squares in 128 bits | Two Nodes comparing one pair get one answer, across face edges too; a fine layer clearing a coarse one by many cells passes 2^63 squared, so a GPU twin of clearance needs 128-bit arithmetic too |
| Face edges | A cell past an edge folds onto the next face, an isometry of the lattice; the offset turns with it | Exact, and no table per edge |
| Cube corners | Within the spacing and clearances of a corner, only its lowest-numbered face keeps candidates | Two other faces' lattices can overstate a distance around the corner; no violation was found without the rule, but it is proven |
| Spacing | Per Node, from the lattice's smallest stretch around it; a pair takes the larger radius of its two Nodes | Holds in metres everywhere, measured on the reference sphere |
| Masks | Density per Node, the share of a cell's candidate growing with the cell's area; altitude and slope on the candidate's own Node's triangles, in float adds and multiplies | A GPU twin can match, and candidates per m² are the same anywhere on a face |
| Layers | In order; a layer keeps its clearance from earlier layers' instances; an excluded survivor still suppresses its own layer | The reach stays clearance plus one spacing, not a chain |
| Light Context | A CPU layer's optional `ScatterLightContext`: each instance counts its layer's instances within a radius (15 m in the sample). Fewer than 3 is Open. Rayleigh's test on their offsets, \|S\|² ≥ 4 · Σ\|o\|², is Edge, turned with +X away from them. Anything else is Interior. Each context has its own weights | Follows the stand's density, a thinned Quality or a mask edge alike, with no state between Nodes. The count alone cannot tell an edge from inside; at 10 m one interior tree in four looked one-sided ([research](../research/nature-forest-context.md)) |
| Sinks | A CPU layer's `Sink` and `Footprints`: an instance sits (sink + its variant's base radius × tan slope) × scale below the ground, by its own triangle's slope | Placement is the one truth, so a collider stands where the rock is drawn; the base's radius, as the widest one buries slabs ([research](../research/nature-ground-tiling.md)) |
| Lean | A CPU layer's `Lean`, a share for each variant: 0 stands upright, 1 lies square to its own triangle. The axis is kept beside the instances, 4 B for each of a leaning layer, and `ScatterChunk.TurnOf` gives drawing and colliders the whole turn. What sinks goes down along the axis, by the slope that is left | A slab on a slope is half buried when it stands upright. Worked out once, where the triangle is at hand, so what is drawn and what is in the way can't differ; layers that stand upright pay nothing. No shader knows of it: the GPU's record holds a whole rotation anyway |
| Clumps | A CPU layer's `ScatterClumps`: its density follows two octaves of noise fixed to the ground, the same noise for every layer with clumps of that size | Small stones lie around large ones, and bare ground between them |
| Least slope, below steeper ground | A CPU layer's `MinSlope` and `ScatterBelow` ([body-scatter.md](body-scatter.md#below-steeper-ground)) | Stones where rock shows, scree at the foot of cliffs |
| Exact ground made part by part | `ScatterGround.TryBuild(IExactGround, node)` is false while one of the 3 × 3 Nodes is missing | A part's Surface answers for its own Nodes only |
| Output | 16 B `ScatterInstance` from the Node's middle ground point, on the triangles the renderer draws: variant (6 bits), turn (10 bits) about the Node's up axis, scale (half) | The spike's 16 B layout |

Spacing caps density at about 1/(π · spacing²): 3 m trees reach 377 a hectare mid-face. The lattice is anisotropic near face edges and corners, so a saturated layer is up to 1.8 times sparser there (250 and 208 a hectare). That comes from the lattice, not from the share of candidates, which is even ([#545](https://github.com/ShyRed/CaelithasEngine/issues/545)). An anisotropic spacing per Node would even it out, and move every dense layer, so it waits for a need.

**Spike result (M3 slice 1b):** placement per Surface Chunk in compute with `Seed.At` in 64-bit integers and only `precise` float adds and multiplies gave its C# twin's bits for every candidate compared (RTX 5090, lavapipe), so the parity probe can demand equality and GPU grass can recompute the CPU's trees. On the 5090 it took 0.05 ms per 1M candidates; culling into indirect draws per species and Detail Level stayed under 0.03 ms at 10M. Instances take 16 B relative to their chunk, under a hi/lo chunk offset. Drawing dominates: a forest walk of 0.82M instances drew 11.3M proxy triangles in 0.78 ms, about 5.5 ms on an RTX 4060, without shadows, leaf cards or wind. Details: [gpu-scatter.md](../research/gpu-scatter.md#5-spike-results-run-2026-12-14).

### Drawing the CPU Scatter

`Renderer.AddScatter(scatter, centre, variants)` takes one resident mesh per CPU variant, layer by layer, and returns `CpuScatterLayers`: `Place(chunk)` on the main thread turns a placed Node into one Instance Group, each instance where, turned and scaled as placed; `Remove(node)` frees it. Placing stays on worker threads (M3 slice 23).

### GPU Scatter

A `ScatterLayer` with `Gpu` set is visual only and comes after every CPU layer: it keeps its clearance from the CPU layers' instances, and nothing keeps clear of it. `Place` leaves it empty. `Renderer.AddScatter` returns a `GpuScatterLayer` whose `Place(ground, chunk)` takes a Node's CPU result and queues the Node. `scatter.slang` places it straight into the instance pool, and the cull thins it by distance as `RenderingSettings.Scatter` asks ([gpu-culling.md](gpu-culling.md#pass-order)). `SurfaceScatter.PlaceMirror` is its CPU twin with the same cells, priorities and variants, which the parity probe checks across a face edge; positions agree within float rounding. Every device must offer `shaderInt64`. Results: [grass-rendering.md](../research/grass-rendering.md#design-and-results-slice-19).

### Grass Field

`GrassFieldGenerator` turns a `GrassFieldRecipe` into a `SurfaceGrass`, whose `Build(ground, placed, field)` writes one Node's **Grass Field**: 257 × 257 texels on the Surface Chunk's lattice (4 per quad, about 0.3 m on Earth), 8 bytes each: density, height, flowers, flower kind, three kind weights (the fourth is what they leave of 255) and litter. Litter follows the crowns' shade, full from `LitterShade` (0.5) and none where nothing shades, whatever grows over it: how much shows is the renderer's; the bare ground at a footprint fades back over a ragged rim, its fade ending 0.3 to 1 of the way across the band by the angle around it (#158). It reads only Gameplay Output, so it is Visual Output under [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) with a Look Revision and property tests ([research](../research/nature-grass-field.md#design-and-results)). The renderer grows blades and Grass Cards from it ([grass-blades.md](grass-blades.md)).

| Topic | Decision | Why |
| --- | --- | --- |
| Neighbours | `SurfaceScatter.WithMargin` places the CPU layers in a halo too; `ScatterChunk.Around` holds them | Crowns and footprints past a Node's edge reach into it; no Node is placed twice |
| Density | Terrain rule weights × light curve × moisture cover × footprints | Grass where the terrain shows grass; thin under crowns, bare at trunks and rocks |
| Edges | Edge texels share ground points, crowns, noise points and the hollow's samples with the neighbour; distances are seen from above each instance | Neighbouring fields agree within 2 of 255 (4 for kind weights), except within about 40 m of a cube corner, past which a Node cannot see |
| Kinds | Up to four, weighed by light and moisture niches | Deussen 1998's wet and dry segregation without a simulation |
| Flowers | Drifts where a noise passes the rank for `DriftCover` | Ranks measured once at Generate, so cover is the Recipe's share |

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
- Hand-off: `ImpostorRequest.For` holds spike 1a's defaults; Level 3 hands over at about 100 px tall at 1080p. The renderer bakes it on the GPU on first use from Level 0 and stores the atlas in the Asset Cache keyed by the bake's inputs ([impostors.md](impostors.md), [assets.md](assets.md)); `Renderer.CreateMesh(MeshBundle, …)` puts a bundle on the GPU. Missing impostors fall back to Level 3.
- Dithered cross-fade between levels is the renderer's job; the Generator only guarantees overlap-safe bounds.

**Impostor spike result (M3 slice 1a):** hemi-octahedral 12x12 at 2048 px; two BC7 textures (albedo with coverage, normal with depth; 10.67 MiB); 3 views blended, each with one parallax step, and no pixel depth; Level 3 hands over at about 100 px tall at 1080p; 100k cost 0.31 ms at 1440p ([impostors.md](../research/impostors.md#6-results-slice-1a)).

## Trees, bushes and grass
The flora Generators (`TreeGenerator`, `BushGenerator`, `GrassGenerator`) have their own doc: [flora-generators.md](flora-generators.md).

## Rocks
`RockGenerator` turns a `RockRecipe` into a Mesh Bundle from one signed distance field ([rock-generators.md](../research/rock-generators.md)).

- **Shape Classes** (`RockShape`): Boulder (about 1 m, rounded, a few fractures), Slab (flat, sharp-edged, strata), Pebble (a hand across) and Cliff Chunk (about 4 m, many fractures, tilted strata). Each is a rounded box blended towards an ellipsoid, moved by fBm, chipped by planar cuts and grooved by strata from the Recipe's second Seed.
- **Mesher:** surface nets with one vertex per surface patch in a cell, so ambiguous cell faces stay manifold, on a grid sized for about 1.3 times Level 0's budget. Level 0's vertices are then moved onto the surface along the field's gradient, and normals come from the gradient.
- **Levels:** all simplified from Level 0 with an absolute error. Folds the simplifier leaves are dropped, and every level is checked closed, manifold and facing outwards, as a simplifier can turn a mesh of a few triangles inside out or press it flat. A raw mesh that fails is meshed again on a shifted grid, calmer from the third try. A level that fails is simplified to a smaller budget, and last replaced by a convex hull within its budget.
- **Budgets:** Boulder and Slab 8,000, 2,400, 600 and 120 triangles; Pebble 400, 150, 50 and 20; Cliff Chunk 12,000, 3,600, 900 and 180. They take about 1 KiB of scratch per triangle of Level 0's budget, 13 MiB at most for a cliff chunk.
- **Surface:** no UVs, shaded triplanar. The vertex colour holds masks: up-facing (moss), cavity and strata band.
- **Physics:** one convex hull of at most 64 points, exact on a 16-bit grid and grown to hold every level, and the mass from Level 0's volume and the Recipe's density. Rocks over 2 m ask for an Impostor.

## Materials and textures
A material Generator (`MaterialGenerator`) runs a Texture Graph from its `MaterialRecipe` and returns a Material Bundle of linear float maps: albedo with alpha, a two-channel normal, height (for parallax occlusion mapping), and occlusion, roughness and metallic packed in glTF order. Sizes are powers of two at a resolution Detail Level (default 1024, 512, 256, 64). Templates cover bark, leaf, rock, moss, soil and grass, and leaf clusters as twigs or needle sprays for tree cards ([leaf-clusters.md](../research/leaf-clusters.md)); `LeafMaterials.Atlas` makes a material of a Leaf Generator atlas ([flora-surfaces.md](flora-surfaces.md#leaves)), `BarkMaterials.Tile` one of a Bark Generator tile ([flora-surfaces.md](flora-surfaces.md#bark)), and `TwigMaterials.Atlas` a leaf-cluster one of a Twig Generator's baked atlas ([flora-surfaces.md](flora-surfaces.md#twigs-and-the-leaf-cluster-atlas)). Materials are shading-preset neutral ([rendering.md](rendering.md)).

- **Texture Graph:** constant, noise (fBm or ridged), Worley, gradient, splat (scattered stamps), blend, warp, blur, levels, map (a colour ramp), height-to-normal, curvature, height-to-AO, leaf (one map of a Leaf Generator atlas, drawn once per run), bark (one map of a Bark Generator tile, likewise) and twig (one map of a Twig Generator's baked Leaf Cluster atlas, likewise). Every op tiles: noise by a whole lattice period per axis, splats and neighbourhood ops by wrapping their reads and writes, so every map repeats exactly.
- **The CPU is authoritative:** cache keys and the purity checks start from the float maps, which are Visual Output (ADR 0029): no golden hash pins them. A GPU graph, if ever built, is for the Editor's preview.
- **Compression:** `MaterialTextureGenerator` builds the mips and encodes them on the Generation worker with `caelithas_texenc` (BC7 sRGB albedo, BC5 normal, BC5 height, BC7 occlusion-roughness-metallic), and the blocks go into the Asset Cache. Its Version is built from its own, the float maps' and the encoder's, so a change in any of them gives new cache keys, and `BlockEncoderTests` pins the encoder's blocks for a fixed picture across OSes. No licence-clean GPU BC7 encoder is ready. The encoder ships in `CaelithasEngine.Procedural` ([asset-cook.md](asset-cook.md)). Cooked Assets still use Cook's own path.
- **Leaf alpha:** a leaf map is a 2 × 2 atlas of cells aligned to their size, each leaf inside a gutter of 1/64 cell. Colour is dilated into transparent texels, and each mip keeps the top level's coverage by Castaño's per-mip alpha scale at the shader's cut-off 0.5 ([material-generators.md](../research/material-generators.md#9-shipping-the-encoder-and-the-leaf-atlas-slice-5)).
