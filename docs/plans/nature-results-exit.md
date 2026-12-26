# Nature foundation results: High on the RTX 5090, the final run

Where High stands on the RTX 5090, and how the four stops look, measured on 2026-12-25 at afc26d08 for [#221](https://github.com/ShyRed/CaelithasEngine/issues/221). **It decides nothing:** the laptop RTX 3070 (115 W) alone says whether High is fast enough for the [exit criterion](nature-foundation.md#exit-criterion), and 2.3 ms p95 here is a tripwire against regressions (maintainer, 2026-12-25). Still owed: the laptop's run and the HDR checklist. Low on the integrated GPU is in [nature-results-igpu-final.md](nature-results-igpu-final.md).

A trial at 45e576f2, earlier the same day, measured more: what each part costs, the forest, Ultra and the shadows. Those sections name it and were not measured again.

**In short:** the exit walk takes 2.6 / 4.9 ms, p50 / p95, against 2.5 / 4.9 in the trial, so it stays over the tripwire. Two things make that tail, and neither is the picture's ordinary cost:

1. **The GPU's clocks.** The driver's 60 fps cap leaves the GPU idle for most of a Frame, and in 13% of the walk's Frames every pass is slow at once (15 to 18% in the trial). On the other, **steady** Frames the walk takes 2.6 / 3.0 to 3.2 ms.
2. **Whole redraws of the shadow cascades.** The sample's sun runs at 20 times real speed, so three Frames of every 37 redraw a cascade whole. In the trial the steady p95 would have been 2.63 ms without their extra time (worked out from the recorded Frames).

## The exit walk

`--stop edge`, W and Shift held, High at 67% to 1920 × 1080, two rounds of 3,000 Frames in one launch. ms, p50 / p95; both rounds where they differ. **Bold** is over the share, at the statistic the [tripwire](../research/nature-tripwires.md#pass-shares-of-highs-23-ms) checks.

| Group | Share | All Frames | Steady Frames |
| --- | --- | --- | --- |
| **GPU Frame** | 2.3 p95 | 2.60 / **4.90**, 2.59 / **4.91** | 2.57 / **3.17**, 2.56 / **3.04** |
| shadows | 0.45 p95 | 0.46 / **1.06**, 0.45 / **1.08** | 0.45 / **1.09**, 0.44 / **1.05** |
| foliage | 0.70 p95 | 1.05 / **1.64**, 1.05 / **1.62** | 1.05 / **1.21**, 1.04 / **1.20** |
| clouds | 0.15 p50 | **0.36** / 0.49 | **0.35** / 0.40 |
| grass | 0.30 p95 | 0.19 / **0.35** | 0.17 / 0.30, 0.16 / 0.30 |
| early draw | 0.20 p95 | 0.17 / **0.74**, 0.17 / **0.73** | 0.16 / 0.20 |
| solid shading | 0.20 p95 | 0.11 / **0.35** | 0.10 / 0.14, 0.10 / 0.13 |
| sky | 0.12 p50 | 0.10 / 0.21 | 0.10 / 0.10 |
| TAA | 0.20 p50 | 0.09 / 0.44, 0.09 / 0.45 | 0.09 / 0.09 |
| post | 0.10 p50 | 0.08 / 0.16 | 0.08 / 0.08 |
| GTAO | 0.03 p50 | 0.02 / 0.04 | 0.02 / 0.02 |
| contact shadows | 0.05 p50 | 0.01 / 0.01 | 0.01 / 0.01 |
| main thread | – | 1.7 / 2.0 | |

Against the trial, foliage's steady p95 is 0.15 ms higher and the shadows' p50 0.05, after the forest's edge was closed and the spruces' tops filled ([nature-results-forest.md](nature-results-forest.md)); the main thread is 0.6 ms faster at p50. This run didn't split the causes.

## What the clocks do to these numbers

- **Slow bursts,** in the trial: about every 40 Frames, some 11 in a row run slow in every pass. TAA, the same work every Frame, takes 0.07 to 0.09 ms, then 0.34 to 0.45. More than 5% of the Frames are slow, so the p95 over all Frames measures the slow state.
- **It goes with the memory clock.** `nvidia-smi`, once a second, saw 810 to 7,001 MHz on the walk, seldom the full 14,001, in both runs. In the trial's `meadow`, both windows with everything on stayed at 810 MHz and every Frame was slow.
- **A lighter view can measure slower.** `meadow` takes 2.74 / 3.10 ms in the slow state; the few steady Frames with grass or clouds left out took 1.05 and 0.90.
- **Steady Frames** here are those whose `taa` pass took under 0.15 ms. Even they ran at about 1.7 GHz and half the memory clock, so they are an upper bound of the GPU's cost at full clocks.
- **Nothing was changed** on the driver or the GPU, and nothing in a run lifts the cap ([nature-results-baseline.md](nature-results-baseline.md#high-at-67)). The laptop, which is GPU-bound, is the place for a precise p95.

## Every case

The trial at 45e576f2. GPU Frame, ms, p50 / p95, High unless named. Two rounds, the worse by steady p95; Ultra one round.

| Case | All Frames | Steady Frames | Steady p95 against 2.3 ms |
| --- | --- | --- | --- |
| Exit walk | 2.51 / 4.92 | 2.46 / 3.09 | 34% over |
| `meadow`, standing | 2.77 / 3.14 | none | – |
| `interior`, standing | 2.49 / 4.80 | 2.48 / 3.36 | 46% over |
| `interior`, walking | 2.54 / 4.90 | 2.52 / 3.38 | 47% over |
| `interior`, turning 6° / 90° a second | 2.54 / 4.63, 2.40 / 4.94 | 2.47 / 2.82, 2.26 / 2.96 | 23% / 29% over |
| `close`, standing | 2.57 / 4.94 | 2.55 / 3.47 | 51% over |
| `close`, walking | 2.59 / 4.95 | 2.57 / 3.47 | 51% over |
| `close`, turning 6° / 90° a second | 2.63 / 4.85, 2.51 / 4.97 | 2.55 / 3.06, 2.40 / 3.01 | 33% / 31% over |
| Exit walk at Ultra (100%, trees to 3 km) | 3.83 / 4.74 | 3.83 / 4.43 | Ultra's own 3.5 ms: 27% over |

Ultra keeps the GPU busier, and 1% of its Frames were slow. Its foliage takes 2.0 ms at p50, twice High's.

## What costs the most

The trial at 45e576f2: the walk with one thing left out, against the same launch with everything on. Steady Frames, ms; two rounds where they differ.

| Left out | GPU p50 | GPU p95 | Main thread p50 |
| --- | --- | --- | --- |
| Sun shadows | −0.45 | −0.92, −0.83 | −1.1 |
| Trees past 1 km ([#304](https://github.com/ShyRed/CaelithasEngine/issues/304)) | −0.30, −0.32 | −0.51, −0.68 | −1.4 |
| Clouds | −0.31, −0.30 | −0.50, −0.03 | none |
| Grass, flowers and fallen leaves | −0.06, −0.05 | −0.16, −0.12 | none |
| Contact shadows | none | none | none |

- **The p95 column is uneven** because it hangs on how many whole redraws fall into steady Frames. With their extra time taken out, the walk's steady p95 is 2.63 ms, 2.27 to 2.29 without clouds, and 2.30 to 2.31 without the trees past 1 km.
- **Trees past 1 km** were left out by a segment with Low's reach and every other setting High's. The saving is in the foliage (1.01 to 0.72 ms), and in the far cascades' redraws.
- **Clouds:** the trace is 0.27 of the pass's 0.36 ms.
- **Flowers** can't be left out alone: they are Grass Cards, drawn in the grass passes. N6c-2 measured the cards at about 0.03 ms on a laptop RTX 3070 ([nature-results-grass.md](nature-results-grass.md#n6c-2-flowers-and-debris)).

## Shadows

The trial at 45e576f2. The `shadows` pass, steady Frames, ms, p50 / p95, two rounds:

| | `interior` | `close` |
| --- | --- | --- |
| Standing | 0.44 / 1.32, 0.43 / 1.31 | 0.49 / 1.38, 0.49 / 1.33 |
| Walking | 0.47 / 1.01, 0.47 / 1.36 | 0.52 / 1.12, 0.52 / 1.46 |
| Turning 6° a second | 0.38 / 0.83, 0.38 / 0.71 | 0.42 / 0.85, 0.43 / 0.83 |
| Turning 90° a second | 0.33 / 0.79, 0.37 / 0.83 | 0.40 / 0.85, 0.40 / 0.86 |

- **Whole redraws make the p95, everywhere.** The sun passes the 0.05° hold every 37 Frames, and the three cached cascades then redraw one after another, for about 0.9, 1.0 and 0.3 ms extra. That is 8.1% of the Frames in every window, standing still too, so it is always over the 5% a p95 leaves out. It costs the steady GPU Frame 0.35 to 0.45 ms of p95 on the walk, and 0.8 at `interior` and `close`.
- **At a real sun's speed** the hold would pass every 12 s, and no p95 would see it.
- **[#431](https://github.com/ShyRed/CaelithasEngine/issues/431), scrolling by steps:** at most 0.04 to 0.07 ms a Frame while turning and 0.02 while walking. That is the pass's extra over standing at the same place and heading, in the first second of a slow turn and the first six Frames of a fast one, whole redraws left out.
- **[#412](https://github.com/ShyRed/CaelithasEngine/issues/412), plain far Impostors:** nothing at p50, as only whole redraws draw all of them. At p95 at most what the redraws cost in all, above.
- **Cheaper than either:** redraw less often. Low already holds its coarse cascades up to 0.25° (`ShadowSettings.SunStep`). Low's rule on High would put whole redraws under 5% of the Frames, and the p95 with them, by arithmetic and not measured. High's texels are finer, so its own hold has to be worked out, and the shadows' larger steps need the maintainer's eye. [#407](https://github.com/ShyRed/CaelithasEngine/issues/407), a redraw spread over several Frames, keeps the picture as it is.

## The look

Stills at the four stops at High and Low, the same places in sunlight at High, and a 14 s walk into the forest, all from the engine's own readback, judged by the session against the exit criterion's list. **The maintainer approved them on 2026-12-26,** with the weak spots below named; those are lines in the collecting issues [#247](https://github.com/ShyRed/CaelithasEngine/issues/247) and [#456](https://github.com/ShyRed/CaelithasEngine/issues/456).

| On the list | Seen | Verdict |
| --- | --- | --- |
| A dense meadow with flowers as far as its grass, its colour continuing to the horizon | Dense and full of flowers near the walk. At `meadow` grass and flowers end well short of 100 m, on a line, and smooth green and brown ground follows; the maintainer found that enough | fair |
| Full crowns, branching that reads as the species | Trunks, bark and birch branching hold up close, and the forest's edge is closed now. Spruce tops still read as stacked lumps, and leaf clusters stick to spruce trunks like dark scraps | weak on spruce |
| Distant forest as continuous canopy | Continuous on the far slope | good |
| Contact shadows | Present under grass and roots | fair |
| Cumulus clouds | Read as cumulus; soft, with slightly stepped edges while moving ([#261](https://github.com/ShyRed/CaelithasEngine/issues/261)) | fair |
| No visible aliasing or shimmer in motion | Trunks, leaves and grass hold still. Small bright specks between the leaves change from Frame to Frame ([#353](https://github.com/ShyRed/CaelithasEngine/issues/353)) | one weak spot |

- **Sunlight changes the picture most.** The stops stand in a cloud's shadow by chance ([#446](https://github.com/ShyRed/CaelithasEngine/issues/446)), and there the forest is dim and flat. In the sun the same places show lit patches on the ground, bright trunks and leaves lit through: `edge` 50 minutes later, `interior` 40, `close` 150 and part of `meadow` 60. The clouds drift by the run's own clock, so another run at the same minute can be in shade: `interior` was in one of two.
- **Other weak spots:** buttercups are flat yellow discs; a flower patch on the walk ends on a straight line; the tall shrubs' stems bend into loops, with large leaves close up; a dark, slab-like object stands in the grass at `meadow`.
- **Low** reads as the same meadow and forest. Its clouds are flatter with straight sides, more sky shows through the crowns, and there are fewer shrubs at the forest's edge.

## How it was measured

- **Build:** the NativeAOT player's build, Release, with its cooked Pack. Earlier RTX 5090 baselines ran the JIT build, so main-thread times don't compare; GPU times do.
- **Settings:** Photoreal, TAA, SDR, the default wind, `--output-size 1920x1080`, presents uncapped (`ImmediateKHR`) but held to 60 fps by the driver. NVIDIA driver 617.14.
- **The final run:** a 600-Frame warm-up, then two rounds of 3,000 Frames in one launch, 2.4 minutes. `nvidia-smi` saw a memory clock of 7,001 MHz at the median, from 810 to 14,001.
- **The trial's windows:** the same on the walks (a 300-Frame warm-up before the 1 km pair), 1,800 Frames at `meadow` and 900 in the forest, rounds alternating.
- **N8a's far field was not measured,** and its row of #221 is dropped: `SolidShading` is inside its share on steady Frames.

Earlier RTX 5090 numbers for the same walk: 2.51 / 4.92 ms in the trial, and 2.57 / 3.76 at N4a ([nature-results-baseline.md](nature-results-baseline.md#high-at-67)), before grass blades, clouds, contact shadows and the later trees.
