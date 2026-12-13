# Sky rendering research (CaelithasEngine) - 2026-12

Date: 2026-12-13. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: M2 slice 17 "Sky rendering": the aerial perspective (AP) depth mapping, pre-exposure with FP16 overflow, and storage images on lavapipe. Table sizes, units, EV100 formulas and Unreal's previous-frame exposure are in [atmosphere.md](atmosphere.md) sections 1, 3 and 6 and are not repeated. Unreal source was not read: Epic's public docs only.

## 1. Froxel depth distribution for ground views

**Findings**
- [V] Reference code, writing: `AP_SLICE_COUNT 32`, `AP_KM_PER_SLICE 4`, `SliceToDepth(s) = s * 4` km. The slice pass first squares the texel position: `Slice = ((id + 0.5)/32)^2 * 32`, then `tMax = Slice * 4 km`. Depth is quadratic in w. https://raw.githubusercontent.com/sebh/UnrealEngineSkyAtmosphere/master/Resources/RenderSkyRayMarching.hlsl (~270-280, 660-669)
- [V] Sampling: `Slice = depth / 4 km`; if `Slice < 0.5` then `Weight = saturate(Slice*2)` and `Slice = 0.5`; then `w = sqrt(Slice/32)` ("squared distribution"). The fade ramps luminance and opacity to zero at depth 0 and ends at half a slice, 2 km. Same file (~355-363). Steps per slice are `(id + 1) * 2`; the stored alpha is `1 - mean transmittance` (~700).
- [calc] Total length is 32 x 4 = 128 km (atmosphere.md section 1 reads it as linear). Texel centres: `128 km * ((i+0.5)/32)^2` = 31 m, 281 m, 781 m, 1.53 km, 2.53 km. Slice edges: 0, 125 m, 500 m, 1.125 km, 2 km.
- [S] Epic cvar help (search snippet): `r.SkyAtmosphere.AerialPerspectiveLUT.Depth` is the length in km, default 96; `.DepthResolution` the slice count; `.SampleCountMaxPerSlice` the samples per slice. https://dev.epicgames.com/documentation/en-us/unreal-engine/unreal-engine-console-variables-reference
- [V] "Aerial Perspective Start Depth" is in km, default 100 m; "Aerial Perspective View Distance Scale" thickens distant surfaces (no default given). https://dev.epicgames.com/documentation/en-us/unreal-engine/sky-atmosphere-component-properties-in-unreal-engine
- [calc] Error test (our script, not kept): camera 1.7 m up, Rayleigh 8 km and Mie 1.2 km scale heights (Hillaire Table 1), single scatter, neutral phase, blue, flat ground. Each texel holds the exact value at its centre; one lerp plus the fade. Worst error over 20 m to 8 km, as % of the true value at 4 km:

| Mapping | Slice 0 | Horizontal | 30 deg up |
| --- | --- | --- | --- |
| Linear, 4 km, fade below 2 km | 0-4 km | 1.7% | 4.0% |
| Quadratic, fade below 2 km (reference) | 0-125 m | 0.7% | 1.5% |
| Quadratic, fade below 31 m (texel 0) | 0-125 m | 0.8% | 0.9% |

- [calc] Linear 4 km also reads 3.5% (horizontal) and 11% (30 deg) low at 100 m in relative terms, but that is under 0.4% of the 4 km value. The cause is Mie density falling within the first km. The quadratic map has its own error: lerping in `sqrt(d)` a quantity linear in d overshoots by up to 25-30% relative between texels 0 and 1 (+29% at 100 m), under 1% of the 4 km value. The 2 km clamp hides it.

**For us** [A]
- Use the reference mapping: `depth = 128 km * ((i+0.5)/32)^2`, `w = sqrt(d/128 km)`, same 32^3 RGBA16F. The first slice is 125 m thick with a 31 m centre, against 4 km thick with a 2 km centre when linear.
- Linear 4 km would also pass (worst 4% of the 4 km value, under 0.5% of sky radiance), but squaring is free and halves the worst case. Choose squared.
- End the fade at texel 0: `weight = saturate(d / 31 m)`, `d = max(d, 31 m)`. The 30 deg worst case drops from 1.5% to 0.9% and the first 2 km stop being a straight ramp.
- Our alpha is mean transmittance, the reference stores `1 - T`. The fade must then go to `(0,0,0,1)` at d = 0, not to zero. Storing opacity is simpler if the fade is shared; pick one and name it in the LUT type.
- Clamp voxels under the ground like the reference (`PLANET_RADIUS_OFFSET`) and use the last slice beyond 128 km.

