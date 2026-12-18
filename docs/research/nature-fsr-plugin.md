# Nature N2d: FSR 3.1 as an upscaler plug-in

Date: 2026-12-18. Part of the [nature foundation index](index-nature-foundation.md). Extends [nature-render-scale.md](nature-render-scale.md), whose section 1 is FSR 3.1's input contract and the seam; this is how the plug-in fills it.

Tags: [V] read at the cited source this session, [S] a secondary source, [M] memory, unverified, [calc] our arithmetic, [A] our assessment. Every source is AMD's official repository, https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK, at the commit named, unless another is given.

## 1. Which SDK release

- [V] The repository's tags run from `v1.0.0` to `v1.1.4` and then `v2.0.0` to `v2.4.0`. `v2.4.0` keeps a Vulkan backend (`Kits/FidelityFX/backend/vk`) and the upscaler's host code, but its shaders are HLSL only and its Vulkan upscaler ships as a signed DLL (`Kits/FidelityFX/signedbin/amd_fidelityfx_upscaler_vk.dll`): it cannot be built from source for Vulkan.
- [V] `v1.1.4` (commit `c6efa6bf7f2027b3ec94f28578bb5965eabb9e55`) holds FSR 3.1.4 (`FFX_FSR3UPSCALER_VERSION_*` in `sdk/include/FidelityFX/host/ffx_fsr3upscaler.h`), the Vulkan backend (`sdk/src/backends/vk/ffx_vk.cpp`) and the upscaler's GLSL passes (`sdk/src/backends/vk/shaders/fsr3upscaler/*.glsl`). It is the newest release buildable for Vulkan from source.
- [A] So the plug-in pins `v1.1.4`. The newer FSR 4 is DirectX 12 and RDNA 4 only, outside this seam.

## 2. Licences

- [V] `LICENSE.txt` and `sdk/LICENSE.txt` at `v1.1.4`: MIT, Copyright (C) 2024 Advanced Micro Devices.
- [V] What the build compiles in: the upscaler, the Vulkan backend and the shared host code (`sdk/src/shared`, `sdk/src/backends/shared`), all under that licence, and Khronos's Vulkan-Headers (`Apache-2.0 OR MIT`, its `LICENSE.md`), used under MIT.
- [V] What the build only runs: the SDK's shader compiler `FidelityFX_SC.exe` (MIT, its source in `sdk/tools/ffx_shader_compiler`, bundling MD5, SPIRV-Reflect, tiny-process-library, DXC and the Agility SDK, each with its licence beside it) and its `glslangValidator.exe`. They emit SPIR-V and reflection tables; none of their code ships.
- [V] The SDK's samples bundle more (Cauldron, ImGui, nlohmann JSON, stb, AGS and others, `framework/cauldron/framework/libs`). The plug-in builds none of them.
- [A] Shipped: MIT (FidelityFX), MIT (Vulkan-Headers), MIT (ours). Both notices are in `CaelithasEngine.Rendering.Fsr/notices`.

## 3. Building it, and Linux

- [V] The SDK's CMake is Windows-centric: `sdk/CMakeLists.txt` sets `FFX_SC_EXECUTABLE` to `tools/binary_store/FidelityFX_SC.exe`, and the shader compiler's own CMake requires MSVC (`MSVC_TOOLSET_VERSION`) and links DXC and the Agility SDK.
- [V] The shader build (`sdk/include/FidelityFX/gpu/CMakeCompileShaders.txt`, `CMakeShadersFSR3Upscaler.txt`) compiles each of 10 passes four times (wave32 and wave64 names, FP32 and FP16) over 6 options of 2 values each, into permutation headers of SPIR-V and reflection tables. FidelityFX_SC removes duplicates (`found 63 duplicates` of 64 for the shading-change pyramid): 200 headers, 18 MB of text.
- [A] SPIR-V is the same bytes on every OS, so `.github/workflows/fsr.yml` generates the headers once on `windows-latest` and both builds compile them in: MSVC for win-x64, GCC for linux-x64. We wrote our own CMake (`native/CMakeLists.txt`) over the eight host sources the upscaler needs.
- [V] The host code calls MSVC's `wcscpy_s`, `strcpy_s`, `wcstombs_s`, `sprintf_s` and `_countof` unguarded, and its non-Windows paths need `<codecvt>` and `<cmath>`. A force-included header (`native/compat/gcc`) supplies them; no SDK file is changed.
- [V] `ffxFsr3UpscalerContextCreate` asserts the private context fits `FFX_SDK_DEFAULT_CONTEXT_SIZE` (128 Ki uint32). On Linux `wchar_t` is 4 bytes and it no longer fits; the compat header raises the opaque size to 256 Ki uint32 for every translation unit of the GCC build.
- [V] The backend packs its arrays into one scratch buffer at 4-byte alignment (`CreateBackendContextVK`); with Linux's sizes they land off 16 bytes, and GCC's vectorised stores into them fault (a SIGSEGV at `vmovdqa`, seen under gdb in CI). GCC builds the SDK without vectorising.
- [V] **Outcome:** it builds and links on Ubuntu with `-Wl,--no-undefined`, loads in the headless tests, and on lavapipe creates its backend and then fails context creation with `FFX_ERROR_BACKEND_API_ERROR`, which the fallback catches. AMD does not support Linux officially, and no Linux GPU is among our test machines.

