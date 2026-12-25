# Auto exposure research (CaelithasEngine) - 2026-12

Date: 2026-12-13. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: slice 19 auto exposure on the pre-exposed FP16 Scene Target: GPU log-luminance histogram, CPU metering and adaptation, EV clamps, fixed EV. Units and `Exposure.Scale` are in [sky-rendering.md](sky-rendering.md). Scotopic tint, local exposure and bloom are out of scope.

## 1. Unreal Engine eye adaptation

**Findings**
- [V] Default mode is a histogram of log luminance with 64 bins. A Basic mode averages by downsampling. Manual mode uses camera ISO, shutter and aperture. https://dev.epicgames.com/documentation/en-us/unreal-engine/auto-exposure-in-unreal-engine
- [V] Low Percent and High Percent pick the metered band of the histogram. Epic suggests starting at 70-80 (low) and 80-95 (high). The page lists no defaults. Same URL.
- [V] Min/Max EV100 clamp the result. If they are equal, auto exposure is off. No defaults listed. Same URL (4.27 page: https://dev.epicgames.com/documentation/en-us/unreal-engine/auto-exposure-eye-adaptation?application_version=4.27 via search snippet, [S]).
- [V] Speed Up (dark to bright) and Speed Down (bright to dark) are in f-stops per second. Speed Up should be the larger. No defaults listed. Same URL. [M] engine defaults are 3.0 for both; re-verify.
- [V] Movement is linear far from the target and exponential within 1.5 f-stops (`r.EyeAdaptation.ExponentialTransitionDistance`). Same URL.
- [V] Exposure compensation is in stops: +1 is twice as bright. The page names no calibration constant. [S] The 4.27 page says the default compensation became 1.0.
- Not found: readback latency. Epic's source is not public, so we cite none.

**For us**
- [A] Copy the shape: histogram, percentile band, EV clamps, speeds in EV per second, linear then exponential.
- [A] Epic's "bright-biased band" (80-95) is a look choice, and our dawn needs it: until the sky lights the ground, a band centred on the mean meters the black ground and clips the sky. "Choices this drives" below records the band we chose.

## 2. AMD FidelityFX SPD

**Findings**
- [V] SPD makes up to 12 mips (source up to 4096x4096) in one compute dispatch. The last active group does the final four levels. The 2x2 reduction is user-defined. https://gpuopen.com/fidelityfx-spd/
- [V] MIT licence, copyright AMD 2020. HLSL and GLSL. https://github.com/GPUOpen-Effects/FidelityFX-SPD
- [V] Neither page mentions luminance or auto exposure. A mean-of-log-luminance reduction is possible via the custom reduction function [A]. I found no first-party "luminance pyramid" page, so that name is unverified.
- [V] No timings are published on these pages.

**For us**
- [A] A mip mean gives only the average. It cannot trim percentiles, so a sun disc pulls the mean up. The histogram can ignore the top. Keep SPD as a fallback, not the plan.

## 3. Histogram in compute

**Findings**
- [V] MiniEngine (MIT) uses 256 bins over log2 luminance 2^-12 to 2^4. Each 16x16 group zeroes a shared array, adds with shared atomics, then merges into a global buffer with global atomics. https://github.com/microsoft/DirectX-Graphics-Samples/blob/master/MiniEngine/Core/Shaders/GenerateHistogramCS.hlsl
- [V] Its adapt shader skips bin 0 (black pixels), takes the count-weighted bin mean, converts to a luminance, sets target exposure = key / log-average, and blends `lerp(prev, target, rate)`, then clamps. No percentile trim. https://github.com/microsoft/DirectX-Graphics-Samples/blob/master/MiniEngine/Core/Shaders/AdaptExposureCS.hlsl
- [V] Defaults: key 0.08, rate 0.05 per dispatch, exposure clamp 1/64 to 64, initial log range -12 to 4. https://github.com/microsoft/DirectX-Graphics-Samples/blob/master/MiniEngine/Core/PostEffects.cpp
- [V] Its blend uses no delta time, so speed depends on frame rate [A]. It also re-centres the log range when the mean drifts.
- [V] Filament: `EV100 = log2(L * 100 / 12.5)`, so `L = 2^(EV100 - 3)`. With S = 100 and q = 0.65, `L_max = 1.2 * 2^EV100`, and the shader factor is `1 / (1.2 * 2^EV100)`. Compensation is `EV' = EV - EC`. Smoothing is `L = L + (L_new - L)(1 - e^(-dt tau))`. https://google.github.io/filament/Filament.md.html
- [V] Godot clamps auto exposure with min -8 and max 10 (EV100 defaults). https://docs.godotengine.org/en/stable/classes/class_cameraattributesphysical.html
- [M] Lagarde and de Rousiers 2014, "Moving Frostbite to PBR": same K = 12.5 and S = 100 saturation form. Not fetched.

**For us**
- [calc] Metering a mean pre-exposed value of `m` against grey: we want `m * 2^dEV = 0.18`. At the Filament `K` the metered mean lands at `1/(1.2*8) = 0.104`, so a default compensation of `log2(0.18/0.104) = +0.79` EV puts mean grey at 0.18.
- [A] 256 bins is more than needed. 128 bins over 20 stops is 0.16 EV per bin.
- [A] Our histogram counts pre-exposed values, so the CPU must add back that Frame's `log2(Scale)` before metering.

## 4. Human adaptation

**Findings**
- [V] Scotopic vision is below about 0.03 cd/m2; cones dominate above. The dark-adaptation curve has a cone branch, then a rod-cone break at about 5-8 min, and levels off after about 40 min near 1e-5 cd/m2. https://www.webvision.pitt.edu/book/part-viii-psychophysics-of-vision/light-and-dark-adaptation/ . The page gives no mesopic bounds and no light-adaptation time.
- [M] Mesopic is roughly 0.001 to 3 cd/m2; light adaptation takes seconds. Re-verify.
- [S] Pattanaik et al. 2000 (SIGGRAPH): fast neural filter `F = 1 - e^(-T/t0)` with t0 = 150 ms (rods) and 80 ms (cones); slow pigment regeneration tau about 400 s (rods) and 110 s (cones). Seen through a search summary; the PDF text was unreadable here. http://www.cs.ucf.edu/~sumant/publications/sig00.pdf
- [S] Krawczyk, Myszkowski, Seidel 2005 (SCCG): adaptation tau = 0.4 s for rods and 0.1 s for cones; adaptation to dark is not simulated because it takes tens of minutes. Search summary only (PDF returned 403). https://resources.mpi-inf.mpg.de/hdr/peffects/krawczyk05sccg.pdf
- [M] Durand and Dorsey 2000 and Ferwerda et al. 1996 (scotopic colour and acuity loss): not fetched.

**For us**
- [A] The asymmetry is real: getting brighter takes about a second or less, getting darker takes minutes. Games compress the dark side to seconds.

## 5. Metering, clamps, typical EV

**Findings**
- [V] EV100: full sun 15-16, twilight 9-14, moonlight -6 to -2 (full Moon above 40 deg -3 to -2), starlight -11 to -9. Sunny 16 gives 15. https://en.wikipedia.org/wiki/Exposure_value [S] (secondary source).
- [calc] Grey surface under 128 klx: `L = 128000*0.18/pi = 7300 cd/m2`, `EV100 = log2(L)+3 = 15.8`. Under the 0.31 lx full Moon: `L = 0.0178`, EV100 = -2.8. Starlight at about 0.002 lx: EV100 about -10.
- [A] Without a clamp, a night scene would be metered up to look like day. The clamp keeps nights dark and limits pumping.
- [A] Bright objects cover few pixels. A high percentile of 95 ignores a sun disc. A stray star splat is also ignored.

## Choices this drives

What slice 19 built ([exposure.md](../design/exposure.md)), and where it departs from the recommendations above:

- **Histogram:** 128 bins over log2 of the pre-exposed value, -14 to +6, bin 0 black and skipped, shared atomics then one merge per group, as MiniEngine. Departure [A]: each pixel splits its weight between the two nearest bin centres. With hard bins and a narrow percentile band, a scene of a few flat colours made the exposure hunt between two bins in our light-step test.
- **Cost:** one pixel of each 2 x 2 (Unreal meters a downsampled scene), counted in device memory and copied to a host buffer. [calc] Global atomics straight into host-visible memory measured 0.16 ms at 1440p on an RTX 5090; the copy brings it to 0.013 ms.
- **Latency:** read two Frames late, so a histogram exposes the third Frame after it. The CPU meters with the EV that Frame used.
- **Percentiles:** 75 and 95, inside Epic's suggested 70-80 and 80-95. [A] A band starting lower, nearer the mean, would meter the black ground at dawn and clip the sky. Revisit the low end when sky ambient lights the ground. Since #248: 10 and 90, with the sky counted a tenth ([nature-exposure-metering.md](nature-exposure-metering.md#6-what-was-built)).
- **Metering:** `EV100 = frameEv + meanLog2 - log2 0.18 - compensation`, which is Filament's K = 12.5 meter moved by the +0.79 EV computed above.
- **Adaptation:** the closed form of `d' = -s min(1, d / 1.5)`: linear at `s`, then exponential with time constant `1.5 / s`. Frame-rate independent by construction. Light 3 EV/s, dark 1 EV/s.
- **Clamps:** -6 to 17 by default, a stop past full sun; the dawn scene uses -4 to 15, so night stays at the night golden's EV.
- **Out of scope:** scotopic tint and desaturation, local exposure, bloom, the slow pigment terms, an exposure per View.
