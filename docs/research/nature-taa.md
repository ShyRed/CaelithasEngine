# Nature N2a: TAA jitter, history and the resolve

Date: 2026-12-17. Part of the [nature foundation index](index-nature-foundation.md). Extends [visual-foundation-rendering.md](visual-foundation-rendering.md) (TAA) and [nature-motion-vectors.md](nature-motion-vectors.md) (the motion target); neither is repeated here.

Tags: [V] read at the cited source this session, [S] a secondary source, [M] memory, unverified, [calc] our arithmetic, [A] our assessment. Unreal's shader source was not reachable, so Unreal claims are [S] or [V] on Karis's slides only.

## 1. Jitter

- [V] Karis's slides: jitter by adding to the projection, `ProjMatrix[2][0] += (SampleX * 2.0f - 1.0f) / ViewRect.Width()`. "Halton (2,3) worked well enough"; the slide draws 8 points (https://de45xmedrsdbp.cloudfront.net/Resources/files/TemporalAA_small-59732822.pdf).
- [calc] That moves the image by 1/Width in NDC (2 units wide), so samples in [0,1) become offsets in [-0.5, 0.5) pixels.
- [V] Bevy: an 8-entry table commented `// Halton sequence (2, 3) - 0.5`, indexed by `frame_count % len` (https://github.com/bevyengine/bevy/blob/main/crates/bevy_anti_alias/src/taa/mod.rs). [V] Godot: `get_halton_value` returns `r * 2 - 1` over a phase-count table in bases 2 and 3, divided by viewport size (https://github.com/godotengine/godot/blob/master/servers/rendering/renderer_scene_cull.cpp); its TAA PR says 16 samples (https://github.com/godotengine/godot/pull/61319).
- [S] Unreal defaults to `r.TemporalAASamples` 8 and current weight 0.04; users report 8 samples vibrate on thin geometry and masked foliage (https://forums.unrealengine.com/t/sharp-temporal-aa/82900).
- [V] FSR 2: Halton[2,3], length `ceil(8 n^2)` for an n-times upscale (8 at 100%), and a jitter must never be a null vector (https://github.com/GPUOpen-Effects/FidelityFX-FSR2).
- [V] Motion vectors carry no jitter in Karis, Bevy and FSR 2; Godot subtracts each frame's own jitter. See [nature-motion-vectors.md](nature-motion-vectors.md) section 1.

## 2. History and the resolve

- [V] Neighbourhood: 3x3 in Godot, Bevy and Playdead's `MINMAX_3X3`; Playdead also has a plus-shaped 5-tap blend (https://github.com/playdeadgames/temporal). [A] Take 3x3.
- [V] Variance clipping, Salvi (GDC 2016): moments of the current 3x3, box of mean ± gamma·sigma, "gamma = 1 for good results"; larger gamma is more stable with more ghosting; optionally intersect with the min/max box (https://developer.download.nvidia.com/gameworks/events/GDC2016/msalvi_temporal_supersampling.pdf). Thin features between samples shrink the variance, clip all history and flicker; the cure is less aliased input.
- [V] Bevy uses mean ± 1 sigma and clips towards the centre sample; Godot scales sigma by about 1.0 at 1080p, shrinks the box to 0 as velocity grows, and clips towards the min/max-clamped mean (https://github.com/godotengine/godot/blob/master/servers/rendering/renderer_rd/shaders/effects/taa_resolve.glsl).
- [V] Karis: clip instead of clamp ("Colors don't collect in box corners like clamping does"), in YCoCg because "luma has high local contrast, chroma typically doesn't".
- [V] Anti-flicker, Karis: a clamp is an impulse that makes a saw-tooth; his fix lowers the blend factor "when history is near clamping". Playdead and Godot weight feedback by a squared unbiased luminance difference.
- [V] History filter: Bevy reads history with a 5-tap Catmull-Rom, Godot a 9-tap. [S] The 5-tap form is Jimenez's "Filmic SMAA"; bilinear history blurs every moving frame (https://www.activision.com/cdn/research/Dynamic_Temporal_Antialiasing_and_Upsampling_in_Call_of_Duty_v4.pdf, via search only).
- [V] Blend: Salvi "typically 10% current"; Bevy 0.1 with a floor of 0.015 and a per-pixel confidence ramp (https://github.com/bevyengine/bevy/pull/7291); Godot 1/16 plus edge and disocclusion terms; [S] Unreal 0.04.
- [V] Tonemapped accumulation, Karis: average in a tonemapped space and invert; the better form weights by luma, `w = 1/(1 + L)`, keeping chroma, with inverse `1/(1 - L)`. Bevy and Godot use Reinhard. [V] History format is the view target's format, so RGBA16F.

## 3. Disocclusion and off-screen history

- [V] Karis lists "Depth compare?" and "Velocity weighting?" as ghosting tries, each with a defect ("All samples don't share same depth"), and picks neighbourhood clamping.
- [V] Front-most velocity: Karis "Dilate velocity, take front most velocity" because an anti-aliased edge does not move with its object; Playdead `USE_DILATION` and Godot take the nearest texel of the 3x3; Bevy uses 5 taps.
- [V] Godot's motion term: `length(prev_velocity_texels - velocity_texels) - 2.5`, scaled by 0.01, added to the blend factor, using a stored previous velocity buffer. Bevy's PR adds a depth-based disocclusion test.
- [V] Off-screen history: Godot and Bevy push the blend to 1.0. [A] Same choice.

**Thin features under jitter** (added 2026-12-23, #320): a silhouette some phases miss looks like a disocclusion to a depth test.

- [V] FSR 2 locks them: a 3x3 luminance ridge test makes a lock that decays over about one jitter cycle, and a locked pixel's history is blended between clamped and unclamped (https://github.com/GPUOpen-Effects/FidelityFX-FSR2, `ffx_fsr2_lock.h`, `ffx_fsr2_accumulate.h`).
- [V] Unreal's TSR describes the same fault, sub-pixel geometry flipping between foreground and background as the jitter shifts, and relaxes its clamp there; it names changing light and ghosting as the limits (https://dev.epicgames.com/documentation/en-us/unreal-engine/thin-geometry-detection-with-temporal-super-resolution).
- [V] Godot has no depth test and decides disocclusion by the change in motion alone (`taa_resolve.glsl`, above).
- [A] Keep the depth test and add Godot's question to it: did the surface that is gone move against what shows now? It needs no lock, no stored flag and no extra texel.

## 4. Resets

- [V] Bevy: a `reset` flag skips the history block, writes the current colour to history and sets confidence to maximum. Godot: a newly allocated history texture copies the current colour in. FSR 2: `reset = true` on a discontinuous camera.
- [A] A reset outputs the current colour and restarts confidence at 1.

## 5. Reactive mask

- [V] FSR 2: a reactive mask in [0, 1] lowers reliance on history, for particles and alpha-blended objects that write neither depth nor motion; a transparency mask removes the history lock (https://github.com/GPUOpen-Effects/FidelityFX-FSR2).
- [V] Karis: the "Responsive AA" flag gives minimal feedback for small particles, yet needs "greater than 0 feedback to prevent visible jittering".
- [A] Dithered fades must not be reactive: N2b's temporal threshold relies on history to average them. Outlines drawn before TAA are reactive.

## 6. Sharpening

- [V] Karis names reprojection diffusion, not the filter, as the blur's cause; Godot's resolve, Playdead's shader and Bevy's TAA contain no sharpening. [S] Unreal has `r.TemporalAASharpness`, set 0 in a community config (forum thread above). [V] FSR 2 ends in RCAS.
- [A] A Catmull-Rom history read already has a negative lobe and 100% scale needs no upscale undone, so N2a ships no sharpen pass.

## 7. NaN and FP16

- [V] Godot ends with `clamp(color, FLT_MIN, FLT_MAX)`; Bevy only guards `sqrt(max(variance, 0))`; neither rejects NaN explicitly.
- [M] Binary16 tops out at 65504, and one NaN in history spreads through the 3x3 moments into every neighbour for ever.
- [calc] With `c' = c/(1 + L)`, the worst case is pure blue, `B/(1 + 0.0722 B)` → 13.85, so stored channels stay under 14; the inverse `c'/(1 - L')` blows up as `L'` nears 1 and needs a clamp.

## 8. Cost

- [S] Pull-request numbers, not controlled benchmarks (https://github.com/SugalAbubaker/nepheline/pull/48): RTX 3060 Ti at 4K, full TAA 0.79 ms, 5-tap Catmull-Rom history about 0.10 ms; RTX 4070 at 720p 0.04 to 0.05 ms; Radeon 780M at 1080p with 9-tap history 1.82 ms. Magnitudes only.
- [calc] 1080p RGBA16F is 16.6 MB per surface; about 83 MB of traffic per resolve, 66 MB with a shared output. At a 5090's 1.79 TB/s [M] that is 46 µs; a laptop RTX 3070 at 448 GB/s [M] needs 185 µs for the bytes alone.

## 9. Determinism on lavapipe

- [V] llvmpipe generates code with LLVM at run time for the host CPU (https://docs.mesa3d.org/drivers/llvmpipe.html); it says nothing on rounding. [V] `GALLIUM_OVERRIDE_CPU_CAPS` exists (https://docs.mesa3d.org/envvars.html).
- [S] CI projects pin it because results change with the runner: LLVM 21 code on AMD Zen 4 and 5 put NaN into a shader, fixed by `=avx` (https://github.com/Alarion239/complex-map-workbench/issues/1735); another pins `sse4.1` because 128-bit width alone still emits AVX and FMA (https://github.com/vibec0re/trollshell/pull/1320). Sources disagree on whether `avx` leaves FMA on.
- [V] The repo's own finding: sRGB store rounding differed between Intel and AMD runners, fixed by encoding in the shader into UNORM ([gpu-workarounds.md](../design/gpu-workarounds.md), #125). A lavapipe scene costs about 1.5 s a Frame ([ci-pipeline.md](../design/ci-pipeline.md)).
- [A] add, subtract, multiply, min, max, sqrt and division are correctly rounded, so they differ across CPUs only when LLVM contracts `a*b+c` to FMA (a 1-ulp change). Avoid `pow`, `exp`, `log`, `rsqrt` and `rcp`. Hardware bilinear on llvmpipe is reduced-precision [M], so read history with `Load` and compute the Catmull-Rom weights in the shader.

## What N2a builds

- [A] **Jitter:** Halton (2,3) from index 1, 8 phases, offset `halton - 0.5` px, applied as a separate per-View NDC offset added to every placed clip position (`clip.xy += jitter * w`) for this Frame's and the previous Frame's placement, so motion carries no jitter and still vertices give identical bits. Cull, Hi-Z test, shadows, GTAO and sky rays stay unjittered.
- [A] **History:** two RGBA16F pairs, ping-ponged: colour (linear, alpha = sample count up to 16) and info (front-most motion xy, front-most distance z). Blending happens in `c/(1 + luma)` space.
- [A] **Resolve:** 3x3 YCoCg moments, history clipped towards the box centre (Playdead clip): mean ± 1.0·sigma inside the 3x3 min/max for a pixel moving a pixel a Frame, widening to ± 2.5·sigma, unbounded, for a still one (1σ clipped the tree's twigs: error 0.0061 against 0.0023). Current weight `max(1/samples, 1/16)`. Catmull-Rom 4x4 texel loads for history (no hardware filtering). No anti-flicker term and no sharpening.
- [A] **Rejection:** motion from the front-most (greatest reversed-Z depth) texel of the 3x3; off-area reprojection resets; Godot's term `weight += max(|Δv|px - 2.5, 0) * 0.01` against the stored previous motion; depth disocclusion resets if the farthest of the 2x2 history distances around the reprojected point is nearer than 0.9× the current distance; since #320 only if that surface's motion also differs by 0.1 px a Frame (section 3).
- [A] **Reactive:** no separate mask target; the Anime outline hull (from the material byte) takes a current weight of at least 0.5; dithered fades are not reactive.
- [A] **Resets:** no last Frame (View list change, unrecorded Frame, Reference Frame or Zone change), `View.Cut()`, a camera turn over 60° in one Frame or a step 64 m off the last Frame's, area change, TAA off last Frame, resize. Reset output is the current Frame; jitter restarts at phase 0.
- [A] **Order:** a copy of the Scene Target ("taa source"), then the resolve compute pass writing the Scene Target, both before the exposure histogram, Glare, bloom, local exposure and UI.
- [A] **NaN and FP16:** NaN and negatives become 0, everything else (infinity too) is capped at 60000, before any store; alpha (coverage) passes through.
- [A] **Determinism:** the resolve is compiled precise (no contraction) and uses only add, mul, div, sqrt, min and max. No CI environment pinning was added: the goldens are checked on both Intel and AMD runners by the existing sharded gpu jobs, with the repo's golden tolerance.
- [A] **Golden:** from a cut (phase 0), 8 Frames, screenshot of the 8th; both Shading Presets.