## 4. Its C API, without reflection

- [V] The SDK offers two APIs: `ffx-api` (`ffxCreateContext`, `ffxDispatch` over chained descriptor structs, `ffx-api/`) and the per-effect host API (`ffxFsr3UpscalerContextCreate`, `ffxFsr3UpscalerContextDispatch`) over a backend interface from `ffxGetInterfaceVK`.
- [A] We wrap the host API in four flat C functions (`native/caelithas_fsr.h`: version, create, dispatch, destroy) over blittable structs and raw handles, bound with `LibraryImport`: no marshalling, no reflection, NativeAOT and trim safe.
- [V] FSR 3.1's dispatch also takes the dilated depth, dilated motion and reconstructed previous depth from its caller (`ffxFsr3UpscalerGetSharedResourceDescriptions`); `ffx-api`'s provider makes them through the backend's `fpCreateResource` (`ffx-api/src/ffx_provider_fsr3upscale.cpp`). Our wrapper does the same. Passing none crashes the dispatch.
- [V] The backend takes `VkDevice`, `VkPhysicalDevice` and `vkGetDeviceProcAddr` (`VkDeviceContext`), and loads its device functions through it. But it calls five instance-level functions, `vkEnumerateDeviceExtensionProperties`, `vkGetDeviceProcAddr` and `vkCreateBuffer` by their prototypes. The wrapper defines those, forwarding through the engine's `vkGetInstanceProcAddr`, so it never links the loader.
- [V] It reads the device's capabilities from `vkEnumerateDeviceExtensionProperties` and `vkGetPhysicalDeviceFeatures2`, which report what the device supports, not what the engine enabled. It would then use wave64, FP16, `synchronization2` and AMD's markers unasked. The wrapper reports no device extensions, so FSR takes its baseline: wave32, FP32, plain barriers.
- [V] Resources are passed with their state; the backend issues its own barriers and returns each image to its state after the dispatch (`ffx_vk.cpp`, the end of `ExecuteGpuJobsVK`). Its barriers name only the depth aspect of a depth-stencil image (`getImageAspect`), which needs `separateDepthStencilLayouts` (VUID-VkImageMemoryBarrier-image-03320, seen under validation). The engine enables that Vulkan 1.2 feature where offered, and the plug-in refuses a device without it.
- [V] Inverted infinite depth: FSR checks for `cameraNear = FLT_MAX` and `cameraFar` = the near plane (`ffx_fsr3upscaler.cpp`, its parameter validation).

## 5. Masks, sharpening and mip bias

- [V] The reactive mask is R8, 0 to 1, best capped near 0.9, for pixels whose shading their motion does not explain: alpha-blended surfaces, particles. Without one FSR binds a cleared 1 × 1. The transparency-and-composition mask is for reflections and animated textures (FSR 3.1's manual, `docs/techniques/super-resolution-upscaler.md`).
- [A] Nothing alpha-blended draws before the upscale, so no T&C mask. The reactive mask carries what TAA's resolve already raises: an Anime hull's line, at TAA's 0.5.
- [V] FSR wants motion on every pixel. The pre-pass writes 0 where nothing drew; the plug-in's inputs pass writes the sky's turn there, as TAA's resolve reprojects it.
- [V] FSR's RCAS strength is `2^-(2 - 2 · sharpness)` (`ffx_fsr3upscaler.cpp`, `sharpenessRemapped`, and `ffxRcasCon`). [calc] Our RCAS scales its lobe by s, so `sharpness = 1 + log2(s) / 2` matches it: 0 at TAA's 0.25, 0.5 at TAA's 0.5.
- [V] Mip bias: `log2(render / display) - 1` (the manual's "Mipmap biasing"). The plug-in asks for -1.

## 6. Memory and cost

- [V] FSR sizes its targets once at creation for the largest render size and the output; a smaller render size uses part of them (`FFX_FSR3UPSCALER_ENABLE_DYNAMIC_RESOLUTION`). The plug-in creates its context at the output's size, so a Render Scale change costs nothing; a resize recreates it.
- [A] Shader permutations compiled in: 3.6 MB (DLL) and 5.3 MB (shared object), against 9.3 MB for AMD's prebuilt Vulkan DLL with every effect.
- Measured costs: [nature-results-core-2.md](../plans/nature-results-core-2.md), N2d.
