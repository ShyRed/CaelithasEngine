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
| `Twig.ConiferCompressed64` | 447 ms | 246 ms | 1.8 times: the rest is drawing needles ([#300](https://github.com/ShyRed/CaelithasEngine/issues/300)) |
| `Twig.Broadleaf`, `Birch`, `Conifer` (1024²) | 2.51, 2.22, 3.00 s | 1.30, 1.29, 2.32 s | |
| `Leaf.Broadleaf`, `Birch` (1024²) | 1.11, 0.99 s | 0.46, 0.48 s | [#301](https://github.com/ShyRed/CaelithasEngine/issues/301) holds the next gain |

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
