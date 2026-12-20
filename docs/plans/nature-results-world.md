# Nature foundation results: terrain, shadows, light and sky

What the nature foundation's world sessions built and measured, from N9a on: [N9](nature-foundation-sessions-world.md#n9-shadows-and-forest-light) and the slices after it. The plan is [nature-foundation.md](nature-foundation.md); N9c's light calibration is in [nature-results-core-2.md](nature-results-core-2.md).

## N9a. Caster Levels and the shadow cache

**Built** ([sun-shadows.md](../design/sun-shadows.md), research [nature-shadow-cache.md](../research/nature-shadow-cache.md)):

- **Caster Levels:** a tree's `MeshBundle.Caster` is Level 3's tubes and cards, the cards solid and shrunk until they cover Level 0's silhouette, in the bark slot with no wind. Opaque and still, it draws with no fragment shader. `TreeGenerator`'s Look Revision went to 2; skeleton hashes and the Contact Sheets' pictures are unchanged.
- **The cache covers every cascade from 1 on, not cascade 1 alone.** The baseline traced the tail to the far cascades' whole redraws ([nature-results-baseline.md](nature-results-baseline.md)): any terrain Node change anywhere redrew cascades 2 and 3 whole. A cached cascade lives in a layer that wraps, so the snap scrolls it and no texel moves. It holds its depth origin along the light, and each Frame it redraws only its dirty rects: the strips that scroll in, the bounds of whatever changed, and a rolling band. The cull's cached mode (`castCached`) draws the casters over the rects, from the slices whose bounds reach them. A grid change redraws a cascade whole, at most one a Frame.
- **Cascade 0 is unchanged:** it redraws every Frame, cut out and swaying.

