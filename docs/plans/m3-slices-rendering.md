# M3 slices: GPU-driven rendering and materials

Status: 11 done; 12 to 17 planned · Slices 11 to 17 of the [M3 plan](m3-procedural-core.md). Other slices: 1a to 6 in [m3-slices.md](m3-slices.md), 7 to 10 in [m3-slices-content.md](m3-slices-content.md), and 18 to 23 in [m3-slices-forest.md](m3-slices-forest.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

All of them live in `Rendering` and its shaders, add to `CaelithasEngine.Rendering.Tests`, keep a steady Frame allocation-free, and run their GPU tests under synchronization validation in the nightly on lavapipe. Each measures its passes on the local GPU at 2560 × 1440 and 1920 × 1080 and records them in its note.

### 11. Instances and indirect draws

As [gpu-driven-culling.md](../research/gpu-driven-culling.md) recommends:

- **Instances:** persistent instance buffers per Zone and per Surface Chunk (32 bytes each), updated only for changes, with hi/lo float offsets as M2's precision spike requires; a 16-byte bounds row per mesh.
- **Meshes:** one suballocated vertex and index buffer holding every mesh's Detail Levels, imported and generated alike.
- **Cull:** one compute shader with a specialisation constant for its modes (early, late, foliage, cascade). This slice builds frustum culling and the Detail Level pick by projected size.
- **Draws:** one indirect command per pipeline, mesh and Detail Level; visible instances are appended (8 bytes each) and `firstInstance` points into that list; commands are compacted and drawn with `vkCmdDrawIndexedIndirectCount` per pipeline. Per-draw data moves from push constants into storage buffers indexed by instance.
- `Renderer.AddMesh` and `MeshInstance` keep their API and move onto this path; the stand-in in [views-and-depth.md](../design/views-and-depth.md#the-mesh-path) is removed, and that doc says so.
- Measured:
  - a CPU mirror of the cull maths agrees with the GPU's visible set on a fixed scene (readback on lavapipe);
  - 1,000,000 instances culled under 0.5 ms on the local GPU (Bench and the note);
  - the lit-cubes goldens from M2 still match.
- Depends on 1b's answers for instance layout.
- Research first: whether lavapipe on the Mesa the nightly pins still offers `drawIndirectCount` and min and max sampler reduction (the write-up found an older report); the shape of 1b's instance records.

**Result:** Built. Every mesh lives in one mesh buffer and every instance is a 32-byte record in one instance pool, copied only when it changes; an **Instance Group** keeps float offsets from its origin, whose hi/lo each View works out in double, and a `MeshInstance` is a group of one. A `cull` pass runs `cull.slang` per View (frustum and Detail Level by projected size; the mode is a specialisation constant), compacts the commands that drew, and the Views pass draws them with one `vkCmdDrawIndexedIndirectCount` per View. `AddMesh` and `MeshInstance` kept their API; `CreateMesh` gained Detail Levels; bulk groups are internal until Scatter needs them. The device now requires `drawIndirectFirstInstance`; Mesa 26.2.4's lavapipe has it, `drawIndirectCount` and min/max reduction ([research](../research/gpu-driven-culling.md#9-slice-11s-open-items-2026-12)). Measured on the RTX 5090, 1M instances, five runs of 60 Frames: the cull pass took 0.056 to 0.064 ms (median per run, 0.052 to 0.069 ms extremes) at 1080p and 0.058 to 0.070 ms at 1440p, the views pass about 0.23 ms, and main-thread CPU per Frame stayed 0.3 to 1.3 ms with or without the instances (timer resolution 0.26 ms). The GPU's visible list, read back on lavapipe and the 5090, puts each of 20,000 grouped and 64 single instances in the level the CPU mirror picks; the lit-cubes and Dawn Run goldens match unchanged. Deviations: the mesh row is 48 B, not 16 B (it holds the switch heights and first command); appends are per thread, not per wave; a command's visible run is sized by its mesh's instance count for each level; a grouped vertex's bar is 5e-3 px at 1 m from 10 cm to 1 AU, where a lone mesh keeps 2.5e-3 px; the 1M timing came from a local harness, as Bench has no GPU host yet. Known gap: `Renderer.AddInstances` still allocates the group and its two mesh-row arrays, so slices 10 and 19, which add a group per Surface Chunk, must pool them to keep chunks allocation-free.

### 12. Two-pass Hi-Z and Detail Level fades

- **Pass order per View:** `cull-early` (frustum, Detail Level, last Frame's visibility bit) → `draw-early` (solid) → `hiz-build-1` → `cull-late` (the rest against the pyramid, rewriting the bits) → `draw-late` → `hiz-build-2` (kept for the next Frame) → `cull-foliage` against it → `draw-foliage`. Alpha-tested and animated foliage never enters the pyramid, which settles the false-occlusion gotcha in [rendering.md](../design/rendering.md#gotchas-we-design-around).
- **Pyramid:** a MIN reduction, because reversed Z makes the farthest depth the smallest; `samplerFilterMinmax` where the depth format supports it, a gather fallback otherwise. Bounds are projected spheres, written from the maths (Mara and McGuire 2013), not copied code.
- **Detail Level fades:** a stateless screen-size band in which an instance draws in both levels with complementary blue-noise dither; no per-instance timer. [rendering.md](../design/rendering.md#detail-levels-and-impostors) changes "cross-fades over about 0.25 s" to this band.
- [rendering.md](../design/rendering.md#gpu-driven-pipeline) records the pass order and the reduction.
- Measured:
  - a property test on the CPU mirror: an occluded instance behind a wall is never drawn and a visible one is never culled (conservative bounds);
  - a fade never shows both levels' full coverage or neither (dither complement test);
  - cull plus pyramid under 0.5 ms at 1440p with 1M instances on the local GPU.
- Depends on 11.
- Research first: Nanite's two-pass occlusion and Haar and Aaltonen's (SIGGRAPH 2015), which the write-up read only as summaries; how wide the fade band must be to hide a switch at walking speed.

**Result:** Built ([gpu-culling.md](../design/gpu-culling.md), research in [two-pass-hi-z.md](../research/two-pass-hi-z.md)). The `cull` pass runs the early phase for every View. Inside the Views pass each View draws early instances and terrain, builds a MIN pyramid, runs the late cull, draws the late instances, and, when it has foliage, builds a second pyramid and culls and draws foliage against it. One visibility bit per instance and View carries the early phase to the next Frame. The **Fade Band** is 10% wide above each switch height, from the research's walking and running times; instances in it draw in both levels with complementary R2 dither. Properties on the CPU mirrors cover the level and fade pick from 1 m to 1e9 m, the Hi-Z test against a ray-traced oracle with odd sizes, walls and pinholes, and the dither: each pixel shows exactly one level, and each 8×8 block shows the finer within 3/64 of its share. The nightly GPU tests check the cull against the mirror and against the Frame's depth, and check that solid walls hide instances while foliage walls do not; the llvmpipe goldens match unchanged. Measured on the RTX 5090 with 1M instances, five runs of 60 Frames: the early cull took 0.02–0.03 ms, the pyramids 0.024 and 0.019 ms at 1080p and 0.030 and 0.024 ms at 1440p, the late and foliage culls 0.012–0.015 ms each, so cull plus pyramids came to about 0.1 ms at 1440p. Deviations:
- The pyramid is built from four clamped integer loads, not `samplerFilterMinmax` with a gather fallback. The loads clamp each View's area and keep odd sizes exact.
- The pyramid image's base is rounded up to powers of two (about 8 MB at 1440p).
- R2 dither in fixed point replaces blue noise, so the CPU and GPU agree bit for bit.
- Pyramid 2 is not kept for the next Frame.
- Depth targets gain `SAMPLED` usage, and the device requires `shaderDemoteToHelperInvocation`.
- Foliage is a record flag set only through internal `AddInstances`.
- GPU culling moved out of `rendering.md` into its own doc.

### 13. Terrain culling

The carried-over row from M2 slices 13 and 15 ([terrain-rendering.md](../design/terrain-rendering.md#open-questions)):

- **Selection stays on the CPU.** The GPU culls the selected Nodes against the frustum, the horizon (Cesium's ellipsoid occluder) and the Hi-Z pyramid, so the terrain moves onto slice 11's indirect draws and its Nodes become solid occluders for everything else.
- **Eviction by priority:** victims ordered by not touched this Frame, then lowest screen-error priority, then least recently used; never a root or an ancestor of a selected Node. A Node culled this Frame counts as touched for one more, so turning round does not thrash.
- **Force-splitting neighbours** instead of refusing a split, tried and measured: it lifts the projection-scale floor below which refinement stops, at the cost of pool slots for out-of-view Nodes. Adopted only if the slots fit the default pool at 1440p.
- [terrain-rendering.md](../design/terrain-rendering.md#open-questions) records the decisions and drops the answered questions.

- Measured: Nodes drawn and resident on the ground at 1080p and 4K against the M2 table in [terrain-rendering.md](../design/terrain-rendering.md#level-of-detail-and-pool-size); the crack property still holds; terrain GPU time at most M2's.
- Depends on 12. Touches only the terrain files and `Universe`'s selector, so it runs beside 14 to 17.
- Research first: how Cesium and Outerra bound a Node for horizon culling on a sphere with relief (a conservative height range per Node).

**Result:** Built ([terrain-rendering.md](../design/terrain-rendering.md#culling), [terrain-streaming.md](../design/terrain-streaming.md), split out of it; research in [terrain-culling.md](../research/terrain-culling.md)). Each View's selected, resident Nodes that pass the frustum and horizon tests on the CPU get a sphere and a visibility bit. `terrain-cull.slang` then culls them in the instance cull's two phases, with the same sphere test, now shared as `hiz-test.slang`. Early Nodes draw before pyramid 1, so terrain now occludes, and late Nodes draw after the late instances. Each phase is one `vkCmdDrawIndexedIndirect` per View and terrain, and `terrain.slang` did not change. Eviction now gives up the Node, untouched and not held, whose screen-space error in this Frame's Views is lowest, then the least recently used one. A Node culled on the CPU, or the resident children of a Node kept whole out of view, is held one Frame more. Two properties hold on the CPU. From random eyes, every vertex of a Node, morphed or on a skirt, lies inside its bounds and its GPU sphere, and no vertex of a culled Node is in sight. A full pool evicts no Node that is drawn, a drawn Node's ancestor or a root, and none that shows more error than a kept Node not in use. The first property found that M2's bounds left out the skirts, so bounds now grow by the skirt's depth. Forced splits were tried and not adopted. At the default 8 px they changed nothing at 1080p, 1440p or 4K. At 1440p and 32 px they lifted selection from level 10 to 20, with 614 slots resident, which fits the default pool. But the budget never coarsens 8 px down to that floor ([terrain-streaming.md](../design/terrain-streaming.md#forced-splits)). The wider bounds raised Nodes on the ground at 8 px against M2: drawn 434 against 394 at 1080p and 1,075 against 950 at 4K; resident 1,370 against 1,278 and 2,702 against 2,618. The crack property still holds. Measured at the dawn start on the RTX 5090, three alternating runs against `main` of 120 Frames each, the Views pass less the same without terrain: at 1080p, 0.55–0.63 ms against 0.61–0.73 ms; at 1440p, 1.11–1.21 ms against 0.21–1.19 ms. The GPU sat at low clocks under this light load, so the spread is noise. Nothing at the dawn start is occluded, and 438 Nodes are drawn at 1080p. The nightly (run 49382116337, Mesa 26.2.4 lavapipe) matched every terrain and dawn golden unchanged. Before that, the dawn run on lavapipe drew no ground. In that run the instances draw with `vkCmdDrawIndexedIndirectCount`, then terrain drew with plain `vkCmdDrawIndexedIndirect`, and that terrain draw rendered nothing, though its command and records read back right. Terrain now draws with the counted form too, at most one draw, counted by its own instance count. Deviations:

- Frustum and horizon stay on the CPU, in double. The streamer already runs them as the selector's gate, and float horizon tests fail near the ground ([research §2](../research/terrain-culling.md#2-terrain-below-the-occluder)). The occluder is one ball per body at the lowest ground, which is strictly conservative, not Cesium's per-tile point.
- `TerrainStats` gained `Occluded`, read back two Frames late.
- A View with terrain builds pyramid 1 even without instances.
- The wireframe Debug View draws both phases' lines after the late fill.
- Forced splits were not adopted, though they fit.
- Terrain draws with `vkCmdDrawIndexedIndirectCount`, for lavapipe.

### 14. PBR materials

As [pbr-pom-and-presets.md](../research/pbr-pom-and-presets.md) recommends:

- **Shading:** GGX with height-correlated Smith visibility, Schlick Fresnel, Lambert diffuse, Kulla–Conty energy compensation, and specular anti-aliasing; roughness floored at 0.089. Lambert replaces Burley in [rendering.md](../design/rendering.md#shading-presets), as Filament chose.
- **Material data:** a 64-byte record per material in a bindless storage buffer, from glTF 2.0 metallic-roughness, with 16-bit texture indices into the global descriptor array (non-uniform indexing). Textures: albedo BC7, normal BC5, occlusion-roughness-metallic BC7, height BC4.
- **Vertex kinds:** static mesh (position, normal, tangent, UV) and foliage (adds the wind data from slice 7); one per Generator kind as [procedural.md](../design/procedural.md#decisions-at-a-glance) says.
- **Alpha modes:** opaque and masked; masked leaves use alpha-to-coverage under MSAA and a dithered test otherwise.
- **Generated materials:** slice 5's `MaterialBundle`, compressed on the worker, uploads through the Staging Ring like a cooked texture; imported Cooked Meshes get their glTF materials.
- Measured:
  - a white-furnace property test on a CPU mirror of the BRDF: no energy gain at any roughness, and less than 5% loss with compensation;
  - goldens of a material sphere grid on lavapipe;
  - shading cost per pixel on the local GPU.
- Depends on 11, and on 5 for generated maps.
- Research first: the glTF 2.0 channel layout and Slang's `NonUniformResourceIndex` spelling, both marked for re-checking in the write-up.

**Result:** Built ([materials.md](../design/materials.md)). A `Material` is a 64-byte row in `MaterialTable`, keyed per table, beside the DFG table; textures are bindless, slot 0 white. A Submesh names its material, so the cull writes a command per mesh, level and Submesh, filling each run from the front with instances that do not fade and from the back with those that do; compaction sorts both into twelve buckets for six pipelines; only fades and cut-outs `discard`. Tests: `BrdfTests` (furnace: no gain, under 5% loss), the record and push layouts against the Slang source, the cull's buckets and run ends, a second Renderer's default material, and the `materials-spheres` golden. On the RTX 5090, 1080p, draws only, solid against `discard`: one full-screen layer 0.04–0.08 ns per pixel either way, no measurable gain; 20 layers of overdraw 0.06–0.09 against 0.08–0.11 ns. Deviations: roughness floor 0.045, as Filament's; diffuse × (1 − E_spec); dithered cut-outs until MSAA, glTF `BLEND` as `Mask`; only the base colour's texture scale; height carried, not sampled, and BC5; cut-out meshes are not foliage; rows and slots are never freed.

### 15. Shading Presets

- `IShadingModel` in Slang with `shade`, `ambient` and `shadow`, and one link-time specialised permutation per Shading Preset × vertex kind × alpha mode, chosen per View when recording ([pbr-pom-and-presets.md](../research/pbr-pom-and-presets.md)).
- **Photoreal** is slice 14's model. **Anime**: a ramp, rim light, stylised specular, a per-vertex shadow threshold (as Arc System Works described for Guilty Gear Xrd), inverted-hull outlines plus a screen-space edge pass, and its own tone curve.
- A View's `ShadingPreset` switches at run time without touching a material; the sample's Settings gains the choice in slice 23.
- Measured: goldens of the same scene in both presets; switching allocates nothing and needs no graph rebuild once both permutations exist.
- Depends on 14. Slice 22 adds the post stack's hook, so 15 and 22 merge in either order but not at once: both touch `output.slang`.
- Research first: Slang's link-time specialisation under our shader cache keys ([shader-pipeline.md](../design/shader-pipeline.md)).

### 16. POM and terrain materials

- **POM** on ground and rock: 8 to 32 steps by the view angle, faded out between mips 2 and 3 and off beyond about 15 m, never on foliage; no depth write, so shadows and decals use the undisplaced surface.
- **Terrain:** triplanar mapping with height-blended splats, in **body-fixed axes**: each Node gets a body-fixed centre reduced in double plus float offsets, so both sides of a cube-face edge sample the same texels. This fixes the carried-over seam ([terrain-rendering.md](../design/terrain-rendering.md#ground-textures)): `TerrainDraw.TextureOrigin` becomes three components and the doc's seam caveat goes. POM on terrain runs on the dominant axis only.
- Terrain moves onto slice 14's material records; `TerrainMaterial` keeps its API.
- Measured:
  - a seam property test: texture coordinates on both sides of a cube-face edge agree within one texel at every level (CsCheck);
  - goldens of a cube-face corner and of POM on lavapipe;
  - terrain GPU time against M2's.
- Depends on 14. Touches the terrain shader, so it never runs beside 13 or 21's terrain change.
- Research first: Ben Golus's triplanar normal blending (the write-up could not fetch it).

### 17. Foliage rendering

- Wind in the foliage vertex shader from slice 7's word: trunk bend from height, branch sway by the lever weight and phase, leaf flutter, as Crytek described in GPU Gems 3 chapter 16. The phase also takes a per-instance position hash ([rendering.md](../design/rendering.md#scatter-rendering)).
- **Anti-aliasing:** MSAA on the Scene Target as a Quality option (off, 2×, 4×), resolved before post, so masked leaves get alpha-to-coverage. TAA is not in M3.
- Leaves: two-sided with a back-face normal flip and a wrapped transmission term, as Unreal's Two Sided Foliage model does; a material flag, not a Shading Preset.
- Wind in Hi-Z and shadows: animated depth never feeds the Hi-Z pyramid ([rendering.md](../design/rendering.md#gotchas-we-design-around)).
- A `Wind` input per Zone: direction, strength and gusts, from the Atmosphere later.
- Measured: wind displacement is continuous in time and bounded by the stiffness weights (a CPU mirror property); a golden with wind frozen at a fixed time; foliage cost per pixel.
- Depends on 7 and 14.
- Research first: MSAA against the render graph's targets and the exposure histogram (resolve before counting); the cost of 4× MSAA with dense foliage on the local GPU.
