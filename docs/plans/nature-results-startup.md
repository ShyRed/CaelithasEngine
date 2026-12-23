# Nature foundation results: the forest's start-up

What the slices after PC2 ([nature-results-progressive.md](nature-results-progressive.md)) built and measured to draw the first trees sooner after Play: [#219](https://github.com/ShyRed/CaelithasEngine/issues/219) (first trees, 1 s cold and 0.5 s warm) and [#218](https://github.com/ShyRed/CaelithasEngine/issues/218) (Visible, 3 s cold).

## Near forest ahead of far terrain

A start-up slice for [#219](https://github.com/ShyRed/CaelithasEngine/issues/219) and [#218](https://github.com/ShyRed/CaelithasEngine/issues/218) ([#295](https://github.com/ShyRed/CaelithasEngine/pull/295)). PC2's second-round order never took effect: Surface Chunks counted against the threads the kept ones leave, so once the terrain filled the pool the forest's plan waited for terrain complete ([threading.md](../design/threading.md)). With that fixed, the near Nodes' builds and their 64² rungs take shared threads ahead of far Surface Chunks, capped at three near builds and two coarse rungs at once.

On the laptop at 1920 × 1080, High, Render Scale 67%, Photoreal, TAA, SDR, `--measure 0:` from Play, alternating launches, 4 cold and 3 warm a side; medians with their ranges:

| | Before, cold / warm | After, cold / warm | Bar |
| --- | --- | --- | --- |
| First trees drawn | 3.27 s (3.04–3.40) / 2.04 s (1.99–2.13) | 2.91 s (2.87–2.98) / 0.93 s (0.83–1.07) | ≤ 1 s / ≤ 0.5 s: missed |
| Visible (near) | 4.13 s / 2.35 s | 3.99 s / 2.47 s | ≤ 3 s cold: missed |
| Settled | 40.6 s / 17.0 s | 39.8 s / 17.1 s | no worse: met |
| Terrain complete | 2.14 s (2.00–2.18) / 1.86 s (1.74–1.93) | 2.48 s (2.39–2.50) / 2.31 s (2.14–2.40) | ≤ 15 s / ≤ 2.5 s |

- **The terrain bar moved:** the maintainer accepted the slower terrain for trees about a second sooner and relaxed risk 12's warm bar from 2 s to 2.5 s on 2026-12-22.
- **The 64² tree rungs now set both forest bars:** a leaves rung takes 1.8 to 4.0 s cold in the game, and cold Visible lands just after the last one ([#293](https://github.com/ShyRed/CaelithasEngine/issues/293), [#294](https://github.com/ShyRed/CaelithasEngine/issues/294)).
- Settled stills match main within main's own run-to-run noise.

## A cheaper Leaf Generator at 64²

**Result:** Built ([#293](https://github.com/ShyRed/CaelithasEngine/issues/293)). Cold, the first trees draw 1.9 s sooner and Visible comes 1.0 s sooner. Both bars are still missed, by 0.14 s and 0.2 s.

A species' 64² leaves rung drew sixteen leaves of 16 × 16 texels, but worked out each in full detail first. One thread, warm, before the change:

| 64² atlas of 16 leaves | Broadleaf | Birch | Conifer |
| --- | --- | --- | --- |
| Outline and its margin, worked out twice | 125 ms | 127 ms | 120 ms |
| Veinlets: placing the sources | 66 ms | 62 ms | none |
| Veinlets: growing | 355 ms | 178 ms | none |
| Drawing the texels, with its set-up | 132 ms | 87 ms | 29 ms |
| **Leaf Generator** | **684 ms** | **467 ms** | **151 ms** |

The first run in a process took at most about a fifth longer, so JIT was not the cause.

**What changed,** each doing the same arithmetic on fewer inputs, so no output byte moves:

- **Veinlets:** nodes are only ever added, so a source remembers its nearest node and its neighbours and reads only the nodes added since the last step.
- **Margin:** the outline's constructor no longer works out a margin that the veins always replaced, and the check for loops reads four segments at once.
- **Raster:** each vein and outline segment goes to the few texels it can change. Before, each texel at 64² tested about half of the leaf's segments.
- **Twig bake:** a small triangle tests only the samples inside its box; most needles at 64² hold none.

**Exactness:** SHA-256 of every map and leaf shape matches for 688 cases: the sample's leaves and twigs at 64² to 1024² with several Seeds, the compressed 64² rungs, flower heads, and 400 random Recipes. They also match with AVX2 off and with all hardware intrinsics off. No Look Revision or golden changed.

**Bench** on the laptop RTX 3070 (115 W)'s CPU, one thread, medians of three alternating runs a side:

| | Before | After | |
| --- | --- | --- | --- |
| `Twig.BroadleafCompressed64` | 710 ms | 219 ms | 3.2 times faster |
| `Twig.BirchCompressed64` | 485 ms | 131 ms | 3.7 times |
| `Twig.ConiferCompressed64` | 447 ms | 246 ms | 1.8 times: the rest is drawing needles ([below](#cheaper-needles-and-vein-distances)) |
| `Twig.Broadleaf`, `Birch`, `Conifer` (1024²) | 2.51, 2.22, 3.00 s | 1.30, 1.29, 2.32 s | |
| `Leaf.Broadleaf`, `Birch` (1024²) | 1.11, 0.99 s | 0.46, 0.48 s | [below](#cheaper-needles-and-vein-distances) for the next gain |

The `Twig.*Compressed64` cases are new: they run the species' own rungs, which the stock templates' `Material.*Compressed64` cases missed.

**Start-up,** by the method above; medians with their ranges:

| | Before, cold / warm | After, cold / warm | Bar |
| --- | --- | --- | --- |
| First trees drawn | 3.06 s (2.71–3.21) / 1.03 s (0.82–1.09) | **1.14 s** (1.11–1.16) / 0.97 s (0.91–0.97) | ≤ 1 s / ≤ 0.5 s: missed |
| Visible (near) | 4.22 s (4.05–4.43) / 2.45 s (2.30–2.54) | **3.20 s** (2.85–3.26) / 2.24 s (2.22–2.41) | ≤ 3 s cold: missed |
| Settled | 40.5 s / 17.1 s | 40.4 s / 17.2 s | no worse: met |
| Terrain complete | 2.48 s (2.34–2.57) / 2.30 s (2.15–2.37) | 2.95 s (2.67–3.04) / 2.10 s (2.09–2.26) | ≤ 15 s / ≤ 2.5 s: met |

- **Cold Visible now lands with Placed:** in every cold run after the change, the two came at the same moment, so the near Nodes' placement sets it and no longer the leaves rungs.
- **Cold terrain completes about 0.5 s later,** well inside its bar. Why was not measured.
- **Warm is unchanged** within its spread, as the Asset Cache already holds the rungs.
- The first warm set overlapped another job on the machine and was discarded; the table shows its repeat.

## Cheaper needles and vein distances

**Result:** Built ([#300](https://github.com/ShyRed/CaelithasEngine/issues/300), [#301](https://github.com/ShyRed/CaelithasEngine/issues/301)). The conifer's 64² rung takes half as long, and a 1024² leaf atlas about half as long for the broadleaf and the birch. No output byte moves. Cold start-up did not get better: the first trees draw at the same time, and Visible and complete terrain measured about 0.3 s later, unexplained.

- **Needles:** they don't droop, so they skip the bend's sines and cosines and share one set of normals. When leaves drop and a cell is drawn again, a triangle that touched no sample the first time is skipped. The cells share one vertex list.
- **Vein distances:** the coarse table behind the blade's bulges tested every midrib and secondary segment at each point. Now each tile of 8 × 8 points first picks the segments that can be nearest anywhere in it: 229 ms became 30 ms for the broadleaf's sixteen leaves.
- **Tried and dropped:** skipping a whole needle when no sample lies inside it. Most needles hold one even at 64², so the test cost more than it saved.
- **What is left of the conifer's rung** is mostly the first drawing, about a third of the bake. Making it cheaper needs a rasteriser of its own for needles.

**Exactness:** as above, for the same 688 cases and 206 more: conifer twigs at 64² to 2048², 160 random twig Recipes, and edge cases of both. All match with AVX2 off and with all hardware intrinsics off too.

**Bench,** by the method above:

| | Before | After | |
| --- | --- | --- | --- |
| `Twig.ConiferCompressed64` | 251 ms | 124 ms | 2.0 times faster |
| `Twig.BroadleafCompressed64`, `BirchCompressed64` | 220, 131 ms | 220, 131 ms | unchanged |
| `Leaf.Broadleaf`, `Birch` (1024²) | 465, 484 ms | 271, 239 ms | 1.7 and 2.0 times |
| `Twig.Broadleaf`, `Birch`, `Conifer` (1024²) | 1.37, 1.38, 2.37 s | 1.12, 1.05, 2.10 s | |

**Start-up,** by the method above, cold only, 4 launches a side; medians with their ranges:

| | Before | After | Bar |
| --- | --- | --- | --- |
| First trees drawn | 1.13 s (1.08–1.15) | 1.13 s (1.09–1.79) | ≤ 1 s: missed |
| Visible (near) | 2.86 s (2.79–2.94) | 3.12 s (3.07–3.35) | ≤ 3 s: met before, missed after |
| Settled | 41.9 s (41.7–42.8) | 42.6 s (42.0–42.9) | within the runs' spread |
| Terrain complete | 2.52 s (2.47–2.57) | 2.83 s (2.72–3.03) | ≤ 15 s: met |

- **In this set, Visible and complete terrain were later in every run after the change** than in any before it, with "before" always first in each pair. Visible still lands with Placed. The terrain slowed the same way in the slice above.
- **With the order swapped, the sides did not separate.** Four more cold launches, every Generation job traced: 2.37 s (before), 3.01 and 2.90 s (after), then 2.95 s (before) to complete terrain.
- **Scheduling is ruled out.** Every launch ran the same jobs on ten busy threads, with never more than two coarse rungs at once, and the fine maps started only as the last Surface Chunks finished. What differed was the time per Surface Chunk: 13.8 ms on average in the fast launch, 18.0 to 18.5 ms in the others.
- **The slip is unexplained.** That time falls in steps, about 22, 15 and, in the fast launch only, 9 ms. Tiered JIT compilation swapping in faster code at different moments is a likely cause, not proven. A NativeAOT build has no JIT: [measured below](#the-cold-start-in-the-nativeaot-build), where #309 shows no slip.
- **The maintainer accepted the possible 0.3 s cold slip** on 2026-12-22.
- **Another day, another level:** "before" is the slice above's "after" code, which measured 3.20 s for Visible then. Compare only runs of one set.

## The cold start in the NativeAOT build

**Result:** Measured ([#310](https://github.com/ShyRed/CaelithasEngine/issues/310)). In the NativeAOT build the first trees draw at 0.2 s and Visible at 2.0 s, so both bars are met. The JIT build of the same commit misses or only just meets them, as before. #309's slip did not show in NativeAOT. The NativeAOT game failed to start about half the time, fixed since ([#317](https://github.com/ShyRed/CaelithasEngine/issues/317)).

**Method,** as above: 1920 × 1080 (`--output-size`), High, Render Scale 67%, Photoreal, TAA, SDR, `--measure 0:` from Play, cold (`--rebuild-cache`), one launch at a time on a laptop RTX 3070 (115 W). Four launches a side that started; medians with their ranges. The builds are the nightly's NativeAOT publish for win-x64 of `a06ca13` (#309's merge), its parent `80e01ee` and `cce81c9` (main), each with its own cooked Pack beside the executable and checked with one `--screenshot`, plus the JIT Release build of `cce81c9`. The plan was four rounds that put each side first once (ABDC, BCAD, CDBA, DACB). Only launches that started count, and missing cells were filled by repeating at once, so the order is balanced only in round 1: the repeats ran in the order C D B C D C.

| Cold, from Play | JIT `cce81c9` | NativeAOT `cce81c9` | NativeAOT `80e01ee` (before #309) | NativeAOT `a06ca13` (after #309) | Bar |
| --- | --- | --- | --- | --- | --- |
| First trees drawn | 1.05 s (1.02–1.14) | 0.21 s (0.17–0.22) | 0.20 s (0.18–0.23) | 0.19 s (0.16–0.21) | ≤ 1 s |
| Visible (near) | 3.08 s (2.72–3.30) | 1.96 s (1.72–2.01) | 2.02 s (1.76–2.06) | 2.00 s (1.69–2.02) | ≤ 3 s |
| Terrain complete | 2.82 s (2.37–2.97) | 1.68 s (1.50–1.69) | 1.71 s (1.52–1.74) | 1.70 s (1.47–1.71) | ≤ 15 s |
| Settled | 41.9 s (39.1–42.1) | 44.6 s (41.2–47.8) | 47.9 s (42.1–47.9) | 47.7 s (41.6–47.9) | no worse |

- **Today's main in NativeAOT:** first trees 0.21 s, Visible 1.96 s and terrain complete 1.68 s: all three bars met, Visible by a second.
- **The JIT build in the same session:** 1.05 s, 3.08 s and 2.82 s. First trees miss by 0.05 s, and Visible sits on the bar with a range of 2.72 to 3.30 s, as in the sets above (1.13 s, 3.12 s). NativeAOT is 0.8 s sooner to the first trees, 1.1 s to Visible and 1.1 s to complete terrain.
- **#309's slip:** NativeAOT before and after #309 differ by less than their own ranges (Visible 2.02 and 2.00 s, terrain 1.71 and 1.70 s). **No slip is shown** in NativeAOT. That is not proof of none: four launches a side cannot see 0.1 s. The JIT build was not run on both sides here.
- **Settled** came in two groups in NativeAOT: 41 to 42 s in four launches and 47.6 to 47.9 s in the other eight, the first group also 0.2 to 0.3 s sooner to Visible. The JIT build took 39 to 42 s. The split follows no side and is unexplained ([#319](https://github.com/ShyRed/CaelithasEngine/issues/319)). If the "no worse" bar for Settled is measured on NativeAOT, the slower group misses it by about 6 s.
- **The Pipeline Cache** started from 0 stored bytes in all 22 launches that reached the renderer, as `--rebuild-cache` skips reading it. A cold start here therefore includes the driver's first pipeline builds, as a player's very first start does; a player's later starts will not.
- **A launch that did not start measures nothing:** the NativeAOT build did not find Slang's native library in 6 of 12 planned launches and 13 of 19 repeats ([#317](https://github.com/ShyRed/CaelithasEngine/issues/317)). Every number above comes from a launch that started. The JIT build started in 6 of 6.

**For #218 and #219:** the NativeAOT build meets both bars with room (first trees 0.2 s, Visible 2.0 s); the JIT build misses or just meets them. **Decided by the maintainer on 2026-12-22:** the bars count on the NativeAOT build, as it is what players get, and the JIT build stays a development figure. #218 and #219 are closed. #317, which kept the build from starting reliably, is fixed ([#321](https://github.com/ShyRed/CaelithasEngine/pull/321)). The warm bars are met too: [below](#the-warm-start-in-the-nativeaot-build).

## The warm start in the NativeAOT build

**Result:** Measured ([#322](https://github.com/ShyRed/CaelithasEngine/issues/322)). Warm, the NativeAOT build draws its first trees at 0.16 s and completes the terrain at 1.01 s, so both warm bars are met with room.

**Method:** the cold set's settings, on the same laptop, on 2026-12-23. One NativeAOT build of `81c234b` (main), with its cooked Pack beside it. One launch filled the caches and was thrown away, then four warm launches ran one at a time. All five started. Each warm launch began with a Pipeline Cache of 88 MB. A separate `--screenshot` at the forest's edge in daylight drew the scene in full.

| Warm, from Play | NativeAOT `81c234b` | Bar |
| --- | --- | --- |
| First trees drawn | 0.16 s (0.14–0.19) | ≤ 0.5 s: met |
| Terrain complete | 1.01 s (1.00–1.03) | ≤ 2.5 s: met |
| Visible (near) | 1.20 s (1.19–1.24) | none |
| Settled | 19.8 s (19.7–19.8) | no worse |

No JIT build ran beside it, so this shows no gain or loss against JIT. Settled has no earlier warm NativeAOT figure to compare with.

## Why Settled takes longer cold

From 18 cold launches of `81c234b` on 2026-12-23, most with every Generation job traced:

- **NativeAOT misses "no worse":** about 48 s against JIT's 41 s. The same 8 threads do the same jobs, but far Nodes take about 40% more CPU cycles. Building for x86-64-v3 wins back only 0.5 s and would drop older CPUs ([#349](https://github.com/ShyRed/CaelithasEngine/issues/349)).
- **Finishing the Impostors** takes about half the CPU from Generation for half a minute ([#348](https://github.com/ShyRed/CaelithasEngine/issues/348)).
- **The two groups are still unexplained.** The 41 s group did not come back. The two quickest launches, 43.8 and 46.1 s, were the only ones with the window in front, but each was also its session's first ([#319](https://github.com/ShyRed/CaelithasEngine/issues/319) has what is ruled out).
