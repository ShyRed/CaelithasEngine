# Nature foundation results: shadows and light

What the nature foundation's shadow and light sessions built and measured, from N9a on: [N9](nature-foundation-sessions-world.md#n9-shadows-and-forest-light). The plan is [nature-foundation.md](nature-foundation.md); N9c's light calibration is in [nature-results-core-2.md](nature-results-core-2.md), and the clouds and sky (N10) are in [nature-results-sky.md](nature-results-sky.md).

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
- **On the RTX 5090 (2026-12-25, 45e576f2)**, High at 67% to 1920 × 1080, two rounds of 3,000 Frames on the Edge walk: `shadows` 0.41 / 1.07 and 0.40 / 1.09 ms, inside slice 23's 1.4 ms p95 and over the 0.45 ms tripwire. The GPU Frame is 2.51 / 4.92 and 2.49 / 4.91 ms. Its p95 is made by low GPU clocks under the driver's 60 fps cap; on the Frames at speed it is 3.0 to 3.1. More: [nature-results-exit.md](nature-results-exit.md).

**Approval:** before and after sheets at the four stops beside the Reference Set, from the engine's `--stop … --screenshot`, with no visible caster mismatch at any stop, in `artifacts/approvals/n9a/`. The maintainer's verdict is quoted in the PR. The Edge capture with wind waits for the capture slice that adds `--record` (maintainer, 2026-12-19).

**Misses and follow-ups:**

