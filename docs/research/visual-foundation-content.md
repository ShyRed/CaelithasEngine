# Visual foundation: grass, trees, terrain and the asset pipeline

Date: 2026-12-17. Part of [visual-foundation.md](visual-foundation.md). This covers question 2's content gaps (grass, tree assets, terrain) and question 5 (how art is made and iterated). Rendering gaps are in [visual-foundation-rendering.md](visual-foundation-rendering.md). Shipped techniques and their sources are in [visual-foundation-look.md](visual-foundation-look.md).

Tags: [V] read at the source or in the repository this session, [S] a secondary source (named), [M] memory, [calc] our arithmetic, [A] analysis. Classes: **(F)** foundation, fix before M4; **(P)** polish in a named later phase; **(R)** a roadmap change.

## 1. Grass

**What we have** [V]: the Grass Generator ([flora-generators.md](../design/flora-generators.md)) makes clump meshes. The GPU Scatter places them per Surface Chunk with a CPU twin, and the cull thins them by `min(1, r0/d)` and widens the survivors ([grass-rendering.md](grass-rendering.md)). Slice 23 measured density limited by the Recipe's 0.3 m hard core, about 50 blades/m². A 0.2 m spacing "reads as a meadow" at no measurable GPU cost. Grass casts no shadow, and there is no root darkening or contact shade ([forest-review-foliage.md](forest-review-foliage.md)).

**What the reference needs** [A]:

- Several hundred to a few thousand blades/m² near the eye. Ghost's per-tile blade grid and Outerra's 4 blades per 30 cm canopy point are that order [V/S, see the look write-up].
- Clumps that own colour and facing.
- A flower variety.
- A blade shape built in the vertex shader, so density costs no mesh memory.
- The far field carried by the ground's colour, not by instances.

**Gap:** instancing whole clump meshes cannot reach blade density cheaply. Each clump is a fixed mesh, so its look repeats, and its count is capped by Scatter spacing, which exists for blocking objects. A dedicated grass path is a known shape, done in shipped games [A]:

| Part | Proposal | From |
| --- | --- | --- |
| Generation | Per tile (for example 8 m), a compute pass turns lanes into jittered blade positions. It reads density, type and height from a **Grass Field**: a small per-Surface-Chunk texture derived from the terrain layers and the CPU Scatter's clearance. Then it culls by frustum, distance and Hi-Z, and writes an indirect draw | Ghost; our GPU Scatter's hash |
| Blade | A Bézier strip from per-blade parameters (height, width, bend, tilt, facing, clump colour), 15 or 7 vertices by distance, with no mesh | Ghost |
| Clumps | Voronoi cells in the tile's hash space own facing, colour and height bias | Ghost |
| Thinning | Per tile, the count halves at each distance doubling and the width doubles; the far field hands over to the ground's colour | Ghost, Outerra, ours |
| Wind | Our `wind.slang` field, sampled per blade, plus a scrolling gust texture so gusts travel across the meadow | Ours, Horizon's global field |
| Flowers and debris | Varieties in the same generation, each with its own small mesh | Ghost's types |
| Shading | Rounded normals, translucency, root darkening by blade height, the clump normal for specular AA | Ghost, forest review (b) |
| Shadows | No casting. Receiving, contact shadows after TAA, and the canopy map | Ghost, forest review |

- **Determinism:** blades are Visual Output under the proposed [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md). The Grass Field is derived from Gameplay Output (terrain layers, clearances), so it is stable, but the blades need no CPU twin. Concealment for gameplay (M7) reads the Grass Field, never blades [A].
- **Cost:** [S] about 2.5 ms for Ghost's grass on PS4 (unverified). [calc] A PS4 is about 1.8 TFLOPS; a 3060 is 12.7. The same work is about 0.4 to 0.6 ms on a 3060 class GPU, before upscaling cuts the pixel share.
- **Classification: (P)**, in the nature phase. Nothing in M4 builds on blades. A vehicle or character pressing grass down (M4) needs a displacement input, and the Grass Field gives one cheaply. Effort: 2 to 3 weeks [A].
- **Interim (P, half a day):** set the sample's spacing to 0.2 m, as slice 23 found, and add root darkening.

## 2. Trees and leaves: pushing the Generators

**What we have** [V]: space colonisation and Weber–Penn skeletons; Detail Levels by rule; Leaf Cluster cards on a procedural 1024² leaf atlas (2 × 2 cells, so about 512 texels per 0.5 m card); octahedral Impostors. The maintainer sees "artificial trees" and blurry leaves up close, and wants the Generators pushed as close to real as they can get.

Why the leaves look blurry [calc and A, to verify]:

- Each card gets about 1,000 texels/m. At 1 m from the eye, 1080p and a 60° vertical field of view, the screen shows about 935 px/m. Magnification is therefore about 1:1 at 1 m and only worse closer than that.
- So texel density is not the main cause. Likelier causes:
  - **The leaves themselves:** procedural splats with no venation, edge detail, gloss variation or normal detail. Real leaf maps are photographs.
  - **The dither:** screen-space noise on the single-sample path, which nothing averages without TAA.
  - **No mip bias:** nothing sharpens cut-outs at range.
- The "sharper leaves at close range" card should start with a comparison sheet: the current atlas beside a reference photograph that is not committed, rendered with the dither and without. That separates the content from the renderer in a day.

The options:

