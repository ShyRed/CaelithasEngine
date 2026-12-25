# Nature foundation results: clouds and sky

What the nature foundation's cloud and sky sessions built and measured, from N10a on: [N10](nature-foundation-sessions-world.md#n10-clouds) and its slices. The plan is [nature-foundation.md](nature-foundation.md); the shadow and light slices (N9) are in [nature-results-shadows.md](nature-results-shadows.md).

## N10a. Cumulus

**Built** ([clouds-and-weather-look.md](../design/clouds-and-weather-look.md), research [nature-cumulus.md](../research/nature-cumulus.md), Reference Set [nature-cumulus-reference.md](../research/nature-cumulus-reference.md)):

- A `clouds` pass after `atmosphere` marches the low layer of a `CloudRecipe` (`AtmosphereInstance.Clouds`) into a buffer a third of the Scene Target's width and height, one pixel of each 4 × 4 block a Frame, and reprojects the rest through its own history, each View in its own tile. Pixels a slow turn uncovers trace themselves; while the camera moves, the history is clamped to the Frame's traced pixels around it.
- The sky composite draws the clouds behind surfaces and over far ones, inside the Aerial Perspective; the sun, moon, stars and glare dim behind them. `RenderingSettings.Clouds` turns them off; the sample keeps them at High and Ultra, with fair-weather cumulus at Coverage 0.3.
- Coverage is checked against the Recipe from below (0.3 covers 0.27, 0.6 covers 0.56 on a Seed other than the one tuned on, which gives 0.31 and 0.65), and the reprojection against a full trace while the camera turns and the wind blows.

**Measured** on a laptop RTX 3070 (115 W): High at 67% to 1920 × 1080, Photoreal, TAA, SDR, uncapped, the Edge walk with W and Shift, the default wind, a 600-Frame warm-up, 3,000-Frame windows, clouds on and off alternating in one launch, at the frozen commit with the final look:

| | `clouds` p50 / p95 | GPU Frame p50 / p95 |
| --- | --- | --- |
| Clouds on (2 rounds) | 0.340 / 0.665, 0.353 / 0.680 ms | 11.43 / 14.10, 11.47 / 13.97 ms |
| Clouds off (2 rounds) | — | 10.94 / 13.46, 11.00 / 13.72 ms |