## 2. Pre-exposure and FP16 overflow

**Findings**
- [V] Filament, "Pre-exposed lights": the lighting output is exposed before the write (`luminance * camera.exposure`) so `RGB16F` holds it; half-float shading needs the lights pre-exposed, as sun values "can exceed their range". Directional light and IBLs are exposed on the CPU, punctual lights and emissive on the GPU; inputs stay single precision. https://google.github.io/filament/Filament.md.html (the `Filament.html` URL redirects there). It also defines `MEDIUMP_FLT_MAX 65504.0` (~241).
- [S] Epic's Auto Exposure doc: the previous frame's exposure is applied in the shader before writing scene colour; the project setting behind `r.UsePreExposure` enables it; `r.EyeAdaptation.PreExposureOverride` forces a value (0 = off). With auto exposure off the pre-exposure settles to a constant that is not 1 unless the cvar is 0 (https://github.com/victorbo4/ue-irradiance-modeling/pull/5). Search summaries of https://dev.epicgames.com/documentation/en-us/unreal-engine/auto-exposure-in-unreal-engine .
- [M] The tonemap divides the pre-exposure back out; the public docs do not say so.
- [V] `SkyAtmosphereLightDiskLuminance` gives the disc luminance with transmittance applied; no FP16 clamp is named. [S] The light's "Atmosphere Sun Disk Color Scale" scales the disc. https://dev.epicgames.com/documentation/en-us/unreal-engine/sky-atmosphere-component-properties-in-unreal-engine
- [V] Hillaire's sample: disc is a constant `1000000` ("arbitrary"), added where the ray misses the planet, no clamp, RGBA32F target; half angle `0.5 * 0.505 deg`. RenderSkyCommon.hlsl `GetSunLuminance` (~394-408).
- [calc] With `e = 1/(1.2 * 2^EV100)` and an unattenuated disc of 1.6e9 cd/m2 (atmosphere.md section 3), `e * L <= 65504` needs EV100 >= 14.3. EV100 15: `e` = 2.54e-5, disc 4.1e4, sun on white diffuse (112 klux, albedo 0.8) 2.85e4 x e = 0.72. EV100 -3: `e` = 6.7, Moon disc 4.9e3 x e = 3.3e4.
- [S] Others hit the same wall: a pre-exposed disc at high exposure becomes Inf in RGBA16F, then NaN through prefilter and irradiance passes; the fix is a clamp before the store. https://github.com/tomerab1/quat-3d/pull/127 (search snippet, unchecked).

**For us** [A]
- Every Scene pass writes `radiance * exposure`, `exposure = 1/(1.2 * 2^Exposure.Ev100)`, computed on the CPU in doubles and uploaded as float, one per View in the View constants. The final pass applies no exposure and only tonemaps (the `used/current` ratio of atmosphere.md section 3 waits for auto exposure).
- Before each Scene Target store of sky, disc, stars and Moon, after the exposure multiply and in float32: scale RGB by `min(1, 32768 / max(r, g, b))` (keeps hue) and zero NaN. The cap is half of 65504 so one more additive blend (disc over sky, bloom input) cannot reach Inf.
- Keep lights and LUTs in absolute units on the CPU and in the LUTs; clamp only at the store.
- Below EV100 14.3 the unclamped disc exceeds 65504, so the player sees a flat white disc; state it in the `Exposure` doc comment.

## 3. Storage images on lavapipe and portable hardware

**Findings**
- [V] Vulkan required formats, optimal tiling (columns read from the .adoc legend): `R16G16B16A16_SFLOAT` requires SAMPLED_IMAGE, BLIT_SRC, FILTER_LINEAR, STORAGE_IMAGE, COLOR_ATTACHMENT, BLEND. `R32G32B32A32_SFLOAT` requires SAMPLED_IMAGE, BLIT_SRC, STORAGE_IMAGE, COLOR_ATTACHMENT, and not FILTER_LINEAR, BLEND or atomics. https://raw.githubusercontent.com/KhronosGroup/Vulkan-Docs/main/chapters/formats.adoc (rows ~3656, 3704)
- [V] `STORAGE_IMAGE_BIT` says "an image view" can be a storage image; nothing limits it to 2D, so a 3D `STORAGE` image can be written from compute. Same file (~2180).
- [V] Reports, all platforms, optimal tiling: RGBA32F sampled 99.87%, storage 99.75%, linear 81.03%, blend 73.19%. RGBA16F sampled 99.75%, storage 99.75%, linear 99.75%, blend 99.75%. https://vulkan.gpuinfo.org/listoptimaltilingformats.php
- [V] Lavapipe (Mesa main): `maxImageDimension2D` = 1 << 14 = 16384; `maxImageDimension3D` = `1 << LP_MAX_TEXTURE_3D_LEVELS` (12) = 4096 by the Vulkan code, though llvmpipe's comment says "2K x 2K x 2K" ([M] check a device report); `maxComputeWorkGroupInvocations` 1024; `maxComputeWorkGroupSize` 1024 each; `maxComputeSharedMemorySize` 32768; `shaderStorageImageReadWithoutFormat` and `WriteWithoutFormat` true. https://gitlab.freedesktop.org/mesa/mesa/-/raw/main/src/gallium/frontends/lavapipe/lvp_device.c (475-482, 992-1048), .../src/gallium/drivers/llvmpipe/lp_screen.c (172-178, 237-240), .../lp_limits.h (50-54)
- [V] `lvp_formats.c` grants STORAGE_IMAGE (plus both without-format bits) to any format llvmpipe accepts for `PIPE_BIND_SHADER_IMAGE`; `lp_storage_image_format_supported` lists `R32G32B32A32_FLOAT` and `R16G16B16A16_FLOAT` (lp_screen.c 581-590). FILTER_LINEAR goes to every sampled format that is not pure integer, so RGBA32F filters linearly on lavapipe. The check is per format, so 3D follows. https://gitlab.freedesktop.org/mesa/mesa/-/raw/main/src/gallium/frontends/lavapipe/lvp_formats.c (~100-190)
- [S] Slang: `[format("rgba16f")]` puts that format in the SPIR-V image type and drops the `StorageImage*WithoutFormat` capabilities; without it Slang emits Unknown plus both, which validation rejects when the device feature is off. https://github.com/shader-slang/slang/issues/5969
- [S] Slang master is unsettled: PR 13537 (merged 2026-10-15) inferred `rgba32f` for a bare `RWTexture2D<float4>`, PR 13712 reverted it after regressions, PR 13987 is open. A declared format must equal the view's format. https://github.com/shader-slang/slang/pull/13537

**For us** [A]
- RGBA16F 32^3 and 192x108 storage images, and an RGBA32F 256x64 one, are valid on lavapipe and on 99.75% of reported hardware. A 256-thread group (8x8x4 or 16x16) fits 1024 invocations and 32 KiB shared memory.
- Declare `[format("rgba16f")]` or `[format("rgba32f")]` on every storage image in Slang, even on lavapipe. It avoids the capability, the version-dependent default and a format mismatch. Never write a bare `RWTexture3D<float4>`.
- The RGBA32F transmittance LUT must not rely on hardware linear filtering: 19% of reports lack it, and lavapipe would hide the bug. Do the four-tap lerp in the shader from `Load` (the table is small and read a few times per step), or check `FILTER_LINEAR` at start-up.
- At device creation require STORAGE_IMAGE for both formats (2D and 3D) and FILTER_LINEAR for RGBA16F, and fail with a readable message.

## Open points

- [M] Lavapipe `maxImageDimension3D` (4096 by code): confirm from an llvmpipe report on vulkan.gpuinfo.org or the CI log.
- [M] Whether Unreal's tonemap divides the pre-exposure as described.