| Option | Look | Fits the engine's focus? |
| --- | --- | --- |
| **Generators pushed toward realism (recommended)** | Species growth, generated leaves, twigs and bark with real-world structure. Close at walking distance; plateaus on close-up bark, roots and imperfection | Yes: every surface from a Recipe |
| Imported atlases or meshes (scans, SpeedTree exports, Blender-authored) | The best close-up detail; a fixed species list | An option a game may choose, with Provenance; not the engine's path |
| Hybrid (generated shape, imported surface) | Between the two | Also a game's option |

Licences for the import option are in [visual-foundation-assets.md](visual-foundation-assets.md). Megascans on Fab are no longer Unreal-only, but they cannot be redistributed on their own, so they never go in this repository.

**Recommendation** [A], following the maintainer's direction:

- Keep generation as the engine's path and push it. [visual-foundation-generators.md](visual-foundation-generators.md) covers:
  - self-organising growth with species architecture;
  - a Leaf Generator (contour, serration, venation, translucency);
  - procedural twigs baked by the engine into Leaf Cluster cards;
  - bark from growth-driven fracture;
  - Recipes tuned against reference statistics that never ship.
- Imported meshes and textures stay supported through Cook for games that want them. A glTF tree with Wind Words and Detail Levels is a later option, not a dependency.

Classes: **(P)**, in the nature phase (slices N5 and N7), made cheap to iterate by ADR 0029 (F).

## 3. Terrain

**What we have** [V]:

- **Texturing:** body-fixed triplanar with four layers chosen by height and slope, and parallax on the dominant plane.
- **Detail selection:** measured error per level (#126) cut terrain triangles about in half.
- **Not yet:** biplanar sampling, hex or stochastic tiling, a coarser repeat with distance, weight maps, and per-Node splits ([terrain-materials.md](../design/terrain-materials.md), [terrain-detail.md](../design/terrain-detail.md)).

The gaps for the reference [A]:

| Gap | Proposal | Class |
| --- | --- | --- |
| Far meadow and forest colour | A **macro colour** per Surface Chunk: grass tip colour where the Grass Field is dense, canopy colour from the Canopy map where trees stand, blended in past the grass and Impostor ranges. Ghost, Outerra and Frostbite all feed far ground colour from the data that drives near vegetation [V/S] | (P), nature phase |
| Tiling repetition | Stochastic tiling (Heitz and Neyret: three blended patches, histogram-preserving) for grass, soil and moss layers. Distance-dependent repeat [V, https://eheitzresearch.wordpress.com/722-2/] | (P) |
| Sampling cost | Biplanar mapping: 2 fetches instead of 3, with explicit gradients [V, https://iquilezles.org/articles/biplanar/]. Measure it against our 5% triplanar cut first | (P) |
| Variation | Low-frequency noise on layer tint and roughness, and slope and curvature masks | (P) |
| Per-Node error | Per-Node split decisions with per-level morph ranges, as the design's next step already describes. It is a triangle-budget item, not a look item | (P); measure after TAA and upscaling change the pixel error |
| Distant forest geometry | Impostors to the horizon exist. Past about 1 to 2 km, a **canopy shell**: a height offset and colour on the terrain itself, or merged per-chunk proxies (the Chlorophyll engine's voxel patches, Unreal's voxel foliage) | (P), after measuring Impostor cost at range |

Crack-free shared vertices between Nodes are a rendering requirement, already met by exact ground points ([ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)). They need no extra purity.

## 4. Slope sinks and contact

The forest review's (b) items stay as they were: slope-aware sinks, half a day; grass root darkening, half a day; contact shadows after TAA. **(P)**, absorbed into the nature phase.

## 5. Asset pipeline and iteration

**Workflow** [A], following the maintainer's direction that the engine's focus is generated content:

- **Generated, end to end:** skeletons, Detail Levels, placement, Grass Fields, terrain layers, and the surfaces too: leaves, twigs, bark, blades and flowers. Every shipped surface comes from a Recipe. How to push each Generator toward realism is in [visual-foundation-generators.md](visual-foundation-generators.md).
- **Reference, not content:** photographs, CC0 scans and published botanical measurements serve as targets to tune Recipes against. Examples: leaf size and aspect, branching angles by order, bark furrow spacing, colour statistics. A Preview comparison sheet places Generator output beside the reference. The reference never ships and never enters a Recipe.
- **Blender as a tool only:**
  - render a reference or a comparison;
  - prototype a growth rule in Geometry Nodes before porting the idea, never its code;
  - inspect a GLB that Preview exported.
  - Its output never replaces a Generator's.
- **Imported content stays an option for games:** glTF meshes and KTX2 textures through Cook, with Provenance. A game may use a scanned hero tree. The engine's sample does not.

**Iteration against regression safety** [A]:

| Today | Proposed |
| --- | --- |
| Exact hashes per Generator stage on both OSes | Exact hashes only for Gameplay Output; invariants and perceptual drift for Visual Output ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)) |
| `preview.lock.json` pins Contact Sheet pixel hashes | Pins the sheet image; `--check` compares with a perceptual metric. NVIDIA FLIP (BSD-3) is already the advisory cross-GPU tool ([editor-and-tools.md](../design/editor-and-tools.md)) |
| Screenshot goldens draw sample content | Renderer goldens draw fixtures; three scene goldens draw sample content with a perceptual bound |
| Each art change: a Version bump, hashes, lock and goldens | A Look Revision bump plus `preview --update`, one command |

The perceptual metric and thresholds are in [visual-foundation-assets.md](visual-foundation-assets.md#golden-images-for-art).
