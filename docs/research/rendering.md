# Rendering research (CaelithasEngine) - 2026-12

Verification note: items marked [V] were fetched/checked this session; the rest are well-known primary sources cited by URL but not re-fetched. Re-verify before locking decisions. Sections 1 to 3 are here; sections 4 to 6 are in [rendering-materials-and-streaming.md](rendering-materials-and-streaming.md) and sections 7 and 8 in [rendering-hdr-and-lighting.md](rendering-hdr-and-lighting.md).

## 1. Vulkan baseline and frame graph
**Findings**
- [V] Core 1.3: dynamic rendering, synchronization2, maintenance4, extended_dynamic_state 1/2, pipeline_creation_cache_control, private_data. Core 1.4: dynamic_rendering_local_read, push_descriptor, maintenance5/6, host_image_copy (optional), map_memory2, line_rasterization, index_type_uint8. 1.4 mandates ~30 formerly optional features, push constants >=256 B, >=7 bound sets, and every graphics/compute queue also supports transfer. https://docs.vulkan.org/spec/latest/appendices/versions.html
- Descriptor indexing (runtime arrays, update-after-bind, partially bound), buffer device address and timeline semaphores are core since 1.2 (optional features, but universal on desktop). https://docs.vulkan.org/guide/latest/extensions/VK_EXT_descriptor_indexing.html , https://docs.vulkan.org/guide/latest/extensions/VK_KHR_buffer_device_address.html
- [V] VK_EXT_descriptor_heap is the successor proposal to VK_EXT_descriptor_buffer ("intended as a full replacement ... in newer hardware"); it needs VK_KHR_shader_untyped_pointers. https://docs.vulkan.org/features/latest/features/proposals/VK_EXT_descriptor_heap.html ; descriptor_buffer: https://docs.vulkan.org/spec/latest/chapters/descriptorsets.html
- VK_EXT_mesh_shader: supported on NVIDIA Turing+, AMD RDNA2+, Intel Arc, on Windows and Linux; check coverage at https://vulkan.gpuinfo.org/listextensions.php . Spec/guide: https://docs.vulkan.org/spec/latest/chapters/mesh.html
- Frame graph: Frostbite FrameGraph (O'Donnell, GDC 2017) = declare passes/resources per frame, compile (cull unused, alias transient memory, derive barriers), execute. https://www.gdcvault.com/play/1024612/FrameGraph-Extensible-Rendering-Architecture-in 
  Practical Vulkan write-ups: Hans-Kristian Arntzen render-graph post https://themaister.net/blog/2017/08/15/render-graphs-and-vulkan-a-deep-dive/ ; Khronos sync guide https://docs.vulkan.org/guide/latest/synchronization.html ; sync examples https://github.com/KhronosGroup/Vulkan-Docs/wiki/Synchronization-Examples

**Recommendation**
- Require Vulkan 1.3 core + (1.4 when present) and a small required-feature set: dynamicRendering, synchronization2, timelineSemaphore, bufferDeviceAddress, descriptorIndexing (update-after-bind, partially bound, runtimeDescriptorArray), drawIndirectCount, multiDrawIndirect, shaderDrawParameters, samplerAnisotropy. Treat 1.4 as the target, 1.3 as the floor.
- Bindless: ONE global update-after-bind descriptor set (textures, samplers, storage buffers) plus buffer device addresses and push constants. Do NOT adopt descriptor_buffer/heap in v1 (heap is new, vendor patterns still diverging); hide descriptors behind an abstraction so it can be swapped later.
- Mesh shaders: optional fast path, not baseline. Compute-cull + indirect is the baseline (works everywhere, incl. VR GPUs of older gen).
- Build a small render graph (Frostbite-style): pass declaration, transient resource aliasing, automatic sync2 barriers, async compute/transfer queue lanes.

**Gotchas**: layout/barrier bugs are the main graph-bug source: ship validation (sync validation layer) in CI. Update-after-bind needs careful lifetime of freed slots (defer free by N frames). BRUTAL's bindings may lag newest extensions; check generated coverage for 1.4 and EXT_mesh_shader before design lock.

## 2. GPU-driven rendering
**Findings**
- Pipeline: persistent instance buffer -> compute frustum cull -> two-pass Hi-Z occlusion (pass 1 uses last frame's depth pyramid with previous-frame visible set; pass 2 re-tests the rest against the new pyramid) -> compact into indirect args -> vkCmdDrawIndexedIndirectCount. Refs: Haar & Aaltonen, "GPU-Driven Rendering Pipelines" (SIGGRAPH 2015) https://advances.realtimerendering.com/s2015/aaltonenhaar_siggraph2015_combined_final_footer_220dpi.pdf ; Wihlidal, "Optimizing the Graphics Pipeline with Compute" (GDC 2016) https://www.gdcvault.com/play/1023109/Optimizing-the-Graphics-Pipeline-With ; Zeux Niagara streams / Hi-Z writeup https://zeux.io/2020/02/27/writing-an-efficient-vulkan-renderer/ and https://vkguide.dev/docs/gpudriven/gpu_driven_engines/
- meshoptimizer: meshlet builder (`meshopt_buildMeshlets`), cone culling, simplifier, vertex cache/fetch optimisation, quantization/compression (EXT_meshopt_compression for glTF). https://github.com/zeux/meshoptimizer ; C# wrapper exists (meshoptimizer NuGet bindings, check currency); otherwise P/Invoke the C lib.
- Nanite: hierarchical cluster DAG (groups of ~128-tri clusters, simplify with locked boundaries -> crack-free), screen-space-error selection, software rasterizer for tiny tris, visibility buffer. Karis, "A Deep Dive into Nanite" (SIGGRAPH 2021) https://advances.realtimerendering.com/s2021/Karis_Nanite_SIGGRAPH_Advances_2021_final.pdf . Open-source analogues: Zeux clusterlod/meshopt `clusterize` https://github.com/zeux/meshoptimizer (clusterlod demo) ; GPUOpen mesh-shader notes https://gpuopen.com/learn/mesh_shaders/mesh_shaders-from_vertex_shader_to_mesh_shader/ ; NVIDIA nvpro "vk_lod_clusters" sample https://github.com/nvpro-samples/vk_lod_clusters
- Visibility buffer (Burns & Hunt, JCGT 2013) http://jcgt.org/published/0002/02/04/

**Recommendation**
- Phase 1: object-level GPU culling + indirect-count, one mega vertex/index buffer (suballocated) with per-mesh LOD ranges chosen on GPU by projected size. Phase 2: meshlets + cone/Hi-Z cluster cull (compute path, mesh-shader path where available). Phase 3 (only for static high-poly rock/building/terrain-detail): Nanite-style cluster LOD DAG. Feasible for a small team only as offline-built (meshopt) + GPU selection; skip software raster initially.
- Foliage keeps classic LOD chain + impostors (see 3): alpha-tested leaves and wind vertex animation break Nanite-style simplification (UE needed special "Nanite foliage"/voxel work).
- Pre-pass material model: forward+ with depth pre-pass first; consider visibility buffer later.

**Gotchas**: Hi-Z must be built from a depth buffer that excludes alpha-tested/animated geometry or you get false occlusion; reverse-Z + min/max reduction chosen consistently. Indirect-count requires drawIndirectCount (core 1.2). Mesh-shader group size limits differ per vendor (NV 126 prims/64 verts typical; AMD 128/256 flexible).

## 3. Vegetation at scale
**Findings**
- LOD chain + dithered cross-fade (screen-door/blue-noise alpha-to-coverage) avoids popping; UE docs on foliage LOD & dithered transition https://dev.epicgames.com/documentation/en-us/unreal-engine/foliage-instanced-static-meshes-in-unreal-engine
- Octahedral impostors: Ryan Brucks, "Octahedral Impostors" https://shaderbits.com/blog/octahedral-impostors ; Fortnite/UE tech "Imposter baker"; hemi-octahedral encoding from Cigolle et al. JCGT 2014 https://jcgt.org/published/0003/02/01/ . Store albedo/normal/depth(+AO) per view; blend 3 nearest views; depth-based parallax correction.
- Billboard clouds (Décoret 2003) https://dl.acm.org/doi/10.1145/882262.882360 : useful for far mid-LOD; Crysis/ Far Cry-style. HLOD for forests: merge distant tree clusters into one proxy/impostor sheet per cell (UE HLOD docs https://dev.epicgames.com/documentation/en-us/unreal-engine/hierarchical-level-of-detail-in-unreal-engine ).
- Wind: Crytek vegetation wind (GPU Gems 3 ch.16 "Vegetation Procedural Animation and Shading in Crysis") https://developer.nvidia.com/gpugems/gpugems3/part-iii-rendering/chapter-16-vegetation-procedural-animation-and-shading-crysis : main bend (trunk) + branch + leaf flutter, vertex-color/UV channels store bend weights.
- Procedural trees: Weber & Penn "Creation and rendering of realistic trees" (SIGGRAPH 1995) https://dl.acm.org/doi/10.1145/218380.218427 ; space colonization, Runions et al. 2007 http://algorithmicbotany.org/papers/colonization.egwnp2007.html ; L-systems "Algorithmic Beauty of Plants" http://algorithmicbotany.org/papers/#abop . SpeedTree docs on LOD/ cutout-geometry (leaf card reduction, bake to billboards) https://docs.speedtree.com/
- GPU instancing density: GPU-side procedural scatter (compute) per terrain tile/cell, results cached, indirect draw; Horizon Zero Dawn procedural placement GDC 2017 https://www.guerrilla-games.com/read/gpu-based-procedural-placement-in-horizon-zero-dawn

**Recommendation**
- Tree generator emits {parametric skeleton -> mesh LOD0 (branches+leaf cards) -> LOD1..N by leaf-card count/branch-level decimation -> octahedral impostor atlas}. Content-address the whole bundle by (species params, seed, generator version).
- Distances: LOD0-2 mesh (dithered fade), then impostor to horizon; HLOD merged cell proxies beyond a few km. Use per-cell GPU scatter with deterministic hash(cell, index) so no persistence needed.
- Space colonization for "natural" species; Weber-Penn for parameter-driven conifers/deciduous; both behind one `ITreeGenerator`.

**Gotchas**: Impostor lighting is baked in-view; need normal-based relighting and shadow caster using simplified geometry. Alpha-tested leaves cost overdraw: use alpha-to-coverage + mip-preserved coverage alpha. Dither fade + MSAA/TAA interplay. Wind phase should be per-instance (position hash) to avoid synchrony; impostors need cheap sway too.

