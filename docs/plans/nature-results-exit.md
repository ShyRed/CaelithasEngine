# Nature foundation results: a trial of the exit run

Status: **a trial, not the final exit** · Where High stands on the RTX 5090 against the cost half of the [exit criterion](nature-foundation.md#exit-criterion), measured on 2026-12-25 at 45e576f2 for [#221](https://github.com/ShyRed/CaelithasEngine/issues/221). N11 still owes the laptop RTX 3070 (115 W), the HDR checklist and the maintainer's approval of the stops. Low on the integrated GPU is in [nature-results-igpu-final.md](nature-results-igpu-final.md).

**Since this trial (maintainer, 2026-12-25):** the laptop alone decides whether High is fast enough, and 2.3 ms stays only a tripwire. The miss below is therefore recorded and doesn't hold up the exit.

**In short:** High misses 2.3 ms p95. The exit walk takes 2.5 / 4.9 ms, p50 / p95. Two things make that tail, and neither is the picture's ordinary cost:

1. **The GPU's clocks.** The driver's 60 fps cap leaves the GPU idle for most of a Frame, and in 15 to 18% of the walk's Frames every pass is slow at once. On the other, **steady** Frames the walk takes 2.45 / 3.0 to 3.1 ms: still 30 to 34% over at p95, and 7% at p50.
2. **Whole redraws of the shadow cascades.** The sample's sun runs at 20 times real speed, so three Frames of every 37 redraw a cascade whole. Without their extra time the steady p95 would be 2.63 ms (worked out from the recorded Frames).

## The exit walk

`--stop edge`, W and Shift held, High at 67% to 1920 × 1080, two rounds of 3,000 Frames in one launch. ms, p50 / p95; both rounds where they differ. **Bold** is over the share, at the statistic the [tripwire](../research/nature-tripwires.md#pass-shares-of-highs-23-ms) checks.

| Group | Share | All Frames | Steady Frames |
| --- | --- | --- | --- |
| **GPU Frame** | 2.3 p95 | 2.51 / **4.92**, 2.49 / **4.91** | 2.46 / **3.09**, 2.45 / **2.98** |
| shadows | 0.45 p95 | 0.41 / **1.07**, 0.40 / **1.09** | 0.39 / **1.08**, 0.39 / **1.04** |
| foliage | 0.70 p95 | 1.04 / **1.65**, 1.03 / **1.62** | 1.02 / **1.06** |
| clouds | 0.15 p50 | **0.36** / 0.50 | **0.34** / 0.40 |
| grass | 0.30 p95 | 0.22 / **0.36** | 0.19 / 0.30 |
| early draw | 0.20 p95 | 0.17 / **0.73** | 0.16 / 0.20 |
| solid shading | 0.20 p95 | 0.11 / **0.38** | 0.10 / 0.13 |
| sky | 0.12 p50 | 0.10 / 0.23 | 0.10 / 0.11 |
| TAA | 0.20 p50 | 0.09 / 0.45 | 0.09 / 0.09 |
| post | 0.10 p50 | 0.07 / 0.16 | 0.07 / 0.07 |
| GTAO | 0.03 p50 | 0.02 / 0.04 | 0.02 / 0.02 |
| contact shadows | 0.05 p50 | 0.01 / 0.01 | 0.01 / 0.01 |
| main thread | – | 2.3 / 2.8 to 2.9 | |

It repeats: three launches gave 2.48 to 2.51 ms p50 and 4.82 to 4.92 p95 over all Frames.

## What the clocks do to these numbers

- **Slow bursts.** About every 40 Frames, some 11 in a row run slow in every pass. TAA, the same work every Frame, takes 0.07 to 0.09 ms, then 0.34 to 0.45. More than 5% of the Frames are slow, so the p95 over all Frames measures the slow state.
- **It goes with the memory clock.** `nvidia-smi`, once a second, saw 810 to 7,001 MHz on the walk, seldom the full 14,001. At `meadow`, both windows with everything on stayed at 810 MHz and every Frame was slow.
- **A lighter view can measure slower.** `meadow` takes 2.74 / 3.10 ms in the slow state; the few steady Frames with grass or clouds left out took 1.05 and 0.90.
- **Steady Frames** here are those whose `taa` pass took under 0.15 ms. Even they ran at about 1.7 GHz and half the memory clock, so they are an upper bound of the GPU's cost at full clocks.
- **Nothing was changed** on the driver or the GPU, and nothing in a run lifts the cap ([nature-results-baseline.md](nature-results-baseline.md#high-at-67)). The laptop, which is GPU-bound, is the place for a precise p95.

## Every case

GPU Frame, ms, p50 / p95, High unless named. Two rounds, the worse by steady p95; Ultra one round.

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

The walk with one thing left out, against the same launch with everything on. Steady Frames, ms; two rounds where they differ.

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

The `shadows` pass, steady Frames, ms, p50 / p95, two rounds:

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

Stills at the four stops and two clips, 12 s across the meadow and 14 s into the forest, from the engine's own readback, judged by the session against the exit criterion's list. The maintainer has not judged them.

| On the list | Seen | Verdict |
| --- | --- | --- |
| A dense meadow with flowers to 100 m, its colour continuing to the horizon | Dense and full of flowers near the walk; at `meadow` the heads end where the grass does, well short of 100 m, and plain green and brown ground follows | weak |
| Full crowns, branching that reads as the species | Trunks, bark and birch branching hold up close. Spruce tops look like stacked lumps on a pole ([#275](https://github.com/ShyRed/CaelithasEngine/issues/275)), and spruce twigs on the trunks like dark smudges | weak on spruce |
| Distant forest as continuous canopy | Continuous on the far slope, and even | good |
| Contact shadows | Present under grass and roots, hard to see in so dark a picture | fair |
| Cumulus clouds | Read as cumulus; soft, with stepped edges while moving ([#261](https://github.com/ShyRed/CaelithasEngine/issues/261)) and a small bright fleck inside one at `meadow` | fair |
| No visible aliasing or shimmer in motion | Trunks, leaves and grass hold still. Single bright sky pixels in the canopy's gaps come and go from Frame to Frame ([#353](https://github.com/ShyRed/CaelithasEngine/issues/353)) | one weak spot |

Off the list, and the first thing one sees: **it is dark.** The meadow and above all the forest's edge sink towards black under a bright sky, and inside the forest no patches of sunlight show on the ground ([#248](https://github.com/ShyRed/CaelithasEngine/issues/248), [#274](https://github.com/ShyRed/CaelithasEngine/issues/274)). A cloud's shadow over the stops and the exposure were the causes, and the exposure is fixed since: [the exposure](nature-results-sky.md#the-exposure). The buttercups read as flat yellow discs from a few metres on.

## What this means for the exit

Risk 4 ([nature-foundation-risks.md](nature-foundation-risks.md)) asks for a descope with the maintainer when p95 is over by more than 15%, and it is on either count. Its order starts with the clouds, and ends with contact shadows and grass. These numbers suggest another one:

1. **The cascades' whole redraws**, by a longer hold at High or by #407: about 0.4 ms of p95 on the walk, 0.8 in the forest.
2. **The trees past 1 km** (#304): 0.3 ms in every Frame, and 1.4 ms of main thread. It needs the maintainer's eye on the seam.
3. **The clouds' trace:** 0.3 ms with the flat layer in its place at most, at a visible cost.
4. **Not worth a descope:** contact shadows and the grass's reach, which save next to nothing here.

The first two together come to about 2.3 ms on steady Frames: at the bar, with no room. The bar also needs a rule for the clocks: over all Frames, nothing left out here brought the walk's p95 under 4.3 ms while the cap holds, as the slow state sets it.

## How it was measured

- **Build:** the NativeAOT player's build, Release, with its cooked Pack. Earlier RTX 5090 baselines ran the JIT build, so main-thread times don't compare; GPU times do.
- **Settings:** Photoreal, TAA, SDR, the default wind, `--output-size 1920x1080`, presents uncapped (`ImmediateKHR`) but held to 60 fps by the driver. NVIDIA driver 617.14.
- **Windows:** a 600-Frame warm-up, then 3,000 Frames a segment on the walks (300 before the 1 km pair), 1,800 at `meadow` and 900 in the forest, rounds alternating.
- **N8a's far field was not measured.** It needs builds of two old commits, and `SolidShading` is inside its share on steady Frames (0.13 of 0.20 ms p95); it is over on all Frames only through the clocks, like every pass. The slow state also hides a difference of 0.02 to 0.09 ms. Proposed: drop that row of #221.
- **Holds:** five, 32 minutes in all: 1 for the stills, 2 for the exit walk, 10 for the parts left out, 11 for `meadow`, Ultra and the 1 km reach, 8 for the shadows.

Earlier RTX 5090 numbers for the same walk: 2.57 / 3.76 ms at N4a ([nature-results-baseline.md](nature-results-baseline.md#high-at-67)), before grass blades, clouds, contact shadows and the later trees.
