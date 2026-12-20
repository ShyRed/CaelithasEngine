# Nature N10a: volumetric cumulus at reduced resolution

Date: 2026-12-19. Part of the [nature foundation index](index-nature-foundation.md). Headline costs of Horizon, Frostbite, Unreal and Nubis are in [weather-rendering.md](weather-rendering.md) §1 and §8 and [visual-foundation-look.md](visual-foundation-look.md) ("Clouds"); this note adds the mechanics, the arithmetic at our resolution and what N10a builds. Photographs, measured numbers and targets: [nature-cumulus-reference.md](nature-cumulus-reference.md).

Tags: [V] read at the cited source this session, [S] secondary, [M] memory, unverified, [calc] our arithmetic, [A] our assessment. The talks' PDFs were read as text. Unreal's numbers come from its docs only.

## 1. Schneider 2015 (Horizon Zero Dawn) and 2017 (Nubis)

- **Update scheme** [V]: the full march cost "around 20 milliseconds" on a PS4. Each Frame a quarter-resolution buffer updates 1 of the 16 pixels in each 4 × 4 block of the final image; the previous Frame is reprojected for the rest. Where reprojection fails, "like the edge of the screen", a low-resolution buffer's result is substituted. Target: about 2 ms. No screen size, Bayer matrix or other failure test is given.
- **What "quarter" means** [A]: 1 pixel in 16 per Frame is 1/16 of the final pixels, a buffer of 1/4 per axis. Unreal's docs say "quarter resolution" without defining it either.
- **Noise (2015)** [V]: a 128³ four-channel 3D texture (Perlin-Worley, then Worley at rising frequencies) for shape; a 32³ three-channel Worley for detail; a 128² three-channel curl texture to distort it. 2017 restates no sizes and links a tiling generator.
- **Density (2015)** [V]: shape × a height gradient blended from three cloud-type presets × weather-map coverage, density reduced at cloud bottoms (wisps), detail Worley (curl-distorted) subtracted at the edges.
- **March** [V]: cheap samples (low-frequency noise only) at a large step until the cloud iso-surface, then one step back and full samples; after several (2017: 10) empty full samples back to cheap. 64 steps up to 128 at the horizon (2017: 54 to 96); early exit at alpha 1.
- **Light** [V]: 2015 takes 6 cone samples toward the sun, the last far out for distant shadows, cheap sampler once alpha passes 0.3 ("2x faster"); Beer's law, Henyey–Greenstein, and a "powdered sugar" dark-edge term; ambient sky grows with height. 2017 takes 5 cone samples with growing LOD at each dense sample and replaces the powder term by an in-scatter probability (`0.05 + pow(density, remap(height, 0.3, 0.85, 0.5, 2.0))` × a height ramp), with nothing clamped for HDR.
- **Costs on a standard PS4, 2017** [V], clouds on half the screen: 22 ms with only reprojection; 8.1 with adaptive steps and LOD; 3.34 with light samples only in cloud; 1.81 culling below the horizon; 1.2 starting the march only where sky is or may become visible (a `max()` over low-LOD depth, so thin trees leave no holes).
- **Output** [V]: RGBA of direct, atmospheric blend factor, ambient, alpha. The blend factor samples the atmosphere at the depth where alpha first reaches 0.5.

## 2. Hillaire 2016 (Frostbite) and 2020 (Unreal)

- **Integration** [V]: adding scattering before or after updating transmittance is either not energy conserving or over-absorbing; the course notes propose an energy-conserving integration per step.
- **Multiple scattering** [V]: Wrenninge's octaves summed in the same march: scattering `σs·aⁿ`, extinction `σe·bⁿ`, phase angle `cⁿ`, `a ≤ b` for energy conservation. Frostbite used N = 2. Typical a = b = c = 0.5 is from Wrenninge [M]. Unreal's octaves: default 0, maximum 2, 1 for games [V].
- **Light** [V]: dual-lobe HG; ambient from the probe's non-directional term, unoccluded, scaled and desaturated, with a bottom-to-top gradient or a bias to `[a, 1]` for ground bounce; 4 progressive sun-shadow samples.
- **Temporal** [V]: one pass, samples jittered within the step, exponential moving average at a constant factor, history reprojected by camera. No 4 × 4 pattern. Half-resolution main view, quarter-resolution planar reflection, 16 samples.
- **Costs, Xbox One** [V], worst case (horizon, 3/5 of screen cloud, N = 2): 720p main 0.91 ms, 1080p 1.60 ms (Table 4). [A] `weather-rendering.md` §1 quotes 0.72 and 1.228 ms from elsewhere; reconcile when it is next touched.
- **Aerial perspective** [V]: accumulate the transmittance-weighted mean front depth `Σ Tr(xn)·Depth(xn) / Σ Tr(xn)` (skipping empty samples), sample the AP scattering and transmittance once there, and apply them to the final cloud luminance and transmittance. Clouds in turn attenuate the AP's sun scattering.
- **Unreal** [V]: `r.VolumetricRenderTarget` mode 0 traces at quarter resolution, reconstructs at half, upsamples ("fast to trace but can appear low resolution"); mode 1 traces at half (costlier, better from the ground); mode 2 looks full-resolution but cannot intersect opaque meshes. Hillaire 2020 calls Schneider's scheme "16 frame latency but looks full-res" and Bauer 2019's quarter-resolution TAA upsample "instant result but looks blurrier". Neither source gives cloud costs.

