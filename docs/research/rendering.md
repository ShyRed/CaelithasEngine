# Rendering research (CaelithasEngine) - 2026-12

Verification note: items marked [V] were fetched/checked this session; the rest are well-known primary sources cited by URL but not re-fetched. Re-verify before locking decisions.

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

## 4. Materials and shading presets
**Findings**
- glTF 2.0 metallic-roughness is the base; extensions to support: KHR_materials_emissive_strength, ior, specular, clearcoat, sheen, transmission, volume, anisotropy, KHR_texture_transform, KHR_texture_basisu, KHR_mesh_quantization, EXT_meshopt_compression. https://github.com/KhronosGroup/glTF/tree/main/extensions ; spec https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html ; reference BRDF impl: https://github.com/KhronosGroup/glTF-Sample-Renderer ; Filament PBR guide https://google.github.io/filament/Filament.html
- Parallax occlusion mapping: Tatarchuk, "Dynamic Parallax Occlusion Mapping with Approximate Soft Shadows" (I3D 2006) https://developer.amd.com/wordpress/media/2012/10/Tatarchuk-POM.pdf ; cost = per-pixel ray-march (8-32 height-texture samples, adaptive by view angle), cannot write depth cheaply, silhouettes wrong. Cheaper: relief mapping, parallax with offset limiting; Practical: LOD fade POM -> normal map by distance (Tatarchuk recommends).
- Terrain: triplanar/biplanar mapping (Quilez "biplanar mapping") https://iquilezles.org/articles/biplanar/ ; splat/height-blend; texture arrays + bindless; virtual texturing for terrain (see 5).
- Toon: Guilty Gear Xrd (Motomura, GDC 2015) https://www.youtube.com/watch?v=yhGjCzxJV3E ; Genshin/miHoYo: no primary GDC talk found, only secondary write-ups (treat as unverified)  ; Ramp-texture lighting, shadow threshold, inverted-hull outline vs screen-space edge (Sobel on depth/normal/ID).

