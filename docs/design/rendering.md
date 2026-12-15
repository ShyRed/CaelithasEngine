# Rendering

Status: designed; shader and pipeline caches, device and swapchain built (M1); instances, cull and indirect draws (M3 slice 11), two-pass Hi-Z and Detail Level fades (slice 12) built · Packages: `CaelithasEngine.Rendering` (renderer, Views, streaming, shader pipeline), `CaelithasEngine.XR` (OpenXR), `CaelithasEngine.UI` (own ImGui renderer, [ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md))

The renderer draws a dense forest, a body with a horizon, oceans and a night sky where every star is a real **Star System**. Culling, batching, **Detail Levels**, **Impostors** and streaming are built in. Materials are physically based with parallax occlusion mapping, and a **Shading Preset** changes the art style without touching a material. Output can be HDR, in several windows, splitscreen or VR.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| API | Vulkan 1.3 floor, 1.4 when present, nothing else ([ADR 0003](../adr/0003-vulkan-gpu-driven-renderer.md)) | A second API doubles every feature |
| Descriptors | One global update-after-bind set, buffer device addresses, push constants | Bindless enables GPU-driven draws. `descriptor_buffer`/`heap` too new |
| Shading | Clustered forward, depth pre-pass | Presets, MSAA, transparency and VR stay simple |
| Frame | Render graph, built rarely, zero-allocation recording | Barriers from declarations, GPU timing |
| Culling | Compute frustum, two-pass Hi-Z, indirect-count draws; meshlets later | Works on every GPU |
| Depth | Reverse-Z, D32_SFLOAT, infinite far, near 0.1 m | Range from hand to horizon |
| Detail Levels | Screen size, dithered fade band, Impostors to the horizon | No pop, no tuning, no state |
| Presets | Slang interfaces, one permutation per Shading Preset | No per-pixel branching |
| Textures | KTX2 BC7 + zstd, mip streaming | All desktop GPUs have BC |
| Shader cache | SPIR-V by content hash, then validated per-GPU pipeline cache | Cold start skips recompiling |
| HDR | FP16 linear scene, tonemap last, UI composited in HDR | Our own ImGui renderer |
| VR | OpenXR multiview, one View per eye, after the flat path | Flat path never rewritten |

## Goals and non-goals

- Millions of visible instances at 60 Hz on a mid-range desktop GPU, with no per-game batching.
- One renderer from a blade of grass to a gas giant, for Photoreal and Anime.
- Non-goals: required ray tracing, deferred shading, OpenGL, mobile.

## Design

### Vulkan baseline and device

Optional, each with a fallback: mesh shaders, ray query, pipeline libraries, shader objects, HDR colour spaces, fragment shading rate, a transfer queue.