## 3. Cost at 1286 × 724 [calc]

931,064 pixels. Rays per Frame:

| Reading | Buffer | Rays per Frame |
| --- | --- | --- |
| A: 1/4 per axis, 1 of 16 updated (Horizon) | 322 × 181 = 58,282 | 58,191 |
| B: 1/4 of the pixels, 1 of 16 updated | 643 × 362 = 232,766 | 14,548 |
| C: 1/4 per axis, all traced each Frame (Unreal mode 0) | 322 × 181 | 58,282 |

A and C trace as many rays; A has 16 Frames' latency, C is blurrier. B leaves too little work to fill the GPU.

**Assumptions:** laptop RTX 3070 at 115 W: 40 SMs, 5,120 lanes, about 1.3 GHz sustained (13 TFLOP/s, 208 G texel/s, 448 GB/s) [M]; 61,440 resident threads. Per ray: 32 cheap steps, 12 full steps, 6 cheap light samples per full step: about 256 fetches and 5,500 FLOPs. Every ray hits sky (upper bound).

- **Trace, reading A:** 14.9 M fetches / 208 G/s = 0.07 ms; 0.32 GFLOP is 0.02 ms. 58 k rays nearly fill the resident threads, so the time is latency and divergence: about 70 dependent rounds × 400 to 600 cycles ≈ 0.03 ms for the slowest ray, times several for warps whose rays leave clouds at different steps: **0.15 to 0.4 ms**. Reading B has a quarter of the threads and takes about the same.
- **Published, scaled by FLOP/s:** Nubis's 2 ms for about 130 k rays on a 1.84 TFLOP/s PS4 → 2 × (58 / 130) / 7.2 ≈ 0.12 ms. Frostbite's 0.91 ms for 230 k rays × 16 samples on a 1.3 TFLOP/s Xbox One → about 0.09 ms at our sample count. A floor, not a forecast.
- **Reproject and fill** at full resolution: read history RGBA16F (8 B) and depth (4 B), write 8 B = about 19 MB = 0.04 ms at peak bandwidth, **0.08 to 0.12 ms** at half efficiency with a Catmull-Rom fetch. The AP froxel fetch and composite add **0.03 to 0.05 ms** if fused into the sky pass.
- **Total:** **0.3 to 0.55 ms** at p50, 0.7 ms worst (cloud-filled horizon).

**Verdict:** the 1.0 ms cap is reachable with about 2× margin. The 0.72 ms p50 tripwire is reachable with 1.3× to 2.4× margin on the middle estimate but fails if divergence is more than 4× ideal or the resolve loses more than half its bandwidth. Arithmetic cannot settle it: N10a measures trace and resolve separately before fixing the budget.

## 4. What N10a builds [A]

