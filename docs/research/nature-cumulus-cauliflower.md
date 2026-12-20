# Nature N10c: the cauliflower look of cumulus

Date: 2026-12-20. Part of the [nature foundation index](index-nature-foundation.md). It builds on [nature-cumulus.md](nature-cumulus.md), which covers the trace, the update scheme and the mechanics of Schneider 2015 and 2017 and Hillaire 2016 and 2020; this note does not repeat them. The issue is [#249](https://github.com/ShyRed/CaelithasEngine/issues/249): N10a's cumulus read as smooth grey blobs, with no crisp sunlit billow tops, no dark creases and soft, stair-stepped outlines. Photographs and targets: §1 here, and [nature-cumulus-reference.md](nature-cumulus-reference.md).

Tags: [V] read at the cited source this session, [S] secondary, [M] memory, unverified, [calc] our arithmetic or a measurement on a photograph, [A] our assessment. The Nubis decks and Bauer's slides were read as extracted text: formulas shown only as images were not recoverable.

## 1. Reference Set: what cauliflower is

**What the atlas says** [V]: cumulus are "detached clouds, generally dense and with sharp outlines", whose bulging upper part often resembles a cauliflower; congestus have well-defined, strongly shaded projections and domes ([WMO, cumulus](https://cloudatlas.wmo.int/en/cumulus-cu.html), [WMO, congestus](https://cloudatlas.wmo.int/en/cumulus-congestus.html)).

**Photographs** added for N10c, in the reference library under `scenes/cumulus/` beside N10a's eight; each is CC0 or public domain as its own file page states.

| Subject | Shows | Source | Author | Licence |
| --- | --- | --- | --- | --- |
| cumulus_cauliflower_Wcarter.jpg | Close cauliflower tops: sunlit white billows with crisp outlines, dark grey-blue creases between lobes, a shaded lower body | https://commons.wikimedia.org/wiki/File:Cumulus_congestus_over_G%C3%A5seberg_2.jpg | W.carter | CC0 |
| cumulus_cauliflower_Wcarter-2.jpg | Towering billows filling the frame: hard-edged sunlit lobes, deep shaded creases, side light | https://commons.wikimedia.org/wiki/File:Cumulus_congestus_over_G%C3%A5seberg_4.jpg | W.carter | CC0 |
| cumulus_cauliflower_Wcarter-3.jpg | A row of congestus over a low horizon: billowed tops, grey bodies, flat bases | https://commons.wikimedia.org/wiki/File:Cumulus_congestus_over_G%C3%A5seberg_1.jpg | W.carter | CC0 |
| cumulus_frontlit_JohnRobertMcPherson.jpg | Sun behind the camera: front-lit mediocris, bright faces, crisp outlines, cells packing toward the horizon | https://commons.wikimedia.org/wiki/File:Cumulus_mediocris_Rivergate_Marina_Murarrie_P1170622.jpg | John Robert McPherson | CC0 |
| cumulus_frontlit_JohnRobertMcPherson-2.jpg | Low warm sun behind the camera: cream-lit billowed tops, soft-shaded undersides | https://commons.wikimedia.org/wiki/File:Cumulus_mediocris_74_Sunbury_Street_Geebung_L1030341a.jpg | John Robert McPherson | CC0 |
| cumulus_frontlit_JohnRobertMcPherson-3.jpg | A field of mediocris lit from the camera's side: crisp lobed outlines, grey bases, near and far cells | https://commons.wikimedia.org/wiki/File:Cumulus_mediocris_Hamilton_Place_Bowen_Hills_P1110148.jpg | John Robert McPherson | CC0 |
| cumulus_billows_JanneNaukkarinen.jpg | Scattered mediocris over a lake horizon: rounded billowed tops with grey creases | https://commons.wikimedia.org/wiki/File:Cumulus_mediocris_3.JPG | Janne Naukkarinen | Public domain |
| cumulus_billows_Accuruss.jpg | Rising cumulus in hazy light: packed lobes, soft grey creases, low contrast | https://commons.wikimedia.org/wiki/File:Russdionne-rising_cumulus-clouds-P1010142.JPG | Accuruss | Public domain |

**Measured on the photographs** [calc]: relative luminance (sRGB decoded to linear, Rec. 709 weights) over the cloud and sky pixels of each frame. A photograph's exposure is unknown, so only ratios are kept.

Ratios to the sunlit tops, taken as the 95th percentile of the cloud pixels. Cloud pixels are those with red above 90 of 255 and blue less than 60 above red, so the darkest shade falls out and the 10th percentile reads high. Each photograph's upper sky part only.

| Photograph | Light | Median cloud / top | 10th percentile (creases, shade) / top | Median sky / top |
| --- | --- | --- | --- | --- |
| cauliflower_Wcarter | side, high sun | 0.57 | 0.26 | 0.21 |
| cauliflower_Wcarter-2 | side | 0.59 | 0.29 | 0.14 |
| cauliflower_Wcarter-3 | side, far row | 0.57 | 0.40 | 0.22 |
| frontlit_JohnRobertMcPherson | sun behind the camera | 0.69 | 0.43 | 0.09 |
| billows_JanneNaukkarinen | side, hazy | 0.59 | 0.39 | 0.36 |
| sun-side_Bambizoe (N10a) | sun to the side | 0.45 | 0.29 | 0.15 |

Close cauliflower lobes put creases at about 0.26 to 0.29 of the tops, and far or hazy fields at about 0.4. Front light lifts the median to about 0.7. The sky is 0.1 to 0.2 of the tops on clear days: the tops are 5 to 10 times brighter than the blue beside them. On the Gåseberg close-up the outline goes from sky to sunlit cloud within about 4 px, on a lobe about 250 px wide.

**Targets** added to the set's:

| Target | Value | Tolerance | Checked by |
| --- | --- | --- | --- |
| Tops against sky | Sunlit tops 5 to 10 times the luminance of the blue sky beside them | factor 1.5 | Meadow and sun-behind sheets |
| Outline | The step from sky to sunlit cloud spans about 2 % of a lobe's width; no stair-steps along the 3-pixel buffer grid | by eye, at 1:1 crops | Meadow and Edge sheets, pan clip |
| Creases | 10th-percentile cloud / sunlit top 0.25 to 0.45, 0.3 at close lobes | ±0.1 | Edge sheet against the cauliflower photographs |
| Lobes | Sunlit lobes of about 100 to 300 m on a cloud's upper half, several per cloud | factor 2 | Edge sheet |
| Horizon band | Small far clouds read as rounded cells, never as a grid of blocks | by eye | Meadow sheet, pan clip |

## 2. Techniques, with their cost at our resolution

Our numbers: the trace buffer is 429 × 242 at a 1286 × 724 render (High, 67 % of 1080p), one pixel in each 4 × 4 block traced a Frame, about 6,500 rays. A full sample inside cloud fetches the shape, the detail and the weather once and the shape and weather 7 times for the light: about 17 fetches. The `clouds` pass costs 0.35 ms p50 on the laptop RTX 3070 (115 W), +0.47 ms on−off, against the clouds' share of 0.72 ms and the 1.0 ms cap. Costs below are [calc] estimates from that, not measurements.

**Crisp outlines: a density shaper after erosion.** Nubis³ raises the eroded density to a power of 0.3 to 0.6 to "sharpen" it, and Nubis Evolved's envelope model to 0.27 [V]. An exponent below 1 makes density jump to near full within a thin shell at the iso-surface, where our linear remap ramps over the whole eroded band [A]. One `pow` per full sample: under 0.01 ms. It raises coverage at the edges, so the coverage widening is re-tuned against the Gpu coverage test.

**Creases: folded detail noise.** Nubis³ folds noise as `pow(abs(abs(2n − 1) · 2 − 1), 2)` for billows at about 150 m [V]: the fold turns each cell's border into a crease. Our 32³ detail volume is Worley at 200, 100 and 50 m cells; folding it in the bake changes no runtime cost (a Look Revision bump), and folding at lookup costs a few ALU per sample.

**Rounder billows: inverted Worley in the shape.** Schneider uses inverted Worley fBm, `1 − F1`, for "tightly packed billow shapes", remapping Perlin by it to keep connectivity [V]; Högfeldt 2016 and Ford 2024 put Worley high and Perlin low, so tops billow and bases wisp [V]. Our shape volume does this with 343 m Worley cells over 686 m Perlin cells; more Worley weight in the bake costs nothing per Frame [A].

**Height-dependent erosion and curl.** Schneider's detail flips from wispy to billowy above the lowest tenth of the cloud, and its lookup is distorted by a 128² curl texture [V text, formula M]. Bauer 2019 (RDR2) displaces the detail lookup with two 2D samples (xy and xz) and erodes by a per-altitude threshold from a LUT; his slide shows the displacement breaking the noise's grid-aligned look [V]. Our curl texture is baked and unused: two fetches more per full sample is about 12 % more fetches in cloud, +0.02 to 0.04 ms.

**Sunlit tops against shaded creases: ambient by depth.** Nubis 2022 and Nubis³ give ambient `pow(1 − profile, 0.5)`: more sky light where the profile is thin, at edges and creases [V]; Nubis³ scales its multiple scattering by distance inside the cloud [V]. Ours is an unoccluded height gradient, so creases and tops get the same ambient [A]. The base density is already sampled: no fetch, under 0.01 ms. Built with it, one upward base-density sample 150 m up shades the ambient: one shape and one weather fetch more per sample in cloud, about +12 % of fetches.

**Powder and in-scatter.** Schneider 2015's "powdered sugar" darkens thin edges facing the sun; 2017 replaced it with an in-scatter probability on density, which he found too dark and relaxed with altitude and a bias [V]. Hillaire 2020 lists dark edges as missing from octave multiple scattering, and offers Beer-Powder or a lower albedo where density falls [V]. N10a's try darkened the clouds without drawing lobes: both terms depend on local density alone, and a smooth blob has no thin creases to darken [A]. Retest once the shape has them. ALU only.

**Multiple scattering.** Our four octaves (a 0.25, b 0.75, c 0.5) follow Wrenninge through Hillaire [S, V]. Ford 2024 found 8 octaves whitened tops but left undersides dark, fixed with an edge ambient [V]. No change proposed before the ambient above.

**Edges of the low-resolution buffer.** No source upsamples cloud buffers with Catmull-Rom [V absence]. Bauer 2019 traces at half resolution, one ray in four, clamps history to a 3 × 3 neighbourhood that skips large depth differences, and upscales with four blue-noise-dithered taps choosing the nearest depth, then TAA; on his slide it beat bilinear [V]. Hillaire 2020 calls Schneider's 4 × 4 scheme full-res looking with 16 Frames' latency, and Bauer's quarter-res TAA instant but blurrier [V]. Högfeldt 2016 jitters each Frame's start by a Van der Corput sequence and blends history at 5 % [V]. Our two fixes, from #249:
- **(a) Catmull-Rom in `cloudsAt`**, clamped to the 2 × 2 neighbours: 5 bilinear taps plus 4 for the clamp, against one, on sky pixels at the Scene Target's resolution. The `sky` pass is 0.077 ms: +0.02 to 0.05 ms.
- **(b) Sub-texel jitter**: each traced ray passes through a different point of its texel's 3 × 3 Scene pixels, and the history blends it in rather than overwriting it, so a texel holds an area average and edges antialias. No more rays: +0 to 0.01 ms. With one texel traced every 16 Frames, visit k blends in at 1 / min(k + 1, 9) in a Latin-square order of the nine offsets, so the texel holds their exact average after 9 visits, 144 Frames; a constant blend never settles on a 9-periodic input.

## 3. Verdict [A]

Shape first, light second, edges throughout: the density shaper, folded detail and more Worley weight make lobes and creases for the light to show, the depth ambient lifts tops against creases, and (a) with (b) remove the stair-steps and the horizon grid. Together under 0.1 ms on the laptop, inside the 0.24 ms left in the share; curl displacement is the reserve. A dedicated billow volume or Nubis³'s voxel grid (2.2 to 4 ms on a console at 960 × 540 [V]) is not needed for a sky layer.

## References

- Nubis³, Schneider 2023: https://advances.realtimerendering.com/s2023/Nubis%20Cubed%20(Advances%202023).pdf
- Nubis Evolved, 2022: https://advances.realtimerendering.com/s2022/SIGGRAPH2022-Advances-NubisEvolved-NoVideos.pdf
- Bauer 2019, RDR2: https://advances.realtimerendering.com/s2019/index.htm (slides as PPTX)
- Högfeldt 2016: https://publications.lib.chalmers.se/records/fulltext/241770/241770.pdf
- Ford 2024: https://digital.lib.washington.edu/researchworks/bitstreams/fe31500e-8547-4688-95ee-f08e7e096d19/download
- Schneider 2015 and 2017, Hillaire 2016 and 2020: in [nature-cumulus.md](nature-cumulus.md)
- Not read: Wrenninge 2013 and 2015, Schneider's GPU Pro 7 chapter, measured widths of the cloud-edge transition zone (none found at a source).
