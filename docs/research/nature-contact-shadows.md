# Nature N9b: contact shadows

Date: 2026-12-19. Part of the [nature foundation index](index-nature-foundation.md). Builds on [visual-foundation-rendering.md](visual-foundation-rendering.md) ("contact shadows after TAA, for grass and leaf contact"), [forest-review.md](forest-review.md) (finding 3: grass has no sun shade) and [sun-shadows.md](../design/sun-shadows.md).

Tags: [V] read at the cited source this session, [S] a secondary source, [M] memory, unverified, [calc] our arithmetic, [A] our assessment. Unreal's source is private, so claims about its code are [S] or [M].

## 1. Why the meadow needs them

- [V] Grass casts no shadow-map shadow: the cascades' shadow mode leaves the GPU Scatter's instances out ([gpu-culling.md](../design/gpu-culling.md)). Ghost of Tsushima made the same call: blade casters cost too much, so it used shadow Impostors and screen-space shadows instead [S] ([forest-shadows.md](forest-shadows.md)).
- [calc] Cascade 0's texel is about 40 m / 2048 ≈ 2 cm at High. Its PCF kernel and its 1.5-texel normal offset blur and shift contact by about 3 to 5 cm. That is enough to lift a rock's base off the ground, and it cannot shape a blade's shade at all.
- [A] So contact shadows do two jobs: they give grass its only sun shade, and they put back the dark crease where rocks, roots and litter meet the ground.

## 2. Bend Studio's screen-space shadows

- [V] Source: Aldridge, "Inside Bend: Screen Space Shadows", https://bendstudio.com/blog/inside-bend-screen-space-shadows, with code at https://www.bendstudio.com/siggraph (`bend_sss_cpu.h`, `bend_sss_gpu.h`). It was first used for the sun in Days Gone (PS4, 2019). The talk was given at Sony's Creators Conference and posted for SIGGRAPH 2023.
- [V] **Licence:** both headers say "Copyright 2023 Sony Interactive Entertainment. Licensed under the Apache License, Version 2.0". The zip has no separate NOTICE file. The code is HLSL for DXC and PS5, and GLSL is "unsupported".
- [A] A Slang port would stay Apache-2.0 inside our MIT repository: it keeps the header, ships the licence text and marks the changes. A fresh implementation of the published idea carries no such terms.
- [V] **Algorithm:** the CPU side projects the light direction to a point on the screen (for a sun, W can be negative: the sun is behind the camera). It splits the screen into up to 8 dispatches around that point.
  - Each 64-thread wave reads a run of pixels along a line towards the light into groupshared memory, about `(SAMPLE_COUNT / 64 + 2) × 2` depth reads a thread. Each pixel then scans the next 60 entries.
  - Depth is stored as `(depth − light.z) / distance`, so every ray in a wave runs parallel.
  - The first 4 samples can shadow fully (hard). The middle samples are min-reduced into 4 accumulators and averaged (soft). The last 8 fade out.
  - The result is a single 8-bit channel per pixel, multiplied into the sun term. It needs no TAA.
- [V] **Defaults:** `SAMPLE_COUNT` 60, `HARD_SHADOW_SAMPLES` 4, `FADE_OUT_SAMPLES` 8, `SurfaceThickness` 0.005 (a share of the distance to the far value, in device depth), `BilinearThreshold` 0.02, `ShadowContrast` 4, `IgnoreEdgePixels` false. The header warns that ignoring edges "can also thin out otherwise valid shadows, especially on foliage edges".
- [V] Early-out on a depth range costs about 15% when nothing culls and is 2 to 3 times faster when everything does. The depth sampler must clamp to a border at the far value, because waves read up to 128 pixels off screen.
- [A] Bend's PS5 cost was not read: it is in the slides archive, which was not fetched.

## 3. Unreal's contact shadows

- [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/contact-shadows-in-unreal-engine
  - The per-light **Contact Shadow Length** is a share of the screen (1 crosses the whole screen) or, with **Length In World Space Units**, in world units. It defaults to 0, off.
  - The ray takes a constant number of depth samples, so a longer ray is noisier.
  - The **Casting** and **Non Casting Intensity** default to 1 and 0, with a per-primitive Contact Shadow flag.
- [V] Console variables (https://dev.epicgames.com/documentation/en-us/unreal-engine/unreal-engine-console-variables-reference):
  - `r.ContactShadows.Standalone.Method`: "0 - Stochastic Jittering. 1 - Bend Screen Space Shadows". The default is 0.
  - `r.ContactShadows.Bend.OverrideSurfaceThickness` is 0.005, Bend's own.
- [S] The jittered method runs inside deferred lighting (`ShadowRayCast` in `DeferredLightingCommon.ush`), and Bend's is a separate pass (`RenderScreenSpaceShadows`).
- [M] `ShadowRayCast` takes about 8 steps from an interleaved-gradient-noise start and leans on TAA to average them.
- [V] Stachowiak's depth ray-marcher (Apache-2.0 or MIT, https://gist.github.com/h3r2tic/9c8356bdaefbe80b1a22ae0aaee192db) does the same. Its contact-shadow example takes 4 linear steps with a 0.5 linear-depth thickness, jittered by interleaved gradient noise. A comment there fixes self-hits by starting one texel along the ray.

## 4. Cost

- [V] Unity HDRP's contact shadows cost "between 0.5 and 1.3 ms on the base PS4 at 1080p" (https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.0/manual/Override-Contact-Shadows.html).
- [calc] The bar is 0.05 ms p50 on the RTX 5090 ([nature-tripwires.md](nature-tripwires.md)), about 0.24 ms on the laptop RTX 3070 (×4.8, [nature-results-baseline.md](../plans/nature-results-baseline.md)). At High and 67% of 1080p the Views draw 1286 × 724 = 0.93 M pixels.
  - A jittered march of 12 steps reads 11 M depth texels. At roughly 150 G point fetches a second on that GPU, with a 4 G pixel-writes-a-second export, that is about 0.08 ms plus the dispatch and its barriers.
  - Bend's scan reads about 4 texels a pixel, about 0.03 ms of fetches, but takes 2 to 8 dispatches.
  - [A] Both fit; the bar is not what decides.
- [A] Neither GPU vendor publishes a contact-shadow cost.

## 5. Decision for N9b

- [A] **A jittered per-pixel march in its own compute pass,** Unreal's default method rather than Bend's, for three reasons:
  - **The brief:** it asks for shadows "stabilised by TAA". The jittered march is the method that uses TAA's history. Bend's is built not to need it.
  - **Fit:** it fits the pass shape GTAO already has: one dispatch per View between the pre-pass and the shading, over the View's area, with Views that may be insets. Bend's dispatch list depends on where the sun projects and reads up to 128 pixels outside the View, which splits and insets would have to clamp.
  - **Licence:** our own march carries no Apache-2.0 terms.
- [A] **Bend stays the upgrade path** if the jittered march's noise or reach falls short at the Close stop. Unreal ships both behind one switch, which shows the two fit the same output.
- [A] **Thickness for thin blades:** in linear metres, grown with distance, so a blade a pixel wide casts a short shade and not a wall. Rays start a step out, as Stachowiak's fix does, and flat ground must never self-shadow (a property test).