Required (else the device is rejected, naming the gap): Vulkan 1.3, `dynamicRendering`, `synchronization2`, `timelineSemaphore`, `bufferDeviceAddress`, descriptor indexing (runtime arrays, update-after-bind, partially bound, non-uniform sampled-image indexing), `drawIndirectCount`, `drawIndirectFirstInstance`, `multiDrawIndirect`, `shaderDrawParameters`, `shaderInt64` (the GPU Scatter's hash), `shaderDemoteToHelperInvocation` (what `discard` compiles to; every 1.3 device has it), `samplerAnisotropy`, `multiview`, `VK_EXT_memory_budget`.

Device choice: discrete GPU with the most device-local memory, overridable; in VR the OpenXR runtime chooses. VMA keeps allocations under 90% of the memory budget. Details, and BRUTAL's bindings (they cover 1.4 and mesh shaders): [device-and-swapchain.md](device-and-swapchain.md).

BRUTAL has raw Vulkan bindings but no render graph or swapchain management, so we build both; its ImGui backend needs a `VkRenderPass` ([ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md)).

### Swapchains

Each window owns a swapchain, recreated on resize, HDR toggle or out-of-date. A final pass scales render size into the swapchain. Default present mode FIFO; 2 frames in flight; per-frame slots hold screenshot readback and timestamps. Semaphores and recreation: [device-and-swapchain.md](device-and-swapchain.md#swapchain).

### Render graph

Passes declare the targets they read and write; the graph orders them by Render Phase, culls unused ones and derives `synchronization2` barriers into a Render Plan, rebuilt only when a feature, View count or size class changes. Recording allocates nothing and reads only the Extract ([threading.md](threading.md#the-frame-and-the-tick)). A resize recreates targets, not the plan. Every pass is a GPU timestamp scope, shown in an overlay and written to scripted-run JSON. Rules and timings: [render-graph.md](render-graph.md).

### Views

A **View** is one **Camera** rendering into one target: a window, a splitscreen part, a VR eye or an editor panel. Views share Zone-level work (shadows, Sky Objects, transmittance tables) and each culls on its own. Moved to [views-and-depth.md](views-and-depth.md#views).

### Camera-relative rendering and depth

Transforms are worked in double relative to the View's camera and reach the GPU as hi/lo float offsets with a rotation-only view matrix; depth is one reversed-Z, infinite-far `D32_SFLOAT` range, and the sky draws last at clip z = 0 with `GREATER_OR_EQUAL`. Moved to [views-and-depth.md](views-and-depth.md#camera-relative-rendering), with the slice 12 mesh path.

### GPU-driven pipeline

1. Persistent instance buffers per Zone and per Surface Chunk, updated only for changes.
2. Compute frustum cull per View, with Detail Level selection on the GPU.
3. Two-pass Hi-Z per View: `cull-early` → `draw-early` (solid, terrain) → `hiz-build` → `cull-late` → `draw-late` → `hiz-build` → `cull-foliage` → `draw-foliage`. Foliage never feeds the pyramid ([gpu-culling.md](gpu-culling.md#pass-order)).
4. Compaction into indirect arguments, `vkCmdDrawIndexedIndirectCount`.
5. One suballocated vertex/index mega-buffer with per-mesh Detail Level ranges.

Budget: cull under 0.5 ms for 1M instances; about 0.06 ms on an RTX 5090 (M3 slice 11).

Built in M3 slices 11 and 12; the details moved to [gpu-culling.md](gpu-culling.md). The pyramid is a **MIN** reduction, as reversed Z puts the farthest depth lowest.

### Detail Levels and Impostors

Selection is by projected screen size of the bounding sphere, with thresholds from the mesh's **Generator** ([procedural.md](procedural.md)). A stateless **Fade Band** 10% above each switch height draws an instance in both levels with complementary dither, so a switch fades as the camera moves, with no timer or hysteresis ([gpu-culling.md](gpu-culling.md#fade-band)). Alpha-to-coverage replaces the dither under MSAA.

The last level is an octahedral Impostor (hemi-octahedral 12x12 views, 2048 px; two BC7 textures: albedo with coverage, normal with depth), blending the 3 nearest views, each with one parallax step from its depth, and writing no pixel depth so early-Z holds. It replaces Level 3 at about 100 px of tree height at 1080p ([impostors.md](../research/impostors.md#6-results-slice-1a)). The renderer bakes it on the GPU from the bundle's Level 0 on first use and stores it in the **Asset Cache**, keyed by the bake's inputs plus its version; it is relit from stored normals by the View's Shading Preset ([impostors.md](impostors.md)). It is to cast shadows through a simplified proxy (slice 20). Far proxies, one per Surface Chunk beyond a few kilometres, wait past M3 ([impostors.md](impostors.md#constraints-and-limits)).

### Scatter rendering

Two paths, one rule ([procedural.md](procedural-content.md#scatter)). **Anything with collision or gameplay meaning** (trees, blocking rocks, harvestables) comes from the authoritative CPU Scatter; the renderer draws those instances from the CPU result, uploaded per Surface Chunk. **Visual-only instances** (grass, flowers, small debris, ground cover) come from the GPU Scatter: a compute pass per Node from the same integer hash and the CPU Surface Chunks' heights, appending into the instance pool; they never feed gameplay. Grass keeps clear of the CPU layers' instances, and a parity probe checks GPU against CPU ([procedural-content.md](procedural-content.md#gpu-scatter)). Wind phase is a per-instance position hash. Grass instances are Clumps whose levels are blades of 7, 5 and 4 vertices, then an opaque spiked card ([procedural-content.md](procedural-content.md#grass)).

### Materials

A material is **surface data** (glTF 2.0 metallic-roughness plus clearcoat, sheen, transmission, volume, anisotropy, specular, ior, emissive strength, texture transform, height map; in a bindless buffer) kept apart from the **shading model**. Slice 14 built metallic-roughness, emission and cut-outs: [materials.md](materials.md), which also holds POM, triplanar terrain and the quality presets.

### Shading Presets

A preset is a Slang module exporting the `ShadingModel` the Views pass links, plus Post Effects, a tone curve and an outline flag; each View picks one when recording. Built in slice 15: [shading-presets.md](shading-presets.md).

| Preset | Shading |
| --- | --- |
| Photoreal (default) | GGX, Lambert diffuse, clustered lights, GTAO, AgX or PBR Neutral |
| Anime | Ramp-lit toon, rim, stylised specular, outlines (inverted hull plus screen-space edges), own tone curve, smoothed normals |

Stylized (painterly) and Retro follow on the same interface; a game registers its own on the app builder. Presets have shadow and ambient hooks, because toon wants a hard threshold.

### Lighting

- Clustered forward: froxel light lists in compute.
- Sun: 4 stable cascades in a texture array, texel-snapped in double, far cascades refreshed round-robin, casters reusing the cull pipeline; distant forest shadows from the Impostor proxy.
- GTAO (XeGTAO, MIT) at half resolution, temporal.
- Ambient: sky SH from the Atmosphere plus reflection probes.

### Surfaces

All kinds share one Surface Chunk streaming layer: priority by screen-space error, LRU by node, parent kept until children are ready.

| Surface kind | Rendering |
| --- | --- |
| Heightmap | Cube-sphere, 6 quadtrees, CDLOD with a 3D morph on one shared grid mesh, vertices from a Tile Pool; Nodes picked by distance in double; 65x65 samples plus border; neighbour level delta at most 1 ([terrain-rendering.md](terrain-rendering.md)) |
| Voxel | Meshes per voxel cell, through the normal GPU-driven path |
| Gas giant | Volumetric shell raymarched from a volume descriptor with banded and flow noise |

Collision comes from the same samples as the visuals.

### Water

Water comes from the body's `ISurface` liquid layer (sea level and water bodies, [universe.md](universe.md)), so rendering, buoyancy and audio read one source.

- **Ocean and lakes**: an FFT spectrum ocean near the camera or Gerstner sums on weaker GPUs, cascaded and blended to a flat plane with distance. Wave parameters come from `Wind`; the CPU evaluates the same wave function for buoyancy ([gameplay.md](gameplay.md)).
- **Look**: Fresnel, planar reflection for small lakes, screen-space reflection plus the sky probe elsewhere, refraction from a copy of the opaque colour and depth, depth-based absorption and foam at the shoreline and on wave crests.
- **Rivers**: flow maps baked per Surface Chunk from the terrain Generator's river network ([procedural.md](procedural.md#terrain-generator)) scroll normals and foam along the flow.
- **Underwater**: volume fog and caustics below the surface; audio switches to its underwater snapshot.

### Atmosphere and Sky Objects

Hillaire's tables from a per-body `AtmosphereDesc`, in lux and cd/m², with stars and the moon composited at far depth: [atmosphere-and-sky.md](atmosphere-and-sky.md).

### Streaming

- Textures: KTX2 BC7/BC5/BC1 with zstd and full mips; tail mips resident; priority by desired mip (CPU estimate in v1, GPU feedback later). Virtual texturing only if profiling demands.
- Meshes: coarse levels resident, finer paged in; old meshes stay until replacements are uploaded.
- Reads on a `Streaming` scheduler; uploads through the Staging Ring on a transfer queue (graphics queue fallback), 8 MiB and 2 ms per Frame.
- Budgets from `VK_EXT_memory_budget`: 60% textures, 15% meshes, 25% targets. Built: [gpu-upload.md](gpu-upload.md).

### Shader pipeline and caches

Slang compiles at run time on workers into the Asset Cache, keyed on every input including each included file, so a warm start never loads a Slang global session. Each GPU's `VkPipelineCache` is stored behind our own validated header, and each run's permutation table pre-warms the next start. M1 builds monolithic pipelines at load; pipeline libraries or shader objects come later where present. New pipelines build in the background while the old set keeps drawing, with a placeholder for first-use permutations; the last two sets are kept for instant revert. Keys, worker sessions and the blob header: [shader-pipeline.md](shader-pipeline.md).

### HDR output

FP16 Scene Target (1.0 = paper white); a final pass tonemaps, composites the UI at paper white and encodes to sRGB, HDR10 or scRGB. Default tonemapper AgX, adapted to the peak; PBR Neutral and ACES optional; Anime has its own curve. Details: [hdr-output.md](hdr-output.md).

### VR

`CaelithasEngine.XR` uses `XR_KHR_vulkan_enable2` (the runtime picks the device). Eyes are two Views drawn with multiview into array targets, one cull, fixed foveation with `KHR_fragment_shading_rate`, per-eye temporal history, pacing by `xrWaitFrame`, target 90 Hz. VR input is in [ui-and-input.md](ui-and-input.md#vr-input). Bindings: generated from `xr.xml` or Silk.NET.OpenXR (open question); BRUTAL has no OpenXR.

## API sketch

```csharp
var app = EngineApp.CreateBuilder(args)
    .UseRendering(r => r
        .ShadingPreset(ShadingPreset.Photoreal)
        .Hdr(HdrMode.Auto)
        .Quality(Quality.High))
    .Build();

// In a Game: splitscreen with a per-View Shading Preset, plus a second window sharing a camera
var left  = game.Views.Create(game.Windows.Main, player1.Camera, ViewArea.LeftHalf);
var right = game.Views.Create(game.Windows.Main, player2.Camera, ViewArea.RightHalf);
right.ShadingPreset = ShadingPreset.Anime;     // same materials, different Shading Preset
// Generators supply Detail Levels; the renderer bakes Impostors and draws Scatter
body.Surface.Scatter.Add(Scatter.Forest(density: 0.8f));
```

## Gotchas we design around

- Barrier bugs: barriers come only from declarations; CI runs sync validation.
- Bindless slots reused too early: free after 3 frames.
- Hi-Z from alpha-tested or animated depth occludes falsely: foliage is culled and drawn after the pyramid is finished and never feeds it.
- POM breaks shadows and decals: undisplaced surface for both.
- Dither fade with TAA or MSAA: one blue-noise source and jitter sequence for all.
- Foreign pipeline cache crashes some drivers: validate header and SHA first.
- Implicit overlay layers cause false validation errors: scripted runs disable them.

## Debug Views and tests

The Editor ([editor-and-tools.md](editor-and-tools.md)) offers per View: wireframe, Detail Level colours, overdraw, culling stats, Hi-Z, shadow cascades, Zones, light clusters, texture residency, Impostor atlas, Scatter density, Atmosphere LUTs, water cascades and the GPU pass timing overlay.

Tests: a hazard simulator replays random render graphs; a shared-layout test reads Slang and C# sides; cache tests (header validation, atomic writes, order-stable compile); zero-allocation frame recording. Scripted runs of the sample game take screenshots, dump pass timings and run under sync validation. A bench measures cull time for 1M instances and cold and warm shader start.

## Open questions

- Own `xr.xml` bindings or Silk.NET.OpenXR under NativeAOT? Smoke test.
- Do pipeline libraries remove permutation hitches, or is background building enough?

## Sources

- [rendering research](../research/rendering.md) sections 1 to 3, [4 to 6](../research/rendering-materials-and-streaming.md) and [7 and 8](../research/rendering-hdr-and-lighting.md); [large-worlds research](../research/large-worlds.md) sections 2 to 5; [atmosphere research](../research/atmosphere.md).
- [views-and-depth.md](views-and-depth.md) for Views, cameras and depth.
- ADRs [0002](../adr/0002-hierarchical-coordinates-and-zones.md), [0003](../adr/0003-vulkan-gpu-driven-renderer.md), [0011](../adr/0011-own-imgui-renderer-and-ui-kit.md), [0013](../adr/0013-no-real-star-catalog-in-the-repository.md).
