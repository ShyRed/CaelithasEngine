# Sky ambient: primary sources (CaelithasEngine) - 2026-12

Date: 2026-12-16. Companion to [sky-ambient.md](sky-ambient.md), which read these sources as summaries. Legend: [V] = read this session (PDFs downloaded and read as text); [S] = secondary or search summary; [M] = memory; [calc] = our arithmetic; [A] = analysis.

## 1. Hillaire, EGSR 2020 (CGF 39(4))

**Findings**
- [V] Sky-View table: latitude/longitude about the local up. A quadratic curve packs texels at the horizon: `v = 0.5 + 0.5 sign(l) sqrt(|l| / (pi/2))`. The sun disc is composited after. https://sebh.github.io/publications/egsr2020.pdf
- [V] The MIT sample differs from that text. The table is 192 x 108; `v = 0.5` is the geometric horizon, which dips by `Beta = acos(sqrt(h^2 - R^2) / h)` at height `h`; `u` is the cosine of the view-to-sun azimuth, also squared, so one half-turn is stored and the other is its mirror. https://raw.githubusercontent.com/sebh/UnrealEngineSkyAtmosphere/master/Resources/RenderSkyCommon.hlsl
- [V] Aerial perspective: 32 x 32 x 32 over the frustum, in-scatter RGB plus mean transmittance in A, "32 kilometers" deep. The sample: `AP_KM_PER_SLICE = 4`, squared slices (`((i + 0.5) / 32)^2 * 32`), so 128 km at the far end, and the first half slice fades to zero. https://raw.githubusercontent.com/sebh/UnrealEngineSkyAtmosphere/master/Resources/RenderSkyRayMarching.hlsl
- [V] GTX 1080: sky and aerial perspective on screen 0.14 ms; all tables plus screen 0.31 ms at 720p; each table 0.01-0.07 ms. From space (ray marching) 0.5 ms total. About 1 ms for the sky on an iPhone 6s. Slides: https://blog.selfshadow.com/publications/s2020-shading-course/hillaire/s2020_pbs_hillaire_slides.pdf
- [V] Error against a path tracer: RMSE about 1e-3 for Earth; the isotropic multi-scatter step costs 0.0058 (Mie g = 0) and 0.039 (g = 0.8).
- [V] Neither the paper nor the sample lights the world from the sky: no Sky Light, SH or lower hemisphere. Epic's Sky Light page: Real Time Capture takes in Sky Atmosphere, cube 128 by default, time slicing on, and "Lower Hemisphere Is Solid Color" fills below the horizon. https://dev.epicgames.com/documentation/en-us/unreal-engine/sky-lights-in-unreal-engine
- No readable source says Unreal derives the sky light from the Sky-View table. Treat Unreal as a cube capture. The sample is MIT, "Copyright (c) 2020 Epic Games".

**For us**
- Project our 192 x 108 table with the sample's inverse mapping (with `Beta`), weight each texel by true solid angle (the squared mapping makes it non-uniform), and mirror the azimuth.
- Below-horizon texels see ground in-scatter, not sky: skip them and use the single lower-hemisphere colour.
- Test distances 1, 8, 64 km sit inside 128 km. The first slice ends at 0.125 km; 1 km is slice 2.8.

## 2. Specular ambient

**Findings**
- [V] Karis 2013: the split sum is exact for a constant `Li`. The prefilter assumes `n = v = r`, "the larger source of error"; it loses long reflections at grazing angles. It weights by `NoL`. Roughness lives in cube mips (no formula given). The environment BRDF is a scale and bias on `F0` in a 2D table over roughness and `cos v`, R16G16. https://blog.selfshadow.com/publications/s2013-shading-course/karis/s2013_pbs_epic_notes_v2.pdf
- [V] Filament: 256^2 cube, 9 mips, `lod = 8 * perceptualRoughness`; DFG read at `(NoV, perceptualRoughness)`; `Lr = (f0 * dfg.x + f90 * dfg.y) * LD`. https://google.github.io/filament/Filament.md.html
- [V] Frostbite stores roughness in mips with an "exponent-2" mapping (formula lost in extraction); 256^2 is the least that keeps mirrors good. https://seblagarde.files.wordpress.com/2015/07/course_notes_moving_frostbite_to_pbr_v32.pdf
- [S] Karis 2014, Epic's mobile post (403 here): `c0 = (-1, -0.0275, -0.572, 0.022)`, `c1 = (1, 0.0425, 1.04, -0.04)`, `r = rough * c0 + c1`, `a004 = min(r.x * r.x, exp2(-9.28 * NoV)) * r.x + r.y`, `AB = (-1.04, 1.04) * a004 + r.zw`, result `F0 * AB.x + AB.y`. [V] Bevy's MIT file has the same constants with `perceptual_roughness`: https://raw.githubusercontent.com/bevyengine/bevy/v0.8.0/crates/bevy_pbr/src/render/pbr_lighting.wgsl . [calc] At roughness 1, `NoV` 1 it gives `AB = (0.4524, -0.0024)`, as the post says.
- [V] Specular occlusion (Frostbite notes Listing 26; Filament repeats it): `saturate(pow(NoV + ao, exp2(-16 r - 1)) - 1 + ao)`. Its `r` is the GGX one, `perceptualRoughness^2`: the notes feed `sqrt(roughness)` to the diffuse's linear roughness, and Filament passes `roughness = perceptual^2`. Rough surfaces return `ao`.
- [V] Horizon fade is Filament's (after Russell 2015), not Frostbite's: `h = min(1 + dot(r, n), 1); spec *= h * h`.

