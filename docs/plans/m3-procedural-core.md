# M3 plan: Procedural core

Status: **done** with an interim baseline on the RTX 5090 at 1080p, High, MSAA off: 5.1 to 5.2 ms GPU p95 in the final 60 s walks (4.3 ms in the 30 s walks that chose High's settings) against the 2.5 ms bar below, which the [nature foundation](nature-foundation.md) replaces with a look and cost pair. The main thread (1.3 ms p95), the triangle and command bars and the Asset start-up (5.4 s cold, 1.1 s warm) are met; Frames below 60 fps while starting are not ([results](m3-results-sample.md#exit-criterion)). · The slice plan for milestone M3 of the [roadmap](../design/roadmap.md). Each slice is one pull request with tests passing, docs updated, and a note of what was measured.

## Goal and exit criterion

M3 grows a forest from Recipes and draws it fast. It covers GPU noise that matches the CPU, texture, material, tree, bush, grass and rock Generators with their Detail Levels, CPU and GPU Scatter, and the `Preview` tool. On the rendering side it adds GPU-driven culling with Hi-Z, Impostors, PBR materials with POM, Shading Presets, sun shadows, light from the sky and the moon, and bloom. Physics, creatures and buildings are not part of it.

**Exit criterion:** In `CaelithasKingdoms.Game`, Play walks from the M2 dawn start into a dense forest on the home body at 60 fps or more on a mid-range GPU. The forest is the sample's Recipe: at least 400 trees a hectare of three species, bushes, two kinds of rock, and grass and flowers, Scattered to the horizon. Measured as:

- **Budget on the local GPU, scaled to mid-range.** The reference mid-range GPU is an RTX 3060 class card (12.7 TFLOPS FP32, 360 GB/s) at 1920 × 1080. The local RTX 5090 has 8.2 times its compute and 5.0 times its bandwidth; taking the smaller ratio, 16.7 ms there is 3.3 ms here, and a 25% margin for costs that do not scale gives:
  - a GPU Frame of at most **2.5 ms** on the local GPU at 1920 × 1080, Photoreal on the High Quality preset, at the 95th percentile over a scripted walk of 60 s into the forest;
  - main-thread CPU of at most 4 ms a Frame at the 95th percentile, not counting waits on the swapchain;
  - per pass, in the slice notes: culling and Hi-Z, opaque, foliage, shadows, Impostors, grass, sky and post.

  Slice 23 measures this and records it. A person with a mid-range GPU at hand may run the same Bench and replace the estimate; the slice note says which one it is.
- **Counts that do not depend on the GPU.** The same walk records visible instances, triangles drawn (shadows included) and draw commands per Frame. At 1920 × 1080: at most 8 million triangles and at most 2,000 indirect commands a Frame. These are asserted in the nightly on lavapipe, three Frames at full density with a readback, so a regression in culling or Detail Levels fails CI even where timings cannot.
- **Scripted Run on lavapipe.** In the nightly `gpu-tests` job, at the Lavapipe Quality preset (lower density, one shadow cascade): walk into the forest, take screenshots at the forest's edge and inside it, compare them with `llvmpipe` goldens, exit with code 0, zero validation errors and an allocation-free steady Frame.
- **Deterministic Generators.** Golden hashes match on Windows and Linux in PR CI for every noise kind, the texture graph and each material map, trees, bushes, grass, rocks and the CPU Scatter of a Surface Chunk. Every Detail Level stays within its budget across 1,000 Seeds per Generator (`Slow`).
- **Parity.** The GPU noise and the GPU Scatter match their CPU mirrors on lavapipe and on the local GPU: integer results exactly, float noise within the tolerance in [gpu-noise.md](../research/gpu-noise.md).
- **Preview.** `preview --check` passes in PR CI on the sample's checked-in contact sheets.
- **Start-up.** Generating the forest's Assets takes at most 20 s on a cold Asset Cache and 2 s on a warm one, on the local machine, without dropping a Frame below 60 fps.

## What CI can and cannot check

Headless PR CI checks every Generator, noise kind and the CPU Scatter by golden hashes on both OSes, every budget, the cull, cascade and BRDF maths through CPU mirrors with property tests, the Slang constants against C#, and Preview's `--check`. That is where determinism is proven.

The nightly runs on lavapipe: the parity probes, culling readbacks of visible counts, the forest Scripted Run with its goldens and counts, and the per-slice goldens. Lavapipe never fuses multiplies and adds, so its parity proves less than a real GPU's; slices also run the probes on the local GPU and record them.

CI never sees real GPU timings, a mid-range GPU, Impostor popping in motion, wind in motion, foliage aliasing, or bloom on an HDR panel. Those are checked on the local GPU and recorded in the slice notes. The HDR checklist gains a forest scene at noon.

## Research

Each slice starts from these write-ups. Its "Research first" line names what is still open. The slice session researches that with the `research` skill before coding and adds the answer to the same file. The two spikes write their own.

| Write-up | Feeds slices |
| --- | --- |
| [gpu-noise.md](../research/gpu-noise.md) | 2, 5, 10, 19 |
| [material-generators.md](../research/material-generators.md) | 5, 14 |
| [flora-generators.md](../research/flora-generators.md) | 4, 7, 8, 17 |
| [rock-generators.md](../research/rock-generators.md) | 4, 9 |
| [preview-tool.md](../research/preview-tool.md) | 6 |
| [gpu-driven-culling.md](../research/gpu-driven-culling.md) | 11, 12, 13, 20 |
| [impostors.md](../research/impostors.md) | 1a, 12, 18 |
| [gpu-scatter.md](../research/gpu-scatter.md) | 1b, 11, 19 |
| [pbr-pom-and-presets.md](../research/pbr-pom-and-presets.md) | 14, 15, 16, 17 |
| [foliage-shading-and-wind.md](../research/foliage-shading-and-wind.md), [foliage-msaa-and-cards.md](../research/foliage-msaa-and-cards.md) | 17 |
| [forest-shadows.md](../research/forest-shadows.md) | 20 |
| [sky-ambient.md](../research/sky-ambient.md) | 21 |
| [bloom-and-night-vision.md](../research/bloom-and-night-vision.md) | 22 |
| [rendering.md](../research/rendering.md) section 3, [terrain-noise.md](../research/terrain-noise.md), [deterministic-maths.md](../research/deterministic-maths.md) | 2, 7, 18, 19 |

## Design-doc changes from research

Where research shows a better approach than a design doc, the slice named here updates that doc in its pull request:

- **roadmap.md** (this plan): M3 also delivers CPU and GPU Scatter, the Generation Scheduler, sun shadows, sky ambient and bloom; the M3 row says so. Every carried-over M3 row has a slice: sky ambient and the meter's band (21), Aerial Perspective on terrain (21), the ground textures' seam (16), terrain culling (13), and bloom, glare, local exposure and scotopic vision (22).
- **procedural.md:**
  - noise gains a float twin in C#, parity grades and a constants file checked bit for bit (2);
  - generated maps are compressed on the Generation worker by our pinned encoder and cached, not by a GPU encoder; the texture graph gains Splat and Map; GPU texture graphs are for preview only (5);
  - SDF meshing defaults to surface nets; Detail Levels are simplified from Level 0 with an absolute error; a rock row joins the budgets (4, 9);
  - Preview gains exit codes, a lock file of content hashes and contact sheets (6);
  - Level 3 must keep the canopy's mass, because it casts the shadows (20).
- **rendering.md:**
  - Photoreal's diffuse is Lambert, not Burley, as Filament chose (14);
  - the Detail Level cross-fade is a screen-size band, not 0.25 s of per-instance time; the GPU-driven pipeline records its pass order and the MIN reduction under reversed Z (12);
  - GPU Scatter reads the CPU Surface Chunk's tiles and tree list, never recomputing terrain noise (19);
  - the sun's cascades, filter, refresh and a far shadow-height pass (20); ambient from SH of the Sky-View Table, moonlight and GTAO (21).
- **terrain-rendering.md:** Node culling on the GPU, eviction by priority and the force-split trial (13); body-fixed triplanar texturing replaces the face-axes mapping and its seam (16).
- **views-and-depth.md:** the stand-in mesh path goes (11); the View constants gain SH, the moon and a floor (21).
- **exposure.md, atmosphere-and-sky.md:** the metering band once ambient lands, moonlight on meshes (21); bloom, glare, local exposure and scotopic vision (22).
- **asset-cook.md:** `caelithas_texenc` also ships in the game, for generated maps (5).

## Slices

| # | Slice | Delivers | Depends on |
| --- | --- | --- | --- |
| 1a | Spike: Octahedral Impostor quality versus cost | Done: hemi-octahedral 12 × 12 at 2048 px in two BC7 textures, 3-view blend with parallax, hand-over at about 100 px, 100k in 0.31 ms at 1440p  | — |
| 1b | Spike: GPU Scatter of 1M+ instances | Done: bit-identical CPU and GPU placement, 16 B instances, cull and draw costs, a mid-range estimate | — |
| 2 | GPU noise and the parity probe | Done: noise kinds, Slang copies, float twin, constants test, probe | — |
| 3 | Generation Scheduler and Generator cache | Done: priority, merging, cancellation, Asset Cache by Recipe key | — |
| 4 | Mesh bundles and mesh ops | Done: Detail Level bundle, `ImpostorRequest`, weld, tangents, simplify | — |
| 5 | Texture graph and material Generators | 12 tileable ops, bark, leaf, rock, moss, soil and grass maps, BC on the worker | 2 |
| 6 | Preview tool | CLI, CPU rasteriser, stats, contact sheets, GLB, `--check` | 4, 5 (CLI starts at once) |
| 7 | Tree Generator | Skeleton, tubes, leaf cards, four levels, wind weights, capsules | 4 |
| 8 | Bush and grass Generators | Done: bushes on the tree code with two levels and an Impostor, grass Clumps of 7, 5, 4-vertex blades and a card, flowers, ground cover | 7 |
| 9 | Rock Generator | SDF shape classes, surface nets, simplified levels, hull | 2, 4 |
| 10 | CPU Scatter | Matérn II thinning, masks, layers, pulled per Surface Chunk | 2 |
| 11 | Instances and indirect draws | Done: instance buffers, mega-buffer, frustum cull, `drawIndirectCount` | 1b |
| 12 | Two-pass Hi-Z and Detail Level fades | Pyramid, early and late passes, foliage pass, fade band | 11 |
| 13 | Terrain culling | GPU Node culling, eviction by priority, force-split trial | 12 |
| 14 | PBR materials | GGX, material records, bindless textures, vertex kinds, alpha modes | 5, 11 |
| 15 | Shading Presets | `IShadingModel`, permutations, Photoreal and Anime | 14 |
| 16 | POM and terrain materials | POM, body-fixed triplanar terrain, the seam fix | 14 |
| 17 | Foliage rendering | Wind, two-sided leaves, MSAA and alpha-to-coverage | 7, 14 |
| 18 | Impostor baking and drawing | GPU bake, Asset Cache, three-view blend, fade from Level 3 | 1a, 4, 12, 14 |
| 19 | GPU Scatter and grass | Grass and flowers per Surface Chunk, suppression, parity | 1b, 2, 8, 10, 11 |
| 20 | Sun shadows | Four stable cascades, PCF, Level 3 casters, far shadow heights | 12, 14, 18 |
| 21 | Sky ambient | SH skylight, moonlight, GTAO, metering band, Aerial Perspective test | 15, 20 |
| 22 | Bloom, glare, local exposure and night vision | Done: post passes before the tonemap, scotopic tint, dark adaptation | — |
| 23 | Forest sample | The forest Recipe, Settings, the exit criterion's run and budget | all |

**Run in parallel:**
- At once: 2, 3, 4, 22 and the CLI half of 6, beside the two spikes. 11 starts when 1b reports.
- Two chains then run beside each other: the Generators in `Procedural` (5, 7 to 10, finishing 6) and the renderer in `Rendering` (11 to 21). 13 runs beside 14; 18 and 19 run beside each other.
- Shared files, merged one at a time:
  - `CaelithasEngine.slnx`: 6 adds the Preview tool and its tests;
  - Preview's Generator list: 7, 8 and 9 each register a command;
  - `Directory.Packages.props` and the notices: 4 (meshoptimizer) and 5 (`caelithas_texenc` in the game);
  - `mesh.slang` and the shading files: 14 to 17 and 21, in order;
  - `terrain.slang` and `TerrainDraw`: 13, 16 and 21, never at once;
  - `output.slang` and the exposure pass: 15 and 22;
  - the cull shader: 12, 19 and 20 each add a mode; 18 added none, as the Impostor is the level past a mesh's in every mode.
- The spikes' and slices' local GPU runs share one machine and take turns.

**Slice details:**
- [m3-slices.md](m3-slices.md): the spikes, 1a and 1b.
- [m3-slices-building-blocks.md](m3-slices-building-blocks.md): slices 2 to 4.
- [m3-slices-materials.md](m3-slices-materials.md): slices 5 and 6.
- [m3-slices-content.md](m3-slices-content.md): slices 7 to 10.
- [m3-slices-rendering.md](m3-slices-rendering.md): slices 11 to 17.
- [m3-slices-forest.md](m3-slices-forest.md): slices 18 to 23.

## Not in M3

- **Later rendering:** meshlets and mesh shaders, clustered local lights (with M7's village, the first scene with lamps), reflection probes, screen-space reflections, TAA, virtual shadow maps and ray tracing. Render-target aliasing, async compute and a second queue, left over from M2, wait until a measured budget needs them; slice 23's numbers decide.
- **Water** and the terrain's later stages (plates, erosion, rivers, lakes, biomes). Scatter masks use height, slope and altitude only.
- **Colliders in use:** Generators return capsules and hulls, but nothing collides until Jolt in M4.
- **Other Generators:** creatures and Vehicles (M4), sound and music (M6), buildings (M7).
- **The Editor's Recipe editor and previews** (M8); `Preview` is the only viewer in M3.
- **GPU texture graphs** and a GPU BC7 encoder, until a licence-clean one exists.
