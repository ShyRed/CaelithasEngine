# Views and depth research (CaelithasEngine) - 2026-12

Date: 2026-12-12. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify.

Scope: M2 slice 12 "Views and depth". Covers `docs/design/rendering.md` section "Views" and the minimal mesh draw path. Precision numbers are not repeated: see [precision-and-rebasing.md](precision-and-rebasing.md) sections 3 and 6. Format and graph rules: [render-graph.md](render-graph.md).

## 1. What Views share in Unreal and Godot

**Findings**
- [S] Unreal: `FSceneRenderer` holds one `FSceneViewFamily` and an array of `FViewInfo`, one per view. One render call may draw several views (splitscreen), or an editor draws one call per viewport. Source: UE API page https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/Engine/FSceneViewFamily plus a third-party analysis.
- [V] Mesh draw commands cached on `FPrimitiveSceneInfo` are built before any view exists, so all views and passes reuse them. Dynamic mesh batches are rebuilt per view. https://dev.epicgames.com/documentation/en-us/unreal-engine/mesh-drawing-pipeline-in-unreal-engine
- [V] GPU Scene is one scene-wide primitive buffer indexed by a primitive id in shaders. Same page.
- [S] `RenderShadowDepthMaps` is a renderer method with no view argument (UE 5.7 excerpt), so shadow depths are built once per family. Shadow projection is per view (an old forum snippet skips small shadows "in this particular view"). Depth prepass loops over views. Not confirmed from source; Unreal source is under the EULA and was not read.
- [V] Godot 4: `RenderingServerDefault` draws each active viewport in turn (`draw_viewports`, `_draw_viewport`, `_draw_3d` in `servers/rendering/renderer_viewport.cpp`). A viewport owns its camera RID, its `render_buffers`, and its positional shadow atlas (`shadow_atlas_create` in `viewport_initialize`). https://github.com/godotengine/godot/blob/master/servers/rendering/renderer_viewport.cpp
- [V] `RenderSceneBuffersRD` is per viewport: named textures (colour, depth, velocity), internal and target size, MSAA, TAA, `view_count`. `CameraData` holds up to `MAX_RENDER_VIEWS` = 2 views (stereo eyes in one call). The directional shadow atlas size has no viewport argument (global). https://github.com/godotengine/godot/blob/master/servers/rendering/renderer_rd/storage_rd/render_scene_buffers_rd.h , .../renderer_scene_render.h
- [M] So Godot re-renders shadows per viewport; Unreal shares them per family. Godot is simpler, Unreal cheaper with many Views.

**Recommendation**
- Share per Frame, per Zone: instance upload, shadow maps, transmittance tables. Own per View: camera, depth and colour targets, cull, depth prepass, base pass, Hi-Z. This is already the shape of `rendering.md` "Views".
- Slice 12: a View owns its cull; shadows come later and must key on the Zone, not the View. Decided in the slice: Views in one window share the pass, the Scene Target and the depth target, each with its viewport and a depth clear over its area; a View per window, eye or panel gets its own targets.

**Gotchas**
- Shared shadows need the union of View frusta for cascade fitting [M]. Defer to the shadow slice.
- Per-View data (camera offsets) multiplies upload size by View count; hi/lo pairs are per View.

## 2. Per-draw data: push constants, ring, or SSBO

**Findings**
- [V] Vulkan requires `maxPushConstantsSize` of at least 128 bytes; the 1.4 table says 256. https://docs.vulkan.org/spec/latest/chapters/limits.html (Table 2, "Required Limits").
- [V] Reported values on Windows: 256 for 2,816 of 2,961 reports (95%), 128 for 135, rare larger. https://vulkan.gpuinfo.org/displaydevicelimit.php?name=maxPushConstantsSize&platform=windows . [M] Lavapipe reports 256; confirm in the nightly log.
- [V] NVIDIA "Vulkan Dos and Don'ts": use push constants for per-draw constant updates (benefit depends on data size and per-draw work); use dynamic uniform or storage buffer offsets for per-draw changes in buffers; keep descriptor set count low. https://developer.nvidia.com/blog/vulkan-dos-donts/
- [V] AMD RDNA guide: only per-draw-changing constants belong in push constants; each 4 bytes costs one user-data DWORD; stay under about 13 DWORDs (52 bytes) or user data spills to memory; dynamic buffers cost 2 DWORDs each. https://gpuopen.com/learn/rdna-performance-guide/
- [V] Slang: an entry-point `uniform` of plain data becomes a push constant; `[[vk::push_constant]]` puts a global uniform there; push constants use std430; at most one block per entry point (error 39033). https://shader-slang.org/slang/user-guide/spirv-target-specific.html
- [V] Slang pointers: `T*` works on SPIR-V; `MyType* p;` may be a field of a constant buffer; it becomes PhysicalStorageBuffer, so the module uses PhysicalStorageBuffer64. No pointers to locals or to textures (use `DescriptorHandle<T>`). https://shader-slang.org/slang/user-guide/convenience-features.html
- [M] Arm guidance also favours push constants for small per-draw data; not fetched. [M] GPU-driven renderers write per-draw records to an SSBO and index it by `SV_InstanceID`/`SV_StartInstanceLocation` (needs `shaderDrawParameters`, already required) or by a draw id from `drawIndirectCount`.