- **Buffer and pattern:** a 322 × 181 trace target (reading A). The pixel traced per 4 × 4 block follows a 4 × 4 Bayer order by `frame mod 16`. Blocks with no sky (a 4 × 4 `max` of depth, as Nubis) are skipped.
- **Noise (Visual Output: a change bumps the Look Revision only):** 128³ R8 shape (Perlin-Worley, 2 MiB), 32³ R8 detail (three Worley octaves), 128² RG8 curl, all tiling, written once at start-up by compute from an integer hash so GPUs agree; float drift stays within the Drift Bound ([nature-flip-drift.md](nature-flip-drift.md)). Single channel, as Frostbite, for bandwidth. [calc] 2.1 M texels × about 80 FLOPs per octave: under 1 ms once. Adapt Hillaire's open generator [V].
- **March:** 24 (zenith) to 64 (horizon) cheap steps, full steps in cloud, 10 empty full samples to go back, exit at transmittance 0.02. Light: 5 cone samples with growing LOD plus one far, cheap sampler past alpha 0.3.
- **Lighting:** sun by Beer's law, dual-lobe HG, Nubis's in-scatter probability, 2 multiple-scattering octaves (0.5, 0.5, 0.5 to start), sky ambient from the sky-view LUT, unoccluded, with a height gradient and ground-bounce bias.
- **History (the clouds' own, not TAA's):** RGBA16F ping-pong, reprojected by camera at the transmittance-weighted cloud depth, minus the wind advance of that point. Wind is small [calc]: 10 m/s at 3 km is 0.003 rad/s, about 0.05 px a Frame at 60 Hz on 1.2 mrad pixels, so the history lags about 1 px per 16-Frame cycle. Reject (use the upsampled fresh buffer) when the UV leaves the screen or the previous depth there was not sky (terrain disocclusion). The Bayer pixel is written whole, never blended, so any failure heals within 16 Frames. No neighbourhood clamp: 15 of 16 neighbours are stale too. On fast pans each resample blurs: use Catmull-Rom, and above about 1 px of turn per Frame blend in the fresh buffer with a weight growing with speed (Frostbite's moving average).
- **Composite:** into the jittered HDR scene colour on sky pixels, before TAA, so the terrain–sky silhouette is anti-aliased and the stable clouds add no ghosting (an after-TAA composite leaves that edge aliased). One 32³ froxel fetch (128 km) at the weighted depth, clamped to the last slice beyond it, applied to cloud luminance and transmittance. Cloud transmittance multiplies sky radiance and the sun disc only; terrain is never touched, since clouds sit behind it. Clouds attenuating the AP's sun scattering is a later slice.
- **Check:** Scripted Runs on the laptop with a fixed camera (convergence, no flicker), a 90° pan per second (blur, holes) and a terrain edge sweeping a cloud.

### What changed in the build [A]

Tuned against the Reference Set on the laptop: 50 m steps inside cloud after a coarse step back, as Schneider's, since coarse steps never sampled the sunlit skin (about 1 / extinction deep) and every cloud came out the grey of its ambient term; four multiple-scattering octaves (a = 0.25, b = 0.75, c = 0.5) where two left the inside of a cumulus black; extinction 0.02 per metre, from the optical thickness of 5 to 10 the Reference Set gives; the coverage tapered by the height profile, so clouds do not stand as walls; weather patches of about 1.6 km. Curl noise and skipping blocks behind terrain were not needed for the look or the cost.

Later in the build, against section 4: the buffer is a third per axis (429 × 242 here), still one pixel in 16 a Frame, since a quarter left edges soft; the history is clamped to the Frame's traced pixels around it while the camera moves, which a pan's ghosts needed; pixels a slow turn uncovers are traced in a pass of their own; clouds also draw over far terrain, inside the Aerial Perspective. For detail: a 10 m first cone sample, a 400 m detail tile and erosion deepening with height. Nubis's in-scatter probability and an ambient occlusion term darkened the clouds without drawing lobes and were dropped; the cauliflower is its own slice ([#249](https://github.com/ShyRed/CaelithasEngine/issues/249)).

## References

- Schneider 2015: https://advances.realtimerendering.com/s2015/The%20Real-time%20Volumetric%20Cloudscapes%20of%20Horizon%20-%20Zero%20Dawn%20-%20ARTR.pdf
- Schneider 2017: https://advances.realtimerendering.com/s2017/Nubis%20-%20Authoring%20Realtime%20Volumetric%20Cloudscapes%20with%20the%20Decima%20Engine%20-%20Final%20.pdf
- Hillaire 2016, course notes: https://media.contentapi.ea.com/content/dam/eacom/frostbite/files/s2016_pbs_frostbite_sky_clouds.pdf
- Hillaire 2020: https://blog.selfshadow.com/publications/s2020-shading-course/hillaire/s2020_pbs_hillaire_slides.pdf
- Unreal Volumetric Cloud component: https://dev.epicgames.com/documentation/en-us/unreal-engine/volumetric-cloud-component-in-unreal-engine
- Tileable volume noise generator: https://github.com/sebh/TileableVolumeNoise
- Not fetched, cited as quoted above: Bauer 2019 (RDR2), Wrenninge 2013, Schneider 2016 (GPU Pro 7).