- A camera turn dirties the out-of-view terrain Nodes' ground ([#229](https://github.com/ShyRed/CaelithasEngine/issues/229)). **Counted on 2027-01-01:** it did not at four places of the home body; what a turn redraws are the boxes' own strips ([results](nature-results-igpu-final.md#a-turn-on-the-spot)).
- A single-leaf tree's Caster Level casts as dense as its uncut cards ([#231](https://github.com/ShyRed/CaelithasEngine/issues/231)).
- Arrivals still swap halfway in the cascades rather than fading ([#213](https://github.com/ShyRed/CaelithasEngine/issues/213)).

## A cascade takes only its own groups

**Built** ([sun-shadows.md](../design/sun-shadows.md#casters)), out of the trial for [#407](https://github.com/ShyRed/CaelithasEngine/issues/407): every cascade drawn in a Frame wrote the transforms of all the forest's 2,600 groups, 0.3 ms each on the main thread. It now writes those of the groups that may cast into what it draws. The picture stays as it was: stills at `edge`, `interior` and `close` under a low sun, with sun, wind and clouds stopped, differ from main's as main's differ from each other, but for a slightly wider scatter at Low (up to 0.24 of 255 levels on the forest floor, against 0.05).

**Measured** on 2026-12-25 against main at 3815a0cb, NativeAOT, ms, p50 / p95. High at 67% to 1920 × 1080 on the RTX 5090, `shadows` over [steady Frames](nature-results-exit.md#what-the-clocks-do-to-these-numbers); Low at 1280 × 720 on an AMD integrated GPU (RDNA 2):

| Case | Main thread before | After | `shadows` before | After |
| --- | --- | --- | --- | --- |
| High, `interior` standing | 2.22 / 2.58, 2.21 / 2.59 | 1.64 / 1.86, 1.65 / 1.87 | 0.44 / 0.73, 0.45 / 1.33 | 0.44 / 1.32, 0.53 / 1.41 |
| High, `interior` walking | 2.23 / 2.71 | 1.65 / 1.92 | 0.48 / 1.33 | 0.48 / 1.37 |
| High, exit walk | 2.31 / 2.88 | 1.71 / 2.04 | 0.39 / 1.05 | 0.39 / 1.02 |
| Low, `interior` standing | 0.84 / 1.07, 0.85 / 1.11 | 0.94 / 1.27, 0.77 / 1.04 | 0.38 / 1.40, 0.38 / 1.39 | 0.38 / 1.41, 0.38 / 1.42 |
| Low, `interior` walking | 0.95 / 1.27, 0.85 / 1.09 | 0.90 / 1.17, 0.79 / 1.07 | 0.39 / 1.69, 0.39 / 1.47 | 0.40 / 1.76, 0.40 / 1.76 |
| Low, exit walk | 0.98 / 1.30, 0.86 / 1.13 | 0.83 / 1.16, 0.82 / 1.11 | 0.26 / 1.68, 0.27 / 1.95 | 0.28 / 1.98, 0.26 / 1.48 |

- **High saves 0.6 ms of main thread,** 26% at p50 and 28 to 29% at p95. The GPU's time does not change: its cull already dropped those groups.
- **Low shows no clear change:** five of its six pairs went down, by 0.04 to 0.15 ms, and one up by 0.1, while two runs of one build differ by up to 0.17.
- **`shadows`' p95 while standing** jumps between 0.7 and 1.4 ms by chance: about 5% of the Frames redraw a cascade whole, 4.8% in the run that read 0.73.

## Nodes under a rider

Now and then many terrain Nodes split or merge in one Frame as somebody rides on. Their rects overlap, so they covered 170 to 320% of a map, in every cached cascade at once, and cost more than the whole redraws the sun asks for. Since 2027-01-02 a cascade whose Nodes cover more than 60% of its map in a Frame (`ShadowSettings.WholeShare`) redraws whole instead, one such a Frame, the one that waits longest first and after those whose grid went stale. Meanwhile it goes on scrolling, so no slice leaves its box, and holds the ground as it was: a Node that splits begins as its parent's shape.

Shadow triangles a Frame, thousands, p50 / p95 / p99 / worst. Counted on an RTX 5090 at a fixed clock step of 1/30 s, 360 Frames a window, the same poses for each, at `interior`, with the steps out of phase on both sides. **Counts, not times.**

| Quality, state | Before | After |
| --- | --- | --- |
| Low, 4.5 m/s and turning 40° a second | 218 / 635 / 1,034 / 2,257 | 218 / 639 / 837 / **1,928** |
| Low, straight on at 4.5 m/s | 62 / 241 / 416 / 636 | 60 / 237 / 356 / **410** |
| High, 4.5 m/s and turning | 3,247 / 5,524 / 6,932 / 9,463 | 3,261 / 5,379 / 6,834 / **7,689** |
| High, straight on | 1,120 / 2,585 / 3,150 / 6,073 | 1,176 / 2,397 / 2,776 / **2,966** |

- **Two to five Frames of 360** drew more than half of two maps before, none does now.
- **What is left are single whole redraws,** most of them because the sun turned: of High's 61 while riding and turning, 57 were there before. Low's worst Frame is one that meets two strips of the other cascades.
- **Tried and dropped:** letting such a redraw wait up to 8 Frames for one in which no other cascade scrolls. It missed the worst Frame, which is the sun's, and p99 was no better.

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
- **Deferred:** the RTX 5090 against its 0.05 ms share ([#221](https://github.com/ShyRed/CaelithasEngine/issues/221)).
- **On the RTX 5090 (2026-12-25, 45e576f2)**, High at 67% to 1920 × 1080, the Edge walk, on and off in one launch, two rounds: the `ContactShadows` part takes 0.013 / 0.014 ms, a quarter of its share. The GPU Frame is 2.48 / 4.87 ms with them in both rounds, and 2.49 / 4.87 and 2.49 / 4.84 without: no difference. More: [nature-results-exit.md](nature-results-exit.md).
- **On the AMD integrated GPU (2026-12-24, e78be0ed):** standing at `edge` at Low, 1280 × 720 output, two rounds of 15 s. The `ContactShadows` part takes 0.27 / 0.27 and 0.37 / 0.39 ms. The GPU Frame is 46.8 / 73.6 and 49.4 / 76.3 ms with contact shadows, 46.2 / 73.2 and 48.8 / 75.6 without: 0.6 ms at p50. At `interior` the part takes 0.5 ms. More: [nature-results-igpu.md](nature-results-igpu.md).

**Approval:**

- **Before and after sheets** at the Meadow, Close and Edge stops, with `--wind 0` so both sides hold the same pose, beside the Reference Set (`scenes/contact-shadows`). With them, 1:1 crops with an ×8 difference, the variant sheet, and a 10 s Meadow clip in the default wind.
- **The Meadow stop** faces the sun, so the change shows as shade on the ground under the near grass.
- **The maintainer's verdicts** are quoted in the PR.