**Recommendation: shading preset architecture**
- Split material = **surface data** (PBR params, textures, POM height) + **shading model** (function that consumes SurfaceData+LightData and returns radiance). Slang `interface IShadingModel { float3 shade(SurfaceData, LightSample, View); }` with generic/specialization per preset (Slang supports interfaces + generics + modules: https://shader-slang.org/slang/user-guide/interfaces-generics.html ). Presets: PBR (GGX + Burley/Lambert), Toon (ramp + rim + spec stylization), Unlit, Stylized-PBR. Preset = (shading model, lighting model, post-process stack, outline pass flag); one ubershader permutation per (model x vertex-kind x alpha-mode), compiled lazily and cached (section 6).
- Material in GPU: one 64-128 B struct in a bindless storage buffer, indices to textures.
- POM on by default for ground/rock, with distance fade and quality tiers, step count scaled by view angle; disabled on instanced foliage.

**Gotchas**: POM breaks shadow maps and depth for decals/contact; toon needs stable normals (smoothed-normal outline, vertex-color baked), and its light model differs (directional-only key light) so shadows/GI need preset hooks. Don't branch dynamically on preset per pixel; select via specialization constants/permutation.

## 5. Streaming
**Findings**
- KTX2 + Basis Universal: UASTC/ETC1S supercompression, transcode on load to BC7/BC5/BC1/ASTC by device. https://registry.khronos.org/KTX/specs/2.0/ktxspec.v2.html ; https://github.com/BinomialLLC/basis_universal ; Khronos KTX-Software (libktx) https://github.com/KhronosGroup/KTX-Software . Desktop GPUs all support BC; so pre-transcoded BC7 KTX2 w/ zstd supercompression is simpler and faster than Basis on desktop (Basis mainly pays off for mobile/portable, or single-source distribution). New: UASTC HDR / ASTC-HDR support in basis_universal.
- Mip streaming: keep the tail mips resident, stream higher mips by feedback (GPU-computed per-texture desired mip from screen-space derivatives, or CPU estimate from distance/size). UE streaming docs https://dev.epicgames.com/documentation/en-us/unreal-engine/texture-streaming-in-unreal-engine
- Sparse/virtual texturing: Vulkan sparse residency (sparseResidencyImage2D) https://docs.vulkan.org/spec/latest/chapters/sparsemem.html ; software VT/ clipmap alternatives (Mittring/ Barrett "Sparse Virtual Textures" GDC 2008 https://silverspaceship.com/src/svt/ ; id Tech 5 MegaTexture). UE RVT docs https://dev.epicgames.com/documentation/en-us/unreal-engine/runtime-virtual-texturing-in-unreal-engine
- Async transfer: dedicated transfer queue family (DMA engines on NVIDIA/AMD) with timeline semaphores and queue-family ownership transfers; VMA supports staging + budgets https://gpuopen-librariesandsdks.github.io/VulkanMemoryAllocator/html/ . Vulkan 1.4 `hostImageCopy` allows upload without staging where available.
- Mesh LOD streaming: Nanite streams cluster pages (fixed-size 128 KB pages, GPU requests, parent-first) - Karis 2021 (link in 2). Simplest variant: per-mesh LOD tail resident, finer LODs paged.

**Recommendation**
- v1: pre-baked BC-compressed KTX2 (zstd) with full mip chain; mip streaming with a resident-tail budget and a priority queue by feedback; loaded via a dedicated IO thread + transfer queue + timeline semaphore. Keep Basis UASTC as an import-time interchange/"portable" format later (and for ASTC on Linux handhelds).
- Virtual texturing only for terrain (large unique albedo/splat) in a later phase; use sparse residency only if profiling proves mip streaming insufficient (sparse binding is slow-ish and driver-quirky, esp. on Intel).
- Meshes: LOD tail + paged finer LODs in the mega-buffer; GPU keeps "fallback" coarse LOD so a missing page never drops geometry.

**Gotchas**: transfer queue copy granularity and image-transfer alignment constraints (check queueFamily minImageTransferGranularity); ownership transfer on exclusive resources; VMA defragmentation vs streaming churn; Windows WDDM memory budget (VK_EXT_memory_budget) must drive the pool size. Basis transcoding is CPU-bound: run on worker threads.

## 6. Caching
**Findings**
- VkPipelineCache with header validation (vendorID/deviceID/pipelineCacheUUID); pipeline_creation_cache_control (core 1.3) allows `FAIL_ON_PIPELINE_COMPILE_REQUIRED` for non-blocking checks. https://docs.vulkan.org/spec/latest/chapters/pipelines.html#pipelines-cache
- VK_EXT_graphics_pipeline_library: compile vertex-input / pre-raster / fragment-shader / fragment-output stages separately and link fast; https://docs.vulkan.org/features/latest/features/proposals/VK_EXT_graphics_pipeline_library.html ; support: NVIDIA, AMD (RADV, AMDVLK/ Windows driver), Intel on Linux Mesa partial - check gpuinfo. VK_EXT_shader_object removes pipelines for most state: https://docs.vulkan.org/features/latest/features/proposals/VK_EXT_shader_object.html (driver support is broad on NV/AMD/Intel Mesa but Khronos notes possible perf downsides vs pipelines).
- Slang: `slangc` outputs SPIR-V; supports module precompilation (.slang-module) and a compile-API with caching (`ISession`, `IModule::serialize`) https://shader-slang.org/slang/user-guide/compiling.html
- Valve Fossilize (pipeline state recording/replay for pre-warming) https://github.com/ValveSoftware/Fossilize ; Steam shader cache precedent.

**Recommendation**
- Cache hierarchy: (a) source+defines+compiler-version hash -> SPIR-V blob on disk; (b) device-keyed VkPipelineCache blob saved at exit/periodically (atomic write via temp+rename); (c) engine-level pipeline permutation table recorded each run so next launch pre-warms on a worker thread.
- Use shader objects or GPL where supported to eliminate hitching; fallback to full pipelines + async compile threads with a "default/placeholder" material until ready.
- Generated assets (trees, impostors, meshlet data, terrain tiles): key = BLAKE3/SHA-256 of canonical serialization of (generator id, generator version, parameters, seed, input asset hashes); store in `cache/<hash[0:2]>/<hash>` content-addressed, immutable, with a manifest and size-bounded LRU. Embed generator version so changes invalidate automatically; ensure deterministic floating-point/ordering (sort, avoid parallel nondeterminism) so keys imply identical outputs.

**Gotchas**: pipeline-cache blobs are driver/version specific - discard silently on mismatch. Don't hash pointers/timestamps. GPL requires `graphicsPipelineLibrary` and robust fallback; with dynamic rendering you must supply rendering formats at link/fragment-output stage.

## 7. HDR and VR
**Findings**
- Swapchain colour spaces: VK_EXT_swapchain_colorspace (`HDR10_ST2084_EXT` with A2B10G10R10 / `EXTENDED_SRGB_LINEAR_EXT` with R16G16B16A16_SFLOAT = scRGB) https://registry.khronos.org/vulkan/specs/latest/man/html/VK_EXT_swapchain_colorspace.html ; VK_EXT_hdr_metadata (`vkSetHdrMetadataEXT`) https://registry.khronos.org/vulkan/specs/latest/man/html/VK_EXT_hdr_metadata.html ; Khronos HDR sample https://github.com/KhronosGroup/Vulkan-Samples/tree/main/samples/api/hdr . Linux HDR needs Wayland colour-management (Mesa/compositor; Vulkan layer `VK_COLOR_MANAGEMENT` WSI e.g., gamescope / Mesa 25) - state is still evolving; treat as optional on Linux.
- Tonemapping: ACES (Hill fit / Narkowicz https://knarkowicz.wordpress.com/2016/01/06/aces-filmic-tone-mapping-curve/ ), AgX (Troy Sobotka; https://github.com/sobotka/AgX , Blender 4.x), Khronos PBR Neutral https://github.com/KhronosGroup/ToneMapping/tree/main/PBR_Neutral , Gran Turismo tonemapper (Uchimura, CEDEC 2017; no stable primary link found); HDR-aware ACES: Hable "Filmic Tonemapping" http://filmicworlds.com/blog/filmic-tonemapping-operators/ ; AMD "Optimized HDR tonemapping" (Lottes GDC 2016 "Advanced Techniques and Optimization of HDR Color Pipelines") https://gpuopen.com/wp-content/uploads/2016/03/GdcVulkan.pdf
- OpenXR + Vulkan: `XR_KHR_vulkan_enable2` (instance/device creation by runtime), multiview via `VK_KHR_multiview` (core 1.1) with array swapchain images, foveated rendering via `XR_FB_foveation` / `XR_META_foveation_eye_tracked` and Vulkan `VK_KHR_fragment_shading_rate` / `VK_EXT_fragment_density_map` ; spec https://registry.khronos.org/OpenXR/specs/1.1/html/xrspec.html ; Vulkan multiview https://docs.vulkan.org/guide/latest/extensions/VK_KHR_multiview.html ; NV VRS https://docs.vulkan.org/spec/latest/chapters/primsrast.html#primsrast-fragment-shading-rate . 
- [V] C# bindings: Silk.NET.OpenXR 2.23.0 (Jan 2026), netstandard2.0/2.1, net5+; 2.x continues with contributor support while 3.0 is in progress; NativeAOT marshalling issue fixed in 2.23 ("DelegateToPtr"). https://www.nuget.org/packages/Silk.NET.OpenXR ; repo https://github.com/dotnet/Silk.NET . Other C# options not evaluated (Stride has OpenXR support https://github.com/stride3d/stride); Or generate own thin bindings from `xr.xml` (https://github.com/KhronosGroup/OpenXR-Docs, registry/xr.xml) with function-pointer (`delegate* unmanaged`) style - AOT-friendly like BRUTAL's Vulkan.

**Recommendation**
- HDR: render in linear scene-referred FP16; final pass does tonemap + OETF to: sRGB (SDR), HDR10 (Rec.2020 + PQ) or scRGB FP16 (Windows). Provide paper-white and peak-nit sliders (Windows reports SDR white level via DXGI/WinRT; query it), use hdr_metadata when available. Default tonemapper: Khronos PBR Neutral or AgX for photoreal; ACES/GT option; toon preset uses its own curve (usually no filmic desaturation). Run UI in SDR-composited at paper-white.
- VR: ship after flat path is stable. Design from day one for multiview (single-pass stereo, array targets, two view/proj in a UBO) and for 90+ Hz budget; cull once against combined frustum; fixed foveated rendering via VK_KHR_fragment_shading_rate. Choose generating own `xr.xml` bindings OR Silk.NET.OpenXR (using 2.23, accept 3.0 migration); verify with a NativeAOT smoke test since the engine may publish AOT.

**Gotchas**: HDR10 vs scRGB behaviour varies by compositor/driver; windowed-mode HDR on Windows is composited; Linux HDR may fall back to SDR. OpenXR runtime picks the VkPhysicalDevice (do not choose yourself). Multiview disallows some passes (geometry shader, certain per-view cull in compute needs custom handling); post-FX must be array-aware. Temporal AA in VR needs per-eye history.

## 8. Lighting and GI
**Findings**
- Clustered forward: Olsson/Billeter/Assarsson "Clustered Deferred and Forward Shading" (HPG 2012) http://www.cse.chalmers.se/~uffe/clustered_shading_preprint.pdf ; Doom 2016 clustered forward https://advances.realtimerendering.com/s2016/Siggraph2016_idtech6.pdf . Forward keeps MSAA, supports toon/PBR per-material shading models, transparency, VR-friendly.
- Deferred/visibility-buffer: more bandwidth, one shading model per G-buffer layout, awkward with per-preset shading (toon). 
- Shadows: CSM (Dimitrov NVIDIA https://developer.download.nvidia.com/SDK/10.5/opengl/src/cascaded_shadow_maps/doc/cascaded_shadow_maps.pdf ), stable cascades, PCF/PCSS; virtual shadow maps (UE5 VSM docs https://dev.epicgames.com/documentation/en-us/unreal-engine/virtual-shadow-maps-in-unreal-engine ) are costly to build; alpha-tested forests dominate shadow cost.
- AO: GTAO (Jimenez et al. 2016) https://www.activision.com/cdn/research/Practical_Real_Time_Strategies_for_Accurate_Indirect_Occlusion_NEW%20VERSION_COLOR.pdf ; XeGTAO reference implementation https://github.com/GameTechDev/XeGTAO (MIT).
- Probe GI: DDGI (Majercik et al. JCGT 2019) https://jcgt.org/published/0008/02/01/ - needs RT (hardware or SDF/ voxel software trace) to update probes; NVIDIA RTXGI SDK https://github.com/NVIDIAGameWorks/RTXGI-DDGI (not required to use). Cheaper alternatives for open worlds: precomputed/streamed irradiance probes + SH/ambient cubes, sky-visibility ambient from terrain heightfield, reflection probes (+ SSR), Light-probe grids; Radiance cascades (Sannikov) https://github.com/Raikiri/RadianceCascadesPaper
- Atmosphere: Hillaire, "A Scalable and Production Ready Sky and Atmosphere" (EGSR 2020) https://sebh.github.io/publications/egsr2020.pdf ; Bruneton precomputed scattering https://ebruneton.github.io/precomputed_atmospheric_scattering/

**Recommendation**
- Clustered forward (3D froxel light lists in compute) with depth pre-pass; toon and PBR both fit. 4 stable CSMs for sun (texture-array, GPU-culled caster draws reuse the culling pipeline), depth-bias tuned, with distant forest shadows from impostor/lowest LOD; cached/static cascade for far range.
- GTAO (XeGTAO, MIT) at half-res + bilateral/temporal; contact shadows optional.
- GI v1: sky/ambient SH from atmosphere + reflection probes + GTAO; v2: DDGI-lite using software or optional HW RT if the device exposes VK_KHR_ray_query; do not require RT.

**Gotchas**: Forest shadow and overdraw dominate GPU cost; budget caster LOD. CSM shimmer needs texel snapping. TAA + dithered LOD + alpha-to-coverage needs consistent jitter/blue noise. DDGI leaks indoors unless visibility-weighted; update cost scales with probe count.