- Clouds add 0.47 to 0.48 ms p50 to the GPU Frame (on against off in one launch): the pass itself 0.35 ms p50, the sky composite and sky objects 0.03 ms more, the rest spread over the Frame. That fits the plan's 1.0 ms cap at High, and the `clouds` tripwire share of 0.15 ms p50 on the RTX 5090 scaled by the laptop's factor of about 4.8 (0.72 ms). The RTX 5090 number is a row of [#221](https://github.com/ShyRed/CaelithasEngine/issues/221).
- **On the RTX 5090 (2026-12-25, 45e576f2)**, with N10c and N10b in: 2.4 times the 0.15 ms share. The numbers are [N10b's](#n10b-cloud-shadows).
- The first freeze, with a quarter-resolution buffer and softer detail, measured 0.30 and 0.31 ms p50 for the pass and +0.27 ms on the Frame, and against `main` before N10a its Frame moved within launch-to-launch noise; the third-resolution buffer and the 10 m cone sample cost the difference.

**Left:** a faint comb of holes at a cloud's top edge in the top rows during a turn, whose seed the Gpu test does not reproduce ([#245](https://github.com/ShyRed/CaelithasEngine/issues/245)); the exposure lands clouds and ground darker than photographs ([#248](https://github.com/ShyRed/CaelithasEngine/issues/248)); the look is soft, approved to ship as it is, and the cauliflower is N10c ([#249](https://github.com/ShyRed/CaelithasEngine/issues/249)); cloud shadows and the flat layer are N10b.

## N10c. Cumulus cauliflower

**Built** ([#258](https://github.com/ShyRed/CaelithasEngine/pull/258), research [nature-cumulus-cauliflower.md](../research/nature-cumulus-cauliflower.md), [clouds-and-weather-look.md](../design/clouds-and-weather-look.md)):

- Scripted Runs capture SDR by default, `--hdr hdr` for PQ ([#257](https://github.com/ShyRed/CaelithasEngine/pull/257)), so every sheet shows what the maintainer sees.
- Domes instead of boxes: N10a's clouds were their weather patch extruded between two flat heights. A graded patch mask, tops domed by it, a profile that rises all the way up and stops short of 1, and a shape varying twice as fast with height let the shape volume carve every cloud.
- Lobes and crisp outlines: a power of 0.4 on the eroded density above the wisps, a half-folded detail in the billowy erosion, a 0.6 Worley share in the shape bake; ambient grows where the cloud is thin.
- Edges: a Catmull-Rom upsample of the cloud buffer, and on a still camera sub-texel rays that blend at 1 / min(k + 1, 9), so outlines stop stepping on the buffer's grid (written whole while moving, or past one buffer pixel of drift a cycle).

**Measured** on a laptop RTX 3070 (115 W), N10a's protocol (Edge walk with W and Shift, default wind, 600-Frame warm-up, 3,000-Frame windows, on and off alternating, 2 rounds), at the frozen commit with an upward sky-occlusion sample still in:

| | `clouds` p50 / p95 | GPU Frame on − off p50 / p95 |
| --- | --- | --- |
| Edge walk | 0.627 / 0.895, 0.534 / 0.860 ms | +0.474 / +0.477, +0.606 / +0.536 ms |
| Meadow, still camera | 0.528 / 0.835, 0.376 / 0.693 ms | +0.372 / +0.414, +0.349 / +0.357 ms |
| Edge walk, occlusion off | 0.527 / 0.843, 0.502 / 0.846 ms | +0.387 / +0.436, +0.626 / +0.702 ms |

- The pass rose from N10a's 0.35 to about 0.58 ms p50: about 0.07 for the occlusion (measured), and the rest, about 0.16, by assessment mostly the domes, whose partial density the march walks with fine steps and full light where N10a's boxes were clear or opaque. The occlusion failed the plan's 0.03 ms bar and was dropped; without it the pass is about 0.52 ms p50, and the Frame's on − off about +0.5 ms, inside the clouds' share of 0.72 ms and the 1.0 ms cap, though one round reached +0.63. The `sky` pass, which holds the Catmull-Rom upsample, measured 0.107 ms p50 with clouds on, against N10a's 0.077 ms. RTX 5090 rows go to [#221](https://github.com/ShyRed/CaelithasEngine/issues/221).
- Crease to sunlit top, on SDR stills with the photographs' decode: side-lit 0.45 against close-up photographs' 0.26 to 0.29; front-lit 0.37 against 0.43.

**Left:** side-lit creases lighter than photographs ([#259](https://github.com/ShyRed/CaelithasEngine/issues/259)); the blend under stronger wind ([#260](https://github.com/ShyRed/CaelithasEngine/issues/260)) and while moving ([#261](https://github.com/ShyRed/CaelithasEngine/issues/261)); the reserves ([#262](https://github.com/ShyRed/CaelithasEngine/issues/262)); the comb during a turn ([#245](https://github.com/ShyRed/CaelithasEngine/issues/245)); the exposure ([#248](https://github.com/ShyRed/CaelithasEngine/issues/248)).

## N10b. Cloud shadows

**Built** ([#267](https://github.com/ShyRed/CaelithasEngine/pull/267), research [nature-cloud-shadows.md](../research/nature-cloud-shadows.md), [clouds-and-weather-look.md](../design/clouds-and-weather-look.md), [sky-ambient.md](../design/sky-ambient.md)); the flat layer for Low and Medium split out by the maintainer into [#266](https://github.com/ShyRed/CaelithasEngine/issues/266):

- A Beer shadow map of the cloud layer along the casting light, 1,024 texels of 20 m in the noise's drifting axes, so the wind carries the shadows with no new trace; a ring with an unwrapped origin, one texel in 64 refreshed a Frame. Every lit surface dims the casting light's colour by it; edges measure a median of 36 m on the ground, 10% to 90%, after the maintainer asked for sharper ones (74 m first).
- Below 6° the map fades to the clouds' transmittance towards the sun from the camera, so a sunrise's light comes and goes with the sun disc (the maintainer: "Keep it, and give the sunrise scene sparser clouds"); travelling patches at sunrise are [#270](https://github.com/ShyRed/CaelithasEngine/issues/270).
- The clouds in the sky light: per View, 128 directions kept across Frames, one in 8 refreshed by a short march beside the trace, summed into the `AmbientLight`; the exposure's open light stays clear.

**Measured** on a laptop RTX 3070 (115 W), N10c's protocol, at 23550ec, after a cost round (the first freeze measured the pass at 0.99 / 1.12 ms and the walk's on−off at +0.71 ms):

| Run | GPU Frame on−off, p50 / p95 | `clouds` pass, p50 / p95 |
| --- | --- | --- |
| Edge walk, 2 rounds | +0.488 / +0.530, +0.564 / +0.530 | 0.466 / 0.793, 0.568 / 0.879 |
| Edge still, 2 rounds | +0.396 / +0.497, +0.410 / +0.535 | 0.420 / 0.749, 0.428 / 0.758 |

- On−off +0.53 ms p50 walking, +0.40 still, inside the clouds' 0.72 ms share; the pass under the 1.0 ms cap at p95.
- The pass's parts (`cloudPartsMs`), walking p50: shadow map 0.029, sky-light trace 0.043, trace 0.30 to 0.33, reprojection 0.02 to 0.05, edges under 0.01, sun 0.02, sky-light sum 0.007 ms. The first three overlap on the GPU: their sum is exact, the split approximate.
- **On the RTX 5090 (2026-12-25, 45e576f2)**, High at 67% to 1920 × 1080, the Edge walk, on and off in one launch, two rounds: the `clouds` pass takes 0.36 / 0.50 ms, over its 0.15 ms p50 share. The GPU Frame is 2.48 / 4.87 ms with clouds in both rounds, and 2.19 / 4.51 and 2.20 / 4.46 without: −0.3 / −0.4 ms. More: [nature-results-exit.md](nature-results-exit.md).

**Left:** the per-pixel ground bounce ([#265](https://github.com/ShyRed/CaelithasEngine/issues/265)); the terrain under a raised camera ([#268](https://github.com/ShyRed/CaelithasEngine/issues/268)); the test's placement oracle and length ([#269](https://github.com/ShyRed/CaelithasEngine/issues/269)); Scripted Runs saving the player's settings ([#271](https://github.com/ShyRed/CaelithasEngine/issues/271)); the RTX 5090's numbers ([#221](https://github.com/ShyRed/CaelithasEngine/issues/221)).

## 266. The flat layer

**Built** ([#266](https://github.com/ShyRed/CaelithasEngine/issues/266), design [clouds-and-weather-look.md](../design/clouds-and-weather-look.md), research [nature-cloud-shadows.md](../research/nature-cloud-shadows.md)): Low and Medium draw the volumetric layer's clouds from a baked field of columns, with their shadows and their share of the sky light. High and Ultra keep the volumetric layer.

**Measured** on an AMD integrated GPU (RDNA 2), Low, 1280 × 720 at 50% Render Scale, `Clouds=Flat` against `Clouds=Off` in one launch, 2 rounds of 4 s each, GPU Frame:

| Place | Off, p50 / p95 | Flat, p50 / p95 | Difference, p50 |
| --- | --- | --- | --- |
| `meadow` | 17.68 / 17.93 | 18.39 / 18.65 | +0.70 |
| `edge` | 23.60 / 24.21 | 24.28 / 24.60 | +0.68 |
| `edge`, walking | 24.38 / 26.68 | 25.06 / 27.50 | +0.68 |
| `interior`, walking | 26.45 / 28.21 | 27.19 / 29.10 | +0.73 |
| `close` | 26.44 / 27.34 | 27.03 / 28.32 | +0.60 |
| `close`, turning 60° a second | 24.39 / 30.64 | 25.03 / 31.45 | +0.64 |
| `close`, Anime | 27.94 / 28.86 | 28.60 / 29.46 | +0.66 |

- **Over the 0.5 ms aim, under 33.3 ms p95 everywhere.** At `meadow` the `sky` pass takes 0.42 of it, the shadow lookup on every lit surface 0.18, the `clouds` pass 0.09. The march itself is about 0.07 ms: what is left is mostly passes that touch every pixel, so fewer steps would save little.
- **What made it affordable** (the first version, marched per pixel, cost +2.6 ms at `meadow`): lighting each ray once after the march, not at each hit in it, as a GPU runs rays in groups; the distance to the nearest cloud; one pixel in 16 a Frame; the haze in front of a cloud worked out per ray.
- **A bake is a hitch there** ([#444](https://github.com/ShyRed/CaelithasEngine/issues/444)): the field takes about 58 ms at `meadow` (one forced every Frame against none), so it must not follow a Recipe that changes a little each Frame. It is baked when a View first draws the flat layer and when the first View's Seed, base, top, coverage or type changes. New cloud buffers, after a resize, a change of layer or a further View, bake it and the noise volumes, together about 151 ms; the volumes' 93 ms High pays too.
- **High is unchanged:** against the commit before, its stills differ no more than two runs of that commit do, and its GPU Frame on an RTX 5090 is within 0.02 ms.
- **Coverage** seen from below, for 0.3, 0.6 and 0.85 asked: 0.26, 0.62, 0.84; the volumetric layer's 0.26, 0.60, 0.83.

**Weak spots** ([#443](https://github.com/ShyRed/CaelithasEngine/issues/443); the cost is [#444](https://github.com/ShyRed/CaelithasEngine/issues/444)): some clouds' sides stand up straight, like a wall; a large base overhead is smoother than in photographs; in the first Frames of a fast turn the newest strip of sky is coarser; seen from above, the shadows' edges step with their 80 m texels.

**Kept pixels** go where the clouds at their block's own distance were last Frame, and take that distance along. On one plane 3 km away, with the distance as it was, a fall of 4 m a Frame left the clouds 85 m too far on average after 32 Frames, 6.3 km away; now they are 20 m too near, and falls of 30 and 90 m a Frame differ from a full trace by 0.063 and 0.046 in transmittance, High by 0.100 and 0.046. Texels behind surfaces give no history: they used to push a cloud's distance out and drop it in front of a far hill during a turn.

## The exposure

**Built** ([#248](https://github.com/ShyRed/CaelithasEngine/issues/248), [exposure.md](../design/exposure.md#metering), research [nature-exposure-metering.md](../research/nature-exposure-metering.md#6-what-was-built)): the meter takes the 10th to 90th percentile instead of the 60th to 95th, counts a sky pixel a tenth, and `AutoExposure.Landscape` keeps a forest up to 1.5 stops under grey, which the maintainer chose over 1 and 0.5 ("Yes with A", 2026-12-25). It was not the light: a cloud's shadow lies over every stop at sunrise + 150 min, and the band exposed for the clouds behind it.

Settled EV100, sunrise + 150 min unless named (lower is brighter):

| Stop | High, RTX 5090, before → after | Low, an AMD integrated GPU (RDNA 2), before → after |
| --- | --- | --- |
| Meadow | 15.0 → 13.3 | 14.9 → 14.0 |
| Edge | 14.2 → 12.2 | 14.1 → 13.5 |
| Interior | 10.8 → 9.9 | 10.7 → 9.6 |
| Close | 10.7 → 9.7 | |
| Sunrise + 8 min | 12.4 → 12.5 | |
| Sunrise + 45 min | 14.8 → 12.5 | |
| Night, moonrise | −4, the clamp, in both | |

- Walking from the meadow into the forest, the exposure falls from 11.6 to 9.5 with no swing back above 0.2 EV. A full turn at the edge moves it between 12.1 and 13.3; looking straight up at the sky moves it 2 to 2.5 EV, smoothly.
- The `exposure` pass at the meadow, p50 / p95 in two rounds, before → after: 0.020 / 0.033 and 0.028 / 0.038 ms → 0.024 / 0.042 and 0.023 / 0.042 ms on the RTX 5090 at High; 0.491 / 0.496 → 0.493 / 0.497 ms in both rounds on the integrated GPU at Low. So reading the depth costs 0.002 ms on the integrated GPU; on the RTX 5090 the p50 stays within what launches differ by, and the p95 is 0.004 to 0.009 ms higher.

**Left:** in a cloud's shadow the forest is flat, as only the sun gives it flecks; Anime's sunlit clouds stand near white ([#447](https://github.com/ShyRed/CaelithasEngine/issues/447)); the approval stops stand in that shadow by chance, and sunlit ones beside them are N11's to decide ([#446](https://github.com/ShyRed/CaelithasEngine/issues/446)); the early morning (sunrise + 45 min) is brighter but has lost its sun star and mood ([#451](https://github.com/ShyRed/CaelithasEngine/issues/451)).
