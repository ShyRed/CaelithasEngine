# Nature N2b: temporal dither, fades and GTAO under TAA

Date: 2026-12-18. Part of the [nature foundation index](index-nature-foundation.md). Extends [nature-taa.md](nature-taa.md) (jitter, history, resolve); that is not repeated here.

Tags: [V] read at the cited source this session, [S] a secondary source, [M] memory, unverified, [calc] our arithmetic, [A] our assessment. Unreal's shader source was not reachable, so Unreal claims are [S] or [V] on its docs only.

## 1. Hashed alpha testing

- [V] Wyman and McGuire hash discretized object-space coordinates, because "object-space coordinates give stable hashes for skinned and rigid transforms and dynamic cameras". World space fails on dynamic geometry (https://research.nvidia.com/sites/default/files/pubs/2017-02_Hashed-Alpha-Testing/Wyman2017Hashed.pdf; the JCGT version at https://jcgt.org/published/0006/01/01/ was not readable here).
- [V] The grid is pixel-scale: coordinates are divided by their screen-space derivative (`pixScale = 1/(HashScale * maxDeriv)`), then `floor()`ed, so one pixel-sized cell gives one hash. Two log-spaced scales are blended so that zooming does not re-randomize every frame.
- [V] The paper wants a fixed threshold per surface point: "Under slow movement, we do not want new thresholds between frames, as that causes severe temporal noise." It does not vary the hash per frame.
- [V] On TAA it says only: "when temporal antialiasing, using noise below pixel scale (e.g., 0.3-0.5) allows for temporal averaging". Its figure 7e shows hashed alpha with TAA, "better maintains the overall opacity".
- [V] Alpha-to-coverage: n coverage bits equal n alpha tests, with thresholds `(i + 0.5)/n` for regular, and jittered thresholds when a hash offsets them. The paper calls the jittered form stratified stochastic transparency.
- [V] Cost: 0.1 to 0.3 ms per frame at 1080p for typical alpha-mapped fragment counts (same PDF).

## 2. Interleaved Gradient Noise

- [S] Jimenez, SIGGRAPH 2014: `frac(52.9829189 * frac(dot(p, (0.06711056, 0.00583715))))`, with `p` in pixel coordinates, not UVs. Designed so the 3x3 neighbourhood in TAA clamping is more representative, so less valid history is rejected (https://www.iryoku.com/next-generation-post-processing-in-call-of-duty-advanced-warfare). The slides were not reachable; the formula is [V] on Wolfe's page below.
- [V] Wolfe: every 3x3 block is a low discrepancy set on the number line. He animates it by adding `5.588238 * frame` to both x and y, with `frame` taken modulo 64, which gives each pixel "better sampling over time, while still being perfectly good IGN over space" (https://blog.demofox.org/2022/01/01/interleaved-gradient-noise-a-different-kind-of-low-discrepancy-sequence/).
- [V] That page does not use a golden-ratio or stratified threshold offset. [A] A per-phase additive offset on the threshold is our own variant, not a published use.

## 3. Blue noise, hashed and IGN thresholds under TAA

- [V] Wolfe et al., Spatiotemporal Blue Noise Masks (EGSR 2022): a new 2D blue noise mask each frame gives white noise over time, so convergence and stability suffer (https://research.nvidia.com/publication/2022-07_spatiotemporal-blue-noise-masks, https://arxiv.org/html/2112.09629v1.pdf).
- [V] Their golden-ratio baseline adds the golden ratio to one 2D mask each frame. That makes pixels low discrepancy over time but "damages" the spatial spectrum, and it shows "an error spike under EMA when the sequence needs to restart".
- [V] Under an exponential moving average (alpha 0.1 simulates TAA) white noise "diverges", while STBN and low-discrepancy sequences converge, STBN more smoothly. STBN is better than the golden-ratio sequence at 64 frames of EMA. It is a 64x64x64 mask.
- [V] Golden ratio did worse for ambient occlusion, because one irrational step serves both x and y. [V] The paper notes TAA restarts sequences often, which limits how many samples a pixel can integrate.
- [V] Heitz and Belcour 2019 and the "INSIDE" scheme offset one mask each frame with a low-discrepancy sequence; the paper calls that about white over time (same arXiv page).
- [A] With an exponential history, what converges is a per-pixel threshold sequence that is well spread in any prefix of recent frames. Independent per-frame noise does not.

## 4. Dithered LOD cross-fades under TAA

- [V] Unreal's material docs: "Dithered LOD Transition" is "whether meshes rendered with this material should support dithered LOD transitions". Dither Opacity Mask "when combined with Temporal Anti-Aliasing" gives "a form of limited translucency" (https://dev.epicgames.com/documentation/unreal-engine/unreal-engine-material-properties).
- [S] Cesium's account of the `DitherTemporalAA` node: it thresholds a tileable white-noise texture, sampled with screen-space UVs, against alpha. "Works best with temporal anti-aliasing". With TAA on, the sampled noise changes every frame and accumulation blends foreground and background (https://cesium.com/blog/2022/10/20/smoother-lod-transitions-in-cesium-for-unreal/).
- [S] The same page: in a LOD transition both tiles use one threshold ramp, and the fading-in tile inverts the dither value, so the two tiles tile the image with no holes. Default length 0.5 s.
- [A] Unreal's per-frame noise is white; Epic's docs state no sequence property.

## 5. XeGTAO with TAA

- [V] Noise: `SpatioTemporalNoise(pixCoord, temporalIndex)` takes a 6-level Hilbert index (64x64 tile), adds `288 * (temporalIndex % 64)`, and returns `frac(0.5 + index * (0.75487766624669276, 0.5698402909980532659))`, an R2 pair for slice angle and step offset. Comment: "without TAA, temporalIndex is always 0"; 288 was found empirically (https://github.com/GameTechDev/XeGTAO/blob/master/Source/Rendering/Shaders/vaGTAO.hlsl).
- [V] Header: `NoiseIndex` is "frameIndex % 64 if using TAA or 0 otherwise". The sample sets it to `frameCounter % 64` only when denoise passes are above 0 (https://github.com/GameTechDev/XeGTAO/blob/master/Source/Rendering/Shaders/XeGTAO.h).
- [V] README: a 5x5 depth-aware spatial denoiser, with TAA as the temporal part. "We must keep temporal variance low enough to avoid having TAA mischaracterizing this noise as features", which limits temporal supersampling (https://github.com/GameTechDev/XeGTAO/blob/master/README.md).
- [V] Earlier tries: 2D blue noise plus temporal offsets overlapped and showed as artifacts; a 3D blue noise worked with TAA but was big and bad for spatial-only use.
- [V] Denoise: `DenoisePasses` 0 off, 1 sharp, 2 medium, 3 soft. Header history: "1-pass new is faster than the 1-pass old and enough when TAA enabled".
- [V] Presets in the sample shader as (slices, steps per side): Low 1/2, Medium 2/2, High 3/3, Ultra 9/3. README: High is 18 samples per pixel; the 2-slice preset is 8. Medium costs about 2/3 of High, Low about 2/3 of Medium (1.5 ms vs 2.2 ms at 1080p on a GTX 1050).
- [V] Timings, High: 1.4 ms at 2160p on an RTX 3070, 0.56 ms at 1080p on an RTX 2060, 2.39 ms at 1080p on an Intel Gen11 iGPU. Bent normals add about 25%.
- [calc] 64 phases of 288 steps each: 64 * 288 = 18432 Hilbert indices, far more than the 4096 tile cells, so offsets wrap in the tile and the R2 term decorrelates them.
- [A] XeGTAO's TAA note is about noise that changes every frame. With 8 jitter phases, `jitterPhase` as the index repeats 8 of the 64 offsets; that is a subset, not a documented configuration.

## 6. Stratified per-phase offsets

- [calc] Take thresholds `t_j = frac(a + j/N)` for j = 0..N-1, any per-pixel `a` in [0,1). They are `a` shifted by a multiple of 1/N, modulo 1, so each cell `[k/N, (k+1)/N)` holds exactly one.
- [calc] Then the count below coverage c is `floor(cN)` or `floor(cN)+1`. The share passing is within 1/N of c, for every pixel, whatever `a` is. N = 8 gives at most 12.5% error in a uniform 8-frame average, against binomial noise with independent thresholds.
- [calc] The bound holds for a uniform average over the N phases. An exponential history weights recent frames more, so the bound is only approximate there. A phase order whose every prefix is spread (bit-reversed 0,4,2,6,1,5,3,7) keeps it closer than the plain 0..7 order, which sweeps the threshold as a saw-tooth.

## 7. Occlusion on pixels without a history (#645)

What others do where a surface has just been uncovered and there is nothing to average its noise with:

- [V] **Temporal SSAO** (Mattausch, Scherzer and Wimmer 2010, in Scherzer et al.'s survey, section 5.5.1): 32 samples a pixel at first, 8 once converged, and a blur whose reach shrinks with the share of the samples a pixel has. A history is void after a disocclusion, where the pixel lay outside the frame, and where what lies around it moved, as that changes its occlusion (https://www.cse.ust.hk/~psander/docs/tempcoj.pdf).
- [V] **NVIDIA's NRD**: another surface is one whose distance differs by more than 1% (`disocclusionThreshold`, 1 to 2% advised, scaled by the slope). The first 3 Frames after a reset are filled in with a wide 5 x 5 kernel (`historyFixFrameNum`), and the blur's radius falls from 30 pixels to 1 as the history grows (https://github.com/NVIDIA-RTX/NRD/blob/master/Include/NRDSettings.h).
- [S] **SVGF** (Schied et al. 2017) takes its variance from the neighbours, not from the history, for a pixel's first 4 Frames (https://cwyman.org/papers/hpg17_svgf.pdf).
- [S] **AMD's FidelityFX denoiser** compares the depth with the last Frame's by a threshold that follows the surface's slant, and widens its blur for a pixel with fewer than 16 samples (https://gpuopen.com/manuals/fidelityfx_sdk/techniques/denoiser/).
- [A] All four keep a count per pixel and do more while it is small: more samples, a wider blur, or both. More samples keep detail that a blur loses, so samples come first here.
- [A] TAA's own test ([temporal-aa.md](../design/temporal-aa.md#disocclusion)) can't serve. It counts a surface as uncovered only from 10% of the distance on, and an arm passes 10 cm before a body 3 m away. A plug-in upscaler shows its history to nobody, either.

Two ways were built and measured on the RTX 5090:

- **Counting:** a pass says for each texel for how many Frames its surface has shown, and by eight taps whether something nearer moves past. Those texels take 12 slices, all together at most what 15% of the View would take. Grass and foliage are left out, or a meadow takes it all.
- **Plain:** more slices for every texel.

The error is against the same Frames with 64 slices: on a walking person's cloth, in levels of 255, and beside the arm alone, less what the calm cloth has anyway. Times are the occlusion's p50 in the meadow at 2560 x 1440, standing and in a turn of 240 degrees a second; each difference is to main in the same round of launches by turns, two each. High and Medium draw at a Render Scale of 67% and Ultra at 100%. At 1920 x 1080 and the same scales, 8 slices add 12.3 µs at High in the turn and 16.7 at Ultra ([nature-tripwires.md](nature-tripwires.md#pass-shares-of-highs-23-ms)).

| High | Cloth | Beside the arm | Test: behind an arm / before it | Standing | Turning |
| --- | --- | --- | --- | --- | --- |
| 2 slices, before | 0.68 | 0.52 | 4.5% / 7.7% | 29.4 to 30.1 µs | 28.1 to 28.7 µs |
| 3 | 0.50 | 0.53 | 3.3% / 5.0% | +3.1 | +3.8 |
| 4 | 0.43 | 0.47 | 3.0% / 3.1% | +4.8 | +6.2 |
| 6 | 0.34 | 0.38 | 2.2% / 4.0% | +8.8 | +11.2 |
| **8** | **0.27** | **0.30** | **1.6% / 1.9%** | **+13.1** | **+15.3** |
| Counting | 0.31 | 0.26 | 1.6% / 3.4% | +14.9 | +29.3 |

| Other qualities | Cloth | Beside the arm | Standing | Turning |
| --- | --- | --- | --- | --- |
| Ultra, 2 slices, before | 0.71 | 0.55 | 54.2 µs | 52.3 µs |
| Ultra, 6 | 0.36 | 0.36 | +12.3 | +16.7 |
| **Ultra, 8** | **0.28** | **0.29** | **+18.2** | **+25.8** |
| Ultra, 12 | 0.22 | 0.22 | not measured | not measured |
| Medium, 1 slice, before | 1.22 | 0.93 | 58.7 µs | 26.0 µs |
| **Medium, 2** | **0.62** | **0.48** | **+3.1** | **+2.0** |
| Medium, 3 | 0.44 | 0.39 | not measured | not measured |
| Medium, 4 | 0.39 | 0.37 | not measured | not measured |

- **Few slices are off in brightness, too,** not only noisy. Against 64 slices, in levels of 255: cloth at High is 1.3 too dark with 2 slices and 0.3 with 8, grass 1.7 and 0.3 too light; cloth at Medium 4.1 too dark with 1 and 0.8 with 2, while grass stays 1.2 too light. The tree of TAA's goldens is 1.3 too dark with 1 slice and 0.1 too light with 2. Which curve makes an offset of the noise isn't known.
- **Plain it is:** 8 slices cost less than counting, need no memory and no rule of what counts, and calm everything. Counting is better only right beside the arm.
- **A wider blur was worse:** one that kept to the normals made the uncovered surface look unlike what it turns into.
- **If occlusion ever gets dearer a slice,** as on a weaker GPU, counting may win. What it needs: a depth limit of 0.3%, as with 1% a hand 2 cm off a coat counts as the coat; the occlusion that changes, which is half of the fault; and the mask for what sways.

## Decisions for N2b

- [A] Under TAA, offset the per-pixel cut-out threshold (IGN) and the Detail Level fade dither (R2 in 7-bit fixed point) by a stratified offset per jitter phase, period 8 to match TAA's 8 Halton phases. A still pixel then cycles through 8 stratified thresholds and TAA's history average approaches the coverage. Without TAA the offset is 0 and the dither is unchanged, bit for bit; only the fade-band depth nudge below applies there too.
- [calc] Orders, from a search over all 8! permutations scored by the worst steady-state ripple of a 1/16 exponential history and by the joint spread against the Halton jitter and each other: the cut-out takes bit-reversed eighths (0,4,2,6,1,5,3,7, Halton base 2 at the phase), the fade sixteenths 3k mod 8 (0,3,6,1,4,7,2,5), the least ripple of all orders, as a fade covers whole surfaces. The joint pass of a cut-out edge inside a fade can still miss the product by up to 2.7 of 8 phases; only the two marginals carry the 1/8 bound.
- [A] GTAO's noise follows XeGTAO's spatio-temporal noise, indexed by the jitter phase. Under TAA each preset drops one slice (none under one) and the blur shrinks from 5x5 to 3x3; TAA's history does the accumulation. (Since #645 Medium keeps its 2 slices and High takes 8, section 7.) Keep the Hilbert + R2 form; no blue-noise texture.
- [A] Shadow casters keep the static dither: cascades have no jitter and no history to average, and their offsets are 0.
- [A] The fade band's double shading (both levels pass depth `EQUAL` where their triangles coincide) goes: the coarser level's clip depth is scaled by 1 - 2^-15 in the one placement function both passes share, so coincident triangles differ by about 256 float steps and only the level the pre-pass kept passes. It costs nothing, and moves the coarser level 3 mm at 100 m.

## Checks against these decisions

- [V] Wyman and McGuire want thresholds fixed over time without TAA. Our offset is 0 without TAA, so that holds. With TAA they only advise sub-pixel noise; they do not test per-frame variation, so (a) is ours to measure, not a published result.
- [V] No source offsets a threshold by `j/N`. The closest are the golden-ratio scroll (STBN baseline, which has a restart spike) and Wolfe's `5.588238 * frame`. Stratified offsets over a fixed period avoid the restart spike only if period equals the jitter period.
- [V] XeGTAO indexes by `frameCounter % 64`, not by an 8-phase jitter. Using 8 phases is untested by Intel; measure for flicker under variance clipping.
- [A] Risk: per-frame threshold change can flip 3x3 variance and cause history rejection (the README's warning). Mitigate by judging a still scene, in a Scripted Run, before enabling.