**For us**
- Perceptual roughness for the LD mip and the DFG; alpha only inside `exp2(-16 r - 1)`.
- `lod = 7 * perceptualRoughness` on our 8-mip chain (Filament's linear form). Our table has no `n = v = r` convolution, so expect a little too little blur at grazing angles. Revisit if a golden shows it.

## 3. SH irradiance (Ramamoorthi and Hanrahan 2001)

**Findings** (all [V], https://cseweb.ucsd.edu/~ravir/papers/envmap/envmap.pdf)
- `A_l` = 3.141593, 2.094395, 0.785398 (pi, 2pi/3, pi/4).
- `Y00 = 0.282095`; `Y1m = 0.488603 (y, z, x)`; `Y2m = 1.092548 (xy, yz, xz)`; `Y20 = 0.315392 (3z^2 - 1)`; `Y22 = 0.546274 (x^2 - y^2)`.
- `E(n) = n^T M n`, `n = (x, y, z, 1)`, one 4 x 4 `M` per colour. `c1 = 0.429043`, `c2 = 0.511664`, `c3 = 0.743125`, `c4 = 0.886227`, `c5 = 0.247708`. `M` has `c1 L22`, `-c1 L22`, `c3 L20` on the 3 x 3 diagonal, `c2 L1m` in the last column, and `c4 L00 - c5 L20` in the corner.
- Error: worst case 9% per pixel for the l = 2 truncation; under 3% on average for any physical lighting; on the paper's natural maps under 1% on average and 5% at most. `E` is irradiance; Lambert radiance is `albedo * E / pi`.

**For us**
- Fold `1/pi` and the `c` into the nine coefficients at projection. `SkyIrradianceReference` bounds: 3% mean and 9% maximum are the guaranteed ones for a peaky dawn sky; use 1% / 5% only if dawn passes with margin. Uniform and hemisphere skies stay exact.

## 4. GTAO and XeGTAO

**Findings**
- [V] Multi-bounce (Jimenez et al. 2016, Eq. 10; https://iryoku.com/downloads/Practical-Realtime-Strategies-for-Accurate-Indirect-Occlusion.pdf): `G = a A^3 - b A^2 + c A`, `a = 2.0404 rho - 0.3324`, `b = 4.7951 rho - 0.6417`, `c = 2.7552 rho + 0.6903`. The old note's `b = -4.7951 rho + 0.6417` in `((a A + b) A + c) A` is the same. Fitted to three bounces at albedos 0.1-0.9. The `max(A, G)` guard is not printed: ours [A].
- [V] The paper: 0.5 ms on a PS4 at 1080p, half resolution, one direction per pixel, 4 x 4 bilateral reconstruction, 6 rotations over time. Bent normals give the visibility cone; GTSO is a 32^4 BC4 table (32^3 with `n = b`).
- [V] XeGTAO: MIT, Intel 2016-2021, v1.02, "no longer be maintained". https://github.com/GameTechDev/XeGTAO . `vaGTAO.hlsl` calls `XeGTAO_MainPass(pix, sliceCount, stepsPerSlice, ...)`:

| Preset | slices | steps per side | samples |
| --- | --- | --- | --- |
| Low | 1 | 2 | 4 |
| Medium | 2 | 2 | 8 |
| High (default) | 3 | 3 | 18 |
| Ultra | 9 | 3 | 54 |

- [V] Defaults (`XeGTAO.h`): radius 0.5, `RadiusMultiplier 1.457`, `FalloffRange 0.615`, `SampleDistributionPower 2.0`, `ThinOccluderCompensation 0.0`, `FinalValuePower 2.2`, `DepthMIPSamplingOffset 3.30` (README says 3.15; code wins). Visibility is stored divided by 1.5 and floored at 0.03.
- [V] Depth prefilter: 5 MIPs (hard-coded) of view-space depth, R16_FLOAT; MIP = `max(0, log2(offsetLength) - DepthMIPSamplingOffset)`.
- [V] Denoise: 1 pass by default (up to 3), a 5 x 5 edge-weighted filter, `DenoiseBlurBeta 1.2` on the last pass and `/5` before it. Temporal accumulation is left to TAA (noise index `frame % 64`).
- [V] Bent normals (compile flag): one `uint` per pixel in an R32_UINT texture holding R8G8B8A8_UNORM, `rgb = bentNormal * 0.5 + 0.5` in view space, `a = visibility`; else one byte. About 25% dearer.
- [V] Normals from depth fail with 16-bit depth, so pass normals. Half resolution is only suggested ("half by half", bilateral upsample); not built in.
- [V] High 0.56 ms at 1080p (RTX 2060), 1.4 ms at 4K (RTX 3070); Medium about 2/3 of High, Low 2/3 of Medium.
- [V] MIT: keep the notice (Copyright (C) 2016-2021 Intel Corporation) in the third-party notices if we port code.

**For us**
- Medium at half resolution, one denoise pass, bent normals on, our G-buffer normals, 5 depth MIPs; Low is the fallback. Cost about 0.09 ms at 1080p [calc], unmeasured.
- Radius 0.5 m is small scale; the canopy heightfield covers the large scale.

## 5. Night light and the meter

**Findings**
- [V] Kyba, Mohar and Posch 2017, A&G 58(1): a supermoon at 55.5 degrees gave 0.26 lux (horizontal, photopic); about 0.32 at the zenith; 0.3 is the extreme (perigee, zenith, clear); typical temperate summer 0.05-0.1 lux. Airglow, stars and Milky Way are in the "millilux range"; a zenith glow of 0.265 mcd/m^2 is about 0.001 lux (`E = pi L`, within a factor of 2). https://gfzpublic.gfz.de/rest/items/item_2022891_4/component/file_2029888/content?download=true
- [S] Hanel et al. 2018: about 0.001 lux moonless, 0.3 lux full Moon (search summary); Wikipedia: 2 mlux with airglow, 0.2 without.
- [V] Epic's Sky Atmosphere page: the second light 0.26 lux, no multi-scattering for it, ground albedo 0.4, lower hemisphere black without terrain. https://dev.epicgames.com/documentation/en-us/unreal-engine/sky-atmosphere-component-in-unreal-engine
- [V] Epic's auto-exposure docs print ranges, not defaults: Low Percent 70-80, High Percent 80-95. [S] A search summary of the 4.26 page gives the old range as 80 and 98.3 with compensation `log2(1/0.18) = 2.47`; the page returned 403. https://dev.epicgames.com/documentation/en-us/unreal-engine/auto-exposure-in-unreal-engine

**For us**
- 0.31 lux is the extreme, not typical; say so in [sky-objects.md](sky-objects.md). Keep a floor of 0.002 lux with airglow.
- Do not cite 80 / 98.3 as Epic's defaults.

## Choices this confirms or changes

- **Sky-View projection (changes):** the sample's mapping (192 x 108, squared `v` about the dipped horizon, squared half-azimuth `u`), true solid-angle weights, mirrored azimuth, no below-horizon texels.
- **SH (confirms):** `c1..c5 = 0.429043, 0.511664, 0.743125, 0.886227, 0.247708`; `Y` = 0.282095, 0.488603, 1.092548, 0.315392, 0.546274; `A` = pi, 2pi/3, pi/4. Test bounds 3% mean / 9% max guaranteed (loosens 5%).
- **Specular (changes):** `lod = 7 * perceptualRoughness`; EnvBRDFApprox as above; occlusion `saturate(pow(NoV + ao, exp2(-16 a - 1)) - 1 + ao)` with `a = perceptual^2`; horizon `min(1 + dot(r, n), 1)^2`.
- **Multi-bounce (confirms, [M] to [V]):** `a = 2.0404 rho - 0.3324`, `b = 4.7951 rho - 0.6417` (subtracted), `c = 2.7552 rho + 0.6903`.
- **GTAO (confirms):** Low 1 x 2, Medium 2 x 2 (8 samples), High 3 x 3 (18), Ultra 9 x 3; defaults 0.5 / 1.457 / 0.615 / 2.0 / 0.0 / 2.2 / 3.30. "Medium is two-thirds" is cost, not samples.
- **Moon and floor (confirms):** 0.31 lux extreme, typical 0.05-0.1, floor 0.002 lux.
- **Meter (unchanged):** high 95, low 75 to 60; Epic's 80 / 98.3 stay unverified.

## As built (slice 21)

Where the build departs from the notes above ([sky-ambient.md](../design/sky-ambient.md) gives the reasons):
- The projection reads 2,048 Fibonacci directions over the upper hemisphere instead of weighting texels: equal solid angles by construction. The reference is `SkyIrradiance`, not `SkyIrradianceReference`; dawn measured 1.4% mean and 6.2% maximum, so the bounds stay 3% / 9%.
- The split sum reads slice 14's DFG table, not EnvBRDFApprox.
- GTAO takes normals from depth (a forward renderer has no G-buffer) and 4 depth MIPs at half resolution.
- Meter: low percentile 60, high 95.
