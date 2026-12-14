# Rendering research: materials, streaming and caching

Sections 4 to 6 of the rendering research; the verification note and sections 1 to 3 are in [rendering.md](rendering.md), sections 7 and 8 in [rendering-hdr-and-lighting.md](rendering-hdr-and-lighting.md).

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

