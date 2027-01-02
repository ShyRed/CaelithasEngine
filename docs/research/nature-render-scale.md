# Nature N2c: Render Scale, TAAU and the upscaler seam

Date: 2026-12-18. Part of the [nature foundation index](index-nature-foundation.md). Extends [nature-taa.md](nature-taa.md) (jitter, clipping, history), which is not repeated here.

Tags: [V] read at the cited source this session, [S] a secondary source, [M] memory, unverified, [calc] our arithmetic, [A] our assessment. Pages read through a summarising fetch count as [V] for what the summary states. Unreal's TAAU shader is not public, so its kernel is [M].

## 1. FSR 3.1's input contract

Sources: FSR 2's `ffx_fsr2.h` (https://github.com/GPUOpen-Effects/FidelityFX-FSR2), FSR 3.1's `ffx_upscale.h` (https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK) and its manual (https://gpuopen.com/manuals/fidelityfx_sdk2/techniques/super-resolution-upscaler).

- [V] The dispatch (`FfxFsr2DispatchDescription`, FSR 3.1's `ffxDispatchDescUpscale`) takes: colour at render size, jittered, linear; depth; motion vectors; an optional 1 × 1 exposure; an optional reactive and transparency-and-composition mask; the output at display size; `jitterOffset`, `motionVectorScale`, `renderSize`, `upscaleSize`; `enableSharpening` and `sharpness` (0 to 1); `frameTimeDelta` in ms; `preExposure`; `reset`; `cameraNear`, `cameraFar`, `cameraFovAngleVertical` (radians); `viewSpaceToMetersFactor`.
- [V] Creation flags declare HDR colour, display-size motion, jittered motion, `DEPTH_INVERTED`, `DEPTH_INFINITE` and auto-exposure; creation takes the largest render and display sizes.
- [V] Motion is in pixels after `pixelMV = mv · motionVectorScale`, from the pixel's place in this Frame to the same surface in the last, at render size, unjittered unless flagged. Every opaque, cut-out and blended surface should write it.
- [V] Jitter: Halton (2, 3) over `ceil(8 n²)` phases for an n-times upscale (presets 18, 23, 32, 72), in pixels of the render target, never (0, 0). The projection moves `+2 jx / W`, `−2 jy / H` (y up). The sign passed in `jitterOffset` differs between samples [S], so an integration checks it on a still scene.
- [V] Mip bias: `log2(render / display) − 1`, so −1.585 at 1.5×. DLSS recommends the same less an epsilon (https://github.com/NVIDIA/DLSS, programming guide). XeSS (Intel's developer guide) and Godot's FSR 2 path use `log2(render / display)` alone.
- [V] Reactive mask: R8, 0 to 1, about 0.9 at most, for surfaces without motion of their own. The T&C mask removes FSR's lock on reflections and animated textures. Both are optional.
- [A] Common to FSR, DLSS and XeSS: linear jittered colour at render size; unjittered pixel motion from this Frame to the last; jitter in render pixels; declared depth conventions; explicit pre-exposure; a reset flag; an optional reactive mask. That is the seam.

## 2. Reconstruction at 50 to 67%

- [V] FSR 2's upsample takes a 3 × 3 block of render pixels per output pixel through a Lanczos-2 kernel at jitter-corrected offsets, returns the weighted colour and the weight sum, and the accumulation blends by `w / (accumulated + w)` (FSR 2's `ffx_fsr2_upsample.h` and `ffx_fsr2_accumulate.h`).
- [V] Filament's TAA (https://github.com/google/filament, `taa.mat`) does the same: 3 × 3 texels, Lanczos-2 offsets times the upscale ratio, `confidence = Σw` multiplying the blend factor, and a trig-free Lanczos-2 polynomial.
- [V] The box FSR 2 clips its history to is weighted too, so that it changes from output pixel to output pixel: each of the 3 × 3 counts in the mean and the deviation by `exp(b d²)`, d its distance from the output pixel in render texels, b from −2 at rest to −3 at 50 pixels a Frame. The box is then cut to the 3 × 3's min and max, which aren't weighted (`ffx_fsr2_upsample.h`, `ffx_fsr2_common.h` and `ffx_fsr2_accumulate.h` at 1680d1ed, https://github.com/GPUOpen-Effects/FidelityFX-FSR2; read on 2027-01-01).
- [V] Call of Duty's upsampler (Jimenez, https://www.activision.com/cdn/research/Dynamic_Temporal_Antialiasing_and_Upsampling_in_Call_of_Duty_v4.pdf) is SMAA T2x with a virtual 2× image, for exact 2×; not a template for 1.5×.
- [M] Unreal's TAAU weights a 3 × 3 by a Gaussian-like kernel and scales the current weight by the sum.
- [calc] At 67% a render pixel is 1.5 output pixels, so each output pixel's box holds `1 / 1.5² = 0.44` samples a Frame. Over FSR's 18 phases that is about 8, as 100% gets from 8 phases. [V] DLSS's table gives 24 at 1.724×.
- [A] At a non-integer ratio each output pixel sees a different, unstratified subset of the phases, so its converged estimate differs from the 100% one by a fixed pattern that more Frames do not remove. Measured below: the still error at 67% stays put from 48 to 96 Frames.

## 3. Softness in motion

- [V] Jimenez: resampling the history every moving Frame diffuses it, and blurs. Epic's TSR keeps a 200% history against it, at about 4 times the history update's cost, and clamps the sample count under velocity: `r.TSR.Velocity.WeightClampingSampleCount`, 4 by default, 2 for sharper motion (https://dev.epicgames.com/documentation/unreal-engine/temporal-super-resolution-in-unreal-engine).
- [V] RCAS (FSR 1, `ffx_fsr1.h`, https://github.com/GPUOpen-Effects/FidelityFX-FSR) sharpens from a 5-tap cross. Per channel, `hitMin = min(mn4, e) / (4 mx4)` and `hitMax = (1 − max(mx4, e)) / (4 mn4 − 4)`. `lobe = max(−0.1875, min(max3(max(−hitMin, hitMax)), 0)) · sharp`, and the result is `(lobe (b + d + f + h) + e) / (4 lobe + 1)`. An optional denoise halves the lobe where the centre is far from its cross's mean against the cross's range. It assumes values in [0, 1]. FSR 2 and 3.1 run it after the upscale.
- [V] RCAS uses full-precision reciprocals for the limits and an approximate reciprocal for the noise and the normalisation; no `sqrt`.
- [A] By gain for cost: a velocity sample clamp (free), the weight-sum reconstruction (needed for upscaling anyway), RCAS (one cheap pass), then a 200% history (expensive, later).

## 4. What N2c builds

- [A] **Render Scale:** `RenderingSettings.RenderScale`, 1 by default, clamped to 0.5 to 1, while TAA is on. The Scene Target, depth and the thin G-buffer are `TargetSize.Scaled`; GTAO, the Hi-Z pyramid and the canopy follow them. A new **Post Target** at the output's size is what TAA resolves into and what exposure, Glare, bloom, local exposure and the final pass read. Without TAA a copy fills it.
- [A] **Jitter:** at least FSR's `ceil(8 r²)` phases for the ratio of widths, rounded up to whole periods of the cut-out and fade offsets' 8: 8, 24 and 32 at 100, 67 and 50%. With 18, two offsets would come three times a cycle and the rest twice. The measurements below ran with 18.
- [A] **Reconstruction:** at 100% the pixel's own texel alone, at a weight of 1, bit-identical to N2a. While upscaling, the 3 × 3 render texels around the nearest sample, each weighted by its distance from the pixel's centre in output pixels: 1 inside the pixel's box (Chebyshev 0.5), falling to 0 at 0.75. The Frame counts as the weight sum, up to one sample, as in FSR 2 and Filament. The box with a shoulder was kept over Lanczos: it converges to the box filter that 100% converges to, and needs no negative lobes before clipping.
- [A] **Mip bias:** texture gradients scaled by `render / output`, a bias of `log2(render / output)` as XeSS; the upscaler adds its own offset (FSR −1).
- [A] **Motion:** a pixel moving a pixel a Frame averages at most 8 samples, against 16 when still.
- [A] **Sharpening:** RCAS with the denoise, in Karis's max-channel tonemapped space, so every channel stays in [0, 1). It reads the history the resolve just wrote and writes the Post Target, so it never feeds back. Its strength is 0.25 at 100%, rising to 0.5 at 67% and below. Only add, multiply, divide, min and max, compiled precise.
- [A] **Seam:** `IUpscaler` takes FSR's dispatch per View (areas, jitter, motion scale, pre-exposure, frame time, near, field of view, reset, sharpness) and the colour, depth, motion and output targets. TAA's resolve is the default adapter; a test fake is the second.

## 5. Measured

`TemporalAaTests`' backlit tree at 192 × 192 on the RTX 5090. Mean error is in the `c / (1 + luma)` space against a 32-phase supersampled reference at 100%. Detail is the mean absolute neighbour difference over the reference's. 48 Frames from a cut; turning yaws 0.4 px a Frame.

| Scale | RCAS | Still error | Still detail | Turning error | Turning detail |
| --- | --- | --- | --- | --- | --- |
| 100% | 0 | 0.0064 | 1.00 | 0.0132 | 0.89 |
| 100% | 0.25 | 0.0069 | 1.03 | 0.0133 | 0.92 |
| 67% | 0 | 0.0125 | 0.93 | 0.0168 | 0.86 |
| 67% | 0.5 | 0.0133 | 1.00 | 0.0168 | 0.91 |
| 50% | 0 | 0.0165 | 0.94 | 0.0209 | 0.87 |
| 50% | 0.5 | 0.0174 | 1.01 | 0.0211 | 0.93 |

- One 100% Frame: error 0.0218, detail 1.30.
- **Velocity cap:** 16 to 8 samples moved the 100% turning error from 0.0142 to 0.0139 and detail from 0.856 to 0.864; 4 samples to 0.0137 and 0.870. 8 was taken, to keep a moving history averaging more phases against shimmer.
- **Kernel reach:** a nearest-sample-only resolve with a 1-pixel shoulder gave 0.0127 still at 67% at detail 0.91. The 3 × 3 gather at reach 0.75 gave 0.0125 at 0.93; a reach of 0.6 gave 0.98 detail at 0.0129, with more turning error (0.0175).
- **The clip box at 67%** (2027-01-01, a model of the resolve in one brightness, 24 phases): a soft shadow edge over running ground jumps from column to column by 0.19, 0.34 and 0.41 px at 1, 5 and 28 px a Frame with one box for all pixels of a sample, 0.02 at most at 100%. Weighted by `(1 − d² / r²)²`: 0.09, 0.08 and 0.21 at a reach r of 2 render texels, 0.05, 0.05 and 0.17 at 1.7, and by FSR 2's `exp(−2 d²)` 0.06, 0.06 and 0.16. A still twig of a pixel flickers by 0.155 of 255 today, 0.159 at 2, 0.180 at 1.7 and 0.200 by FSR 2's. So [temporal-aa.md](../design/temporal-aa.md) takes 2.
- **Jitter sign:** reversed, the 67% still error rose from 0.0139 to 0.0249, which confirms the convention.
- [A] RCAS buys detail at a small cost in error; at 0.5 it brings 67% and 50% to 100%'s still detail. The stops decide the strength by eye.