**Recommendation**
- Minimal mesh path: one push constant block, at most 128 bytes (portable floor). Fit: per-draw offset hi `float3` and lo `float3` (24 B), rotation as 3x3 (36 B) or quaternion (16 B), vertex and index buffer addresses (2 x 8 B), material index (4 B), plus a View-constants address (8 B, holds view rotation, projection, light, exposure). About 100 B with a quaternion. No descriptor set per draw.
- Put per-View data (view matrix, projection, directional light) in one buffer reached by an address, written once per View per Frame in a per-frame-slot ring.
- Move per-draw data to an SSBO indexed by draw id when the GPU writes draws (the cull shader of M3) or when the block would pass 128 B. Until then the CPU loop pushes per draw.

**Gotchas**
- 128 B is the guarantee, 256 B is typical but lavapipe and some mobile or Intel drivers may differ; assert `maxPushConstantsSize >= 128` at device pick and size the block with a test.
- Beyond about 52 B the AMD guide says data may spill; measure before adding fields.
- Buffer device address has no bounds checks: a bad address hangs the GPU. Validate sizes on the CPU.
- Push constants set per draw are CPU work in the frame: one call per draw is fine for a handful of draws, not thousands.

## 3. Reversed-Z infinite projection for Vulkan

**Findings**
- [V] Reed: reversed-Z with a float depth buffer gave no depth comparison errors; the logarithmic spacing of floats cancels the 1/z curve. Far plane choice barely matters; infinite far changes little. Keep view and projection separate. https://developer.nvidia.com/blog/visualizing-depth-precision/ (same text: https://www.reedbeta.com/blog/depth-precision-visualized/). OpenGL's -1..1 range wastes float precision.
- [S] Upchurch and Desbrun, "Tightening the precision of perspective rendering", J. Graphics Tools 16(1), 2012: analyses rounding error to first order and recommends separate matrices. https://www.cs.cornell.edu/~paulu/tightening.pdf (found by search, summarised via Reed; the paper itself was not read).
- [V] Vulkan clip volume is `0 <= zc <= wc` (`negativeOneToOne` off), and depth clipping off for `depthClampEnable` ignores that plane test. https://docs.vulkan.org/spec/latest/chapters/vertexpostproc.html (fragment of the page; the formulas did not extract).
- Derivation (calc). View space looks along +z, `d = z_v > 0`, `f = 1 / tan(fovy / 2)`, `a` = aspect. Clip: `x_c = (f/a) x_v`, `y_c = -f y_v` (Vulkan's y points down), `z_c = n`, `w_c = d`. Rows: `[f/a 0 0 0] [0 -f 0 0] [0 0 0 n] [0 0 1 0]`. NDC z = `n/d`: 1 at `d = n`, tending to 0 at infinity. For a view looking along -z, row 4 is `[0 0 -1 0]`.
- [M] The `-f` is the y-flip; the alternative is a negative viewport height (core since Vulkan 1.1). Pick one, not both. Flipping y changes triangle winding in screen space; set front face to match.
- Clip behaviour (calc): `d < n` gives `z_c > w_c`, so it is clipped by the far-side test, which acts as the near plane. `d = n` is kept. `d <= 0` fails `w_c > 0` and is clipped by x and y planes. Points at infinity (direction vectors, `w_v = 0`) give `z_c = 0`, `w_c = 0` and are unusable; give sky a finite `w_c`. Measured sky behaviour: precision-and-rebasing.md section 6.
- Precision: relative error in `d` is about constant (2^-24 level), so one range works. Table and measurements: precision-and-rebasing.md sections 3 and 6.

**Recommendation**
- Build the projection in double, cast to float after. Compose clip as projection times a rotation-only view; never fold in translation.
- Keep depth clamp off and `VK_EXT_depth_clip_control` off (see section 6 of the precision note).
- Unit-test the matrix: a point at `d = n` gives NDC z 1, at 1e9 m gives 1e-10 (within float), at `n/2` is clipped.

**Gotchas**
- Depth bias for shadows is relative to the exponent of z, so constants tuned for forward-Z do not transfer [V in precision note section 6].
- Reversed-Z needs every depth consumer flipped: compare op, clear value, Hi-Z max/min, linearization `d = n / z`, and SSAO or fog reading depth.
- A float depth read back as texture is exact; D32_SFLOAT cannot be sampled in a pass that also writes it as attachment without a barrier or read-only layout.

## Consequences for slice 12

**Recommendations**
1. A View owns camera, cull and per-View constants; Views in one window share its targets, each in its own area. Zone-level shared data stays outside it. No per-View copies of shadows or tables.
2. Pure projection function in double, reversed-Z, infinite far, near 0.1 m, y-flip in the matrix, clip z = n, clip w = depth; unit tests as in section 3.
3. Depth: D32_SFLOAT, clear 0, GREATER, depth clamp off, `depth_clip_control` off; sky at finite w, clip z = 0, GREATER_OR_EQUAL, writes off.
4. Mesh path: one 128-byte-max push constant block (hi/lo offset, rotation, buffer addresses, material index, View-constants address); no descriptor set per draw.
5. Per-View constants (rotation-only view, projection, directional light) in a per-frame-slot ring, reached by address. Hi/lo offsets are computed per View in double.
6. Assert `maxPushConstantsSize >= 128` at device selection.
7. Switch to an SSBO of per-draw records, indexed by draw id, when GPU culling lands.

**Open for the slice session**
- Does lavapipe in the nightly report 256 for `maxPushConstantsSize`?
- Slang SPIR-V: confirm one push block per entry point plus an `uniform T*` View pointer compiles to PhysicalStorageBuffer64 with the engine's required features.
- Read Unreal's per-family shadow pass source under its licence, only to confirm (section 1), if the shadow slice needs it.