**Measured** on a laptop RTX 3070 (115 W), driver 617.14, on N5d's pinned walk: slice 23's walk from the Edge still (`--face 255`, W and Shift held). Photoreal, TAA, SDR, the timed window uncapped (`ImmediateKHR`). One 600-Frame warm-up, then one 3,000-Frame window per segment, `high` (Render Scale 67%) then `low` (50%), in one launch a side. Before is main at `1aec6b7` and after the frozen head `16fecfa`. The window measures **1280 × 720** on this 150%-scaled panel, not 1080p ([#228](https://github.com/ShyRed/CaelithasEngine/issues/228)), so these numbers compare with each other, not with N5d's. Each launch took about 5 min of wall time (306 s and 315 s). GPU clocks agree within 2% across the launches (1,530 against 1,560 MHz at High), at 114.5 W both. Times are ms, p50 / p95.

| High | Before | After | Change |
| --- | --- | --- | --- |
| GPU Frame | 9.39 / 16.34 | 7.27 / 9.04 | −23% / −45% |
| `shadows` | 3.93 / 10.37 | 1.38 / 2.26 | −65% / −78% |
| Shadow triangles | 3.63M / 5.09M | 1.48M / 2.51M | −59% / −51% |
| `cull` | 0.16 / 0.50 | 0.11 / 0.42 | |
| `views` | 4.42 / 5.44 | 5.10 / 6.06 | +15% / +12% |
| Main thread | 2.25 / 2.64 | 2.80 / 3.24 | +0.55 / +0.60 |

| Low (#205) | Before | After | Change |
| --- | --- | --- | --- |
| GPU Frame | 3.72 / 3.96 | 3.61 / 3.80 | −3% / −4% |
| `shadows` | 0.46 / 1.08 | 0.07 / 0.25 | −84% / −77% |
| Shadow triangles | 0.88M / 1.06M | 0.16M / 0.46M | |

- **The tail is gone at High:** `shadows`' p95 fell from 2.6 times its p50 to 1.6 times. A cached cascade redrew whole on 3.7% of the walk's Frames at High and 1.1% at Low: the walk's jumps of the held depth and sun turns, staggered one a Frame.
- **Against the World share** (11.5 ms on the laptop, at 1080p): the GPU Frame's p95 went from 16.3 to 9.0 ms here, from 42% over to 21% under, at 1280 × 720. The share is a 1080p figure, so the exit run (N11) measures it again at 1080p ([#228](https://github.com/ShyRed/CaelithasEngine/issues/228)).
- **`views` grew 0.7 ms at p50,** in the foliage draw and shading (0.3 ms each), passes N9a changes only by four clamps per shadow tap. Its triangles fell. The GPU Frame, which sums every pass, is the net number.
- **The main thread pays 0.55 ms** for stamping every MeshInstance and CPU Scatter group each Frame (`InvalidateCasters`). The walk stays GPU-bound (7.3 ms against 2.8).
- **Deferred:** the RTX 5090 and the AMD integrated GPU ([#221](https://github.com/ShyRed/CaelithasEngine/issues/221)). The desktop was off limits (maintainer, 2026-12-19), so the plan's 1.4 ms bar on the 5090 and #205's 45 ms p95 on the iGPU wait.

**Approval:** before and after sheets at the four stops beside the Reference Set, from the engine's `--stop … --screenshot`, with no visible caster mismatch at any stop, in `artifacts/approvals/n9a/`. The maintainer's verdict is quoted in the PR. The Edge capture with wind waits for the capture slice that adds `--record` (maintainer, 2026-12-19).

**Misses and follow-ups:**

- A camera turn dirties the out-of-view terrain Nodes' ground ([#229](https://github.com/ShyRed/CaelithasEngine/issues/229)).
- A single-leaf tree's Caster Level casts as dense as its uncut cards ([#231](https://github.com/ShyRed/CaelithasEngine/issues/231)).
- Arrivals still swap halfway in the cascades rather than fading ([#213](https://github.com/ShyRed/CaelithasEngine/issues/213)).

## N9b. Contact shadows

**Built** ([contact-shadows.md](../design/contact-shadows.md), research [nature-contact-shadows.md](../research/nature-contact-shadows.md)):

- **A jittered march in its own pass.** A compute dispatch per View marches from each pixel towards the casting light over this Frame's depth. It runs in GTAO's depth-read window, with one barrier pair for both. Its noise steps with TAA's jitter phase, so the history averages it, as Unreal's default method does. Bend Studio's scan stays the upgrade path ([#242](https://github.com/ShyRed/CaelithasEngine/issues/242)).
- **What it darkens:** the casting light's visibility, in mesh, terrain and Impostor shading. Grass, which casts no shadow-map shadow, gets shade on the ground between its blades. A surface facing away from the light reads lit, so backlit blades keep their transmission.
- **`--measure`** times it as the View part `ContactShadows`, with a provisional tripwire row, and lists `present` under `--output-size` (#240).

**Strengthened** after the maintainer's first look found the shade too subtle. Looking into a low sun, the blades that shade a patch of ground hide behind nearer blades in the depth, so a ray passed behind those near blades as if they were 4 cm thin. A variant sheet, all from one build, at the Meadow, Close and Edge stops, gave these mean lumas for the Meadow stop's grass crop:

| Variant | Mean luma |
| --- | --- |
| First cut: 48 px held to 1.5 m, 4 cm + 1%/m, later hits to half | 57.3 |
| Reach and fade alone: twice and three times the reach, 16 steps | 57.7 to 57.8 |
| Chosen: 96 px held to 2.5 m, 30 cm + 2%/m, later hits to 0.8 | 55.8 |
| 1 m + 5%/m | 53.7 |
| Contact shade forced to full on every surface facing the sun | 36.3 |
| Sun off (no direct light within 50 m) | 31.0 |

- **What changed on screen:** at the Edge stop, under a side sun, grass tufts now cast clear shade on the ground: the crop's mean luma went from 75.6 to 68.6.
- **No halos** at the rock's top edge, at trunks over far ground, or among leaves.
- **What is still out of reach:** the rest of the meadow's shade needs grass that casts into the cascades ([#247](https://github.com/ShyRed/CaelithasEngine/issues/247)).

**Measured** on a laptop RTX 3070 (115 W), driver 617.14.

- **The walk:** `--stop edge --settle` with W and Shift held, in the default wind.
- **Settings:** 1920 × 1080 output (`--output-size`), High, Render Scale 67%, Photoreal, TAA, SDR, uncapped (`ImmediateKHR`).
- **Windows:** one 600-Frame warm-up, then 3,000-Frame windows. Every window settled with the exposure still.
- **After:** the frozen head `57fa3bb`, in one launch with segments contact on and off, two rounds alternating.
- **Before:** main at `ec16ec4`, one launch, two windows.
- **Hold:** 9 min of wall time for both launches and the captures.

Times are ms, p50 / p95.

| | main | Head, on | Head, off |
| --- | --- | --- | --- |
| GPU Frame, round 1 | 10.61 / 13.14 | 11.19 / 13.64 | 10.77 / 13.25 |
| GPU Frame, round 2 | 10.63 / 13.14 | 11.00 / 13.58 | 10.84 / 13.29 |
| `ContactShadows` (View part) | | 0.097 / 0.132 | 0 |
| GTAO (View part) | 0.078 | 0.078 | 0.078 |
| `views` | 7.32 | 7.70 | 7.54 |

- **It fits its share:** the pass takes 0.097 ms p50, against the laptop's bar of about 0.24 ms (the RTX 5090's 0.05 ms share times the laptop's factor of 4.8). That matches the first cut's 0.097 / 0.137: the longer stride costs nothing measurable.
- **The GPU Frame** grows about 0.3 ms p50 with contact shadows on against off: the pass, plus the shading's extra Load. The rounds are noisy, and main measured 10.82 ms in an earlier launch, so the spread between launches is about 0.2 ms.
- **Deferred:** the RTX 5090 against its 0.05 ms share, and Low on the AMD integrated GPU, where GTAO is off and the depth window opens for contact shadows alone ([#221](https://github.com/ShyRed/CaelithasEngine/issues/221)).

**Approval:**

- **Before and after sheets** at the Meadow, Close and Edge stops, with `--wind 0` so both sides hold the same pose, beside the Reference Set (`scenes/contact-shadows`). With them, 1:1 crops with an ×8 difference, the variant sheet, and a 10 s Meadow clip in the default wind.
- **The Meadow stop** faces the sun, so the change shows as shade on the ground under the near grass.
- **The maintainer's verdicts** are quoted in the PR.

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
