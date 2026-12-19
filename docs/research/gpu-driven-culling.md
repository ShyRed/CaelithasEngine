# GPU-driven culling research (CaelithasEngine) - 2026-12

Date: 2026-12-14. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: M3 culling and drawing of instances and terrain Nodes: two-pass Hi-Z, reversed Z, projection, draw records, Detail Levels, cascades. Pipeline outline and budget are in [rendering.md](../design/rendering.md#gpu-driven-pipeline); reversed Z and the mesh path in [views-and-depth.md](../design/views-and-depth.md). Scatter placement is out of scope.

## 1. Two-pass occlusion as shipped

**Findings**
- [S] Haar and Aaltonen (SIGGRAPH 2015): clusters of 64 triangles, culled against last frame's depth pyramid (reprojected, about 50 us), then a second pass fills the gaps. The two-phase scheme is Aaltonen's RedLynx half of the deck, not Assassin's Creed Unity's ([two-pass-hi-z.md](two-pass-hi-z.md#1-two-phase-occlusion-as-shipped)). Aaltonen later wrote that Nanite uses the same algorithm. Search summary (PDF unreadable here) of https://advances.realtimerendering.com/s2015/aaltonenhaar_siggraph2015_combined_final_footer_220dpi.pdf and https://x.com/SebAaltonen/status/1402954450281578501
- [V] Wihlidal (GDC 2016): clusters of 256 triangles, tested against view cone, frustum sphere and Hi-Z box. Empty draws cost about 300 ns each, up to about 1.5 ms in a 60 Hz game, so compact them out. Depth reduction 41 us at 1080p on Xbox One. PC (Fury X) cull 0.06 ms, scene size not stated. https://archive.org/stream/GDC2016Wihlidal/GDC2016-Wihlidal_djvu.txt
- [S] Nanite (Karis, SIGGRAPH 2021): main pass tests the current selection against last frame's pyramid with last frame's transforms; it keeps no last-visible set ([two-pass-hi-z.md](two-pass-hi-z.md#1-two-phase-occlusion-as-shipped)). The pyramid is built, then a post pass retests the occluded rest against it. Slides report 406 us for the main cluster cull and 102 us for the post pass. Search summary of https://advances.realtimerendering.com/s2021/Karis_Nanite_SIGGRAPH_Advances_2021_final.pdf (too big to fetch).
- [V] niagara (MIT, Kapoulkine), `drawcull.comp.glsl`: one thread per draw, local size 64, specialisation constant `LATE`. Early pass: frustum test only, draws what `drawVisibility[]` marks visible. Late pass: frustum plus occlusion for all, writes `drawVisibility[]`, emits only draws not drawn early. Output: `atomicAdd` on a command counter, then a `MeshDrawCommand` carrying `drawId`. https://raw.githubusercontent.com/zeux/niagara/master/src/shaders/drawcull.comp.glsl . Licence MIT: https://github.com/zeux/niagara/blob/master/LICENSE.md
- [V] niagara's pyramid uses a min-reduction sampler (one fetch gives the min of a 2x2 quad), and a gather-based dilated variant. https://raw.githubusercontent.com/zeux/niagara/master/src/shaders/depthreduce.comp.glsl

**For us**
- [A] Follow niagara: the early pass has no occlusion test, so static content needs no previous matrices. Visibility is one bit per instance per View (125 KB per 1M [calc]).
- [A] Moving instances have no previous transform on the GPU: they skip the early pass.

## 2. Hi-Z and reversed Z

**Findings**
- [V] `VK_EXT_sampler_filter_minmax` adds sampler reduction modes WEIGHTED_AVERAGE, MIN and MAX, promoted to Vulkan 1.2 core, gated by a format feature bit. https://docs.vulkan.org/refpages/latest/refpages/source/VK_EXT_sampler_filter_minmax.html . The page says nothing on depth formats.
- [V] niagara tests `depthSphere > depth` with `depthSphere = znear / (centre.z - radius)` and a MIN pyramid, which is the reversed, infinite-far convention. Same shader URL as above.
- [A] The conservative value is the farthest depth in the region. Under reversed Z, far is the smallest value, so the pyramid keeps the MIN, not the max. Non-reversed Z uses MAX. [rendering.md](../design/rendering.md) Gotchas and [views-and-depth.md](views-and-depth.md) only say "flip it"; this is the flip. A sphere is visible if its nearest depth `n / (z - r)` is greater than the pyramid value (larger = nearer).
- [V] lavapipe reports `multiDrawIndirect`, `drawIndirectCount`, `samplerFilterMinmax` true (llvmpipe, LLVM 15 report, Sascha Willems' database). https://vulkan.gpuinfo.org/displayreport.php?id=30352 . Still true on Mesa 26.2.4 (section 9).

**For us**
- [A] Superseded: rounding down is not strictly conservative. Mip 0 is ceil(depth/2), levels halve rounding up, built from clamped integer loads ([two-pass-hi-z.md](two-pass-hi-z.md#3-odd-sizes)).
- [A] Pick the mip so the projected box covers at most 2x2 texels, then sample its four corners (a box need not align to texels).

## 3. Projection and cost

**Findings**
- [V] Mara and McGuire (JCGT 2013): analytic 2D bounds of a projected, near-clipped sphere; code accompanies it (licence not checked). https://jcgt.org/published/0002/02/05/paper.pdf (via search summary)
- [V] Kapoulkine specialises it (no near clip, symmetric projection): sphere 86 GCN instructions, box 138; a cheap box is 1.65x too large and loses about 10% of occlusion. No licence stated. https://zeux.io/2023/01/12/approximate-projected-bounds/

**For us**
- [A] Use the exact sphere projection, written from the paper. A sphere crossing the near plane counts as visible, as Kapoulkine does.
- [calc] 1M instances at 32 B plus a 16 B bounds row is 48 MB. At 250 GB/s (mid-range) that is 0.19 ms per full read. Both passes together should fit 0.5 ms; to measure.

## 4. Draw records, compaction, buckets

**Findings**
- [V] vkguide: per-instance `{ObjectID, BatchID}`; the cull `atomicAdd`s the batch's `instanceCount`, writes the ObjectID at `firstInstance + slot`, and the vertex shader reads the ID from that list. No `gl_DrawID`. Order is non-deterministic. https://vkguide.dev/docs/gpudriven/compute_culling/
- [V] niagara emits one command per draw, one instance each, with the draw id in the command. Indirect draws cannot switch pipelines, so buckets by pipeline are made on the CPU: https://zeux.io/2020/02/27/writing-an-efficient-vulkan-renderer/
- [V] Wihlidal compacts draws with group-shared atomics, or one atomic per wavefront on GCN (section 1 URL).

**For us**
- [A] A forest has few meshes and many instances, so niagara's one-instance-per-draw is wrong for it. Use the vkguide shape: one indirect command per (mesh, Detail Level) bucket with `firstInstance` = its region in a visible list; the cull appends `{instanceIndex, fade}` (8 B) there. Commands are few (hundreds), so empty draws cost little but compact the commands (not instances) so `drawIndirectCount` skips empty ones.
- [A] Atomics, not prefix sums: order does not matter for opaque and alpha-tested draws. Tests compare visible sets.
- [A] Bucket by pipeline (Shading Preset x vertex kind x alpha mode), then mesh, then Detail Level; one `drawIndirectCount` per pipeline. A bucket's region is sized by its instance count, once per View.
- [A] Instance, 32 B: position (float3, relative to the Zone or Surface Chunk origin), scale, packed rotation (8 B), mesh id, flags, Seed bits. Bounds come from a per-mesh table.

## 5. Detail Level and cross-fade

**Findings**
- [V] niagara picks the highest LOD whose error is under `distance * lodTarget / scale`. Same URL as section 1.
- [A] Ours is screen size with 10% hysteresis ([rendering.md](../design/rendering-scene.md#detail-levels-and-impostors)); a stateless GPU pick cannot see hysteresis, but a band can replace it.

**For us**
- [A] Stateless fade (default): in the band between two thresholds (say 0.9x to 1.1x) the instance is emitted twice, once in each level with fade `t` from its projected size; the fragment shader dithers against blue noise, the finer level with `t`, the coarser with `1 - t`. No state or clock, so tests reproduce; the fade follows camera motion, not 0.25 s. A timed fade needs 4 B of state per instance.

## 6. False occlusion and pass order

**Findings**
- [A] [rendering.md](../design/rendering.md) Gotchas says "opaque static depth only", with no recipe.

**For us**
- [A] Draw solid geometry (terrain, rocks, trunks) first, build the pyramid, then draw alpha-tested and animated foliage, culled once against the current pyramid. Foliage never enters it.
- [A] Sequence per View, as render-graph passes: `cull-early` (frustum, Detail Level, last-frame bit) -> `draw-early` (solid) -> `hiz-build-1` -> `cull-late` (frustum + pyramid 1 for the rest, rewrites visibility bits) -> `draw-late` (solid) -> `hiz-build-2` -> `cull-foliage` (against pyramid 2) -> `draw-foliage`.
- [A] VR eyes share one cull on the combined frustum; how the pyramid then works is for the XR slice.

## 7. Shadow cascades

**Findings**
- [S] Nanite adds a needed-pages mask test to shadow culling (search summary, section 1 URL). We have no virtual shadow maps.

**For us**
- [A] Same cull shader in a cascade mode: the cascade box replaces the frustum, no occlusion test, and the Detail Level comes from the main View so shadow and image agree. Drop casters below about 1 cascade texel. One dispatch per cascade. Far forest shadows come from the Impostor proxy as designed.

## 8. Terrain Nodes

**Findings**
- [V] Cesium horizon culling: scale space so the ellipsoid is a unit sphere; for camera `C` and point `T`, `h2 = |C|^2 - 1`, `V = T - C`, `d = -(V.C)`; hidden if `d > h2` and `d^2 / |V|^2 > h2`. No trig or square root; about 15% more tiles culled. The occludee must be conservative; terrain below the ellipsoid needs care. https://cesium.com/blog/2013/04/25/horizon-culling/
- [V] Our drawn set is 259 Nodes at 1080p on the ground, and over half of what is selected lies outside the view ([terrain-rendering.md](../design/terrain-rendering.md)). The draw is already one instanced draw per View and terrain.

**For us**
- [A] Keep selection on the CPU: it is in double, deterministic and headless ([universe-surfaces.md](../design/universe-surfaces.md#selection)). The GPU culls the selected list (frustum, horizon, pyramid). The work is negligible; the gain is occlusion by mountains and one shared draw path. The Node list becomes indirect instances of the existing grid mesh.
- [A] Horizon: a unit sphere (radius 1, body radius scaled) makes Cesium's test exact for our bodies. Per Node, cache a conservative horizon point (Cesium's caveat) with its `Bounds`.
- [A] Force-splitting neighbours: the selector then never refuses a split, so the `PixelError` floor that stops refinement ([terrain-rendering.md](../design/terrain-rendering.md) Open questions) goes, and the extra Nodes it adds are outside the view, which the GPU cull now drops from drawing but not from the pool. Cost is pool slots: measure before adopting.
- [A] Priority-aware eviction: order victims by (not touched this Frame, then lowest screen error priority, then LRU), never a root or an ancestor of a selected Node. Cull-rejected Nodes stay "touched" for one Frame so a turn does not thrash.

## 9. Slice 11's open items (2026-12)

**Findings**
- [V] The nightly's lavapipe is Ubuntu 26.04's Mesa 26.2.4 (driver info "Mesa 26.2.4-1ubuntu1~26.04.1 (LLVM 22.1.2)" in the 2026-12-13 run). At tag `mesa-26.2.4` it reports `drawIndirectCount`, `drawIndirectFirstInstance`, `shaderDrawParameters` and `samplerFilterMinmax` as true and `multiDrawIndirect` from the gallium cap, with `filterMinmaxSingleComponentFormats` and `filterMinmaxImageComponentMapping` true: https://gitlab.freedesktop.org/mesa/mesa/-/blob/mesa-26.2.4/src/gallium/frontends/lavapipe/lvp_device.c . `D32_SFLOAT` and `R32_SFLOAT` get `SAMPLED_IMAGE_FILTER_MINMAX` (`lvp_is_filter_minmax_format_supported`): https://gitlab.freedesktop.org/mesa/mesa/-/blob/mesa-26.2.4/src/gallium/frontends/lavapipe/lvp_formats.c . This confirms section 2's older LLVM 15 report on the Mesa the nightly runs. The job installs Mesa unpinned, so a newer Ubuntu package could change this; the device check names a missing feature.
- [V] A non-zero `firstInstance` in an indirect command needs the `drawIndirectFirstInstance` feature: https://registry.khronos.org/vulkan/specs/latest/man/html/VkDrawIndexedIndirectCommand.html
- [V] Slang maps `SV_VulkanInstanceID` to `gl_InstanceIndex`, which counts from `firstInstance`; `SV_InstanceID` is `InstanceIndex - BaseInstance`, which restarts at 0 in every command: https://github.com/shader-slang/slang/blob/master/docs/user-guide/a2-01-spirv-target-specific.md
- [V] Slice 1b's spike tried three record shapes ([gpu-scatter.md](gpu-scatter.md)): 32 B with absolute hi/lo, 16 B chunk-relative float, 8 B quantised. Its visible entry is `{index, chunk}` (8 B), appended by `atomicAdd` on the bucket's `instanceCount`, per thread or once per wave.

**For us**
- [A] Built: the 32 B record holds a float position from its **Instance Group**'s origin, scale, the rotation as four snorm16 and a 24-bit mesh row; the group's hi/lo offset is worked per View in double, as M2's precision path does, so a record needs no hi/lo of its own. Albedo takes the last 4 B (R10G10B10) until materials have records.
- [A] Mesh bounds are a 48 B row (sphere, four switch heights, first command, level count) rather than 16 B: the cull reads the levels from the same row.
- [A] Per-thread `InterlockedAdd`, not wave-aggregated: simpler, and 1M instances culled in about 0.06 ms on an RTX 5090 (slice 11's result). Wave aggregation stays an option if the late pass or foliage needs it.
- [A] A command's visible run is sized by its mesh's instance count, once per Detail Level, so a View's visible list is up to four times the instances. A count-then-prefix pass would halve it at the cost of a dispatch; not needed at 8 B an entry.

## Choices this drives

1. Pipeline of section 6; one cull source with a specialisation constant for early, late, foliage and cascade modes.
2. Pyramid: MIN reduction under reversed Z, `samplerFilterMinmax` first, gather fallback; built after the early pass and again after the late pass; solid depth only.
3. Draws: one command per (pipeline, mesh, Detail Level), visible list of 8 B entries, `firstInstance` into it, `drawIndirectCount` per pipeline. 32 B instance, 16 B mesh bounds row.
4. Detail Level: stateless fade band. Needs a one-line change in [rendering.md](../design/rendering-scene.md#detail-levels-and-impostors): "cross-fades over about 0.25 s" becomes a screen-size band (or per-instance state, if the owner insists on time).
5. Terrain: CPU selection stays; GPU frustum, horizon and Hi-Z cull of the selected Nodes. Update [terrain-rendering.md](../design/terrain-rendering.md) "Open questions" with the eviction order and the force-split trial.
6. Tests: a CPU mirror of the cull maths (projection, planes, horizon, Detail Level pick) with property tests (a visible point is never culled; GPU and mirror agree); a GPU readback test of visible counts, with a wall hiding a forest and a leaf that hides nothing; a lavapipe run for counts; a Bench cull timing at 1M instances.
7. Licences: niagara is MIT. The paper's and the blog's code have no licence checked: write our own from the maths.
