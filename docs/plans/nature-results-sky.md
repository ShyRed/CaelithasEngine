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
