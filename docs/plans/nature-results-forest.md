# Nature foundation results: the forest from outside

How the sample's forest looks from the meadow, after N7c ([nature-results-trees.md](nature-results-trees.md#n7c-the-samples-forest-by-context)) left two gaps: the spruces' tops ([#275](https://github.com/ShyRed/CaelithasEngine/issues/275)) and the bare trunks at the edge ([#274](https://github.com/ShyRed/CaelithasEngine/issues/274)).

## Spruce tops

**Result:** Built (#275; [research and Reference Set](../research/nature-spruce-tops.md), [flora-generators.md](../design/flora-generators.md#trees)). From about 90 to 290 m the spruces read as dense spires, at High and at Low, in shade and in the sun, instead of tufts on bare poles.

- **Cause:** open-grown and edge spruces had no limb left between 75% and 85% of the height. Young whorls shade each other, fall under the shedding threshold and never come back. Stand-grown ones kept their whorls but were too slim. #275 supposed gaps between whorls and short limbs.
- **Fix:** `KeptTop`, `TopVigour` and `Shoulder` in the `TreeRecipe`, set for the spruce only. Tree Generator Version 7, Look Revision 4. Beech and birch keep their skeletons and pictures.
- **Outline's width** in each twentieth of the height below the tip, over the height (four Seeds):

  | Crown | 0 to 5% | 5 to 10% | 10 to 15% | 15 to 20% | 20 to 25% | 25 to 30% |
  | --- | --- | --- | --- | --- | --- | --- |
  | Photographs (7) | 0.02–0.10 | 0.08–0.20 | 0.13–0.26 | 0.16–0.30 | 0.17–0.33 | – |
  | Open, before | 0.01 | 0.03 | 0.04 | 0.01 | 0.01 | 0.07 |
  | Open | 0.02 | 0.05 | 0.12 | 0.16 | 0.15 | 0.19 |
  | Edge, before | 0.02 | 0.05 | 0.06 | 0.02 | 0.01 | 0.04 |
  | Edge | 0.03 | 0.06 | 0.12 | 0.17 | 0.18 | 0.20 |
  | Interior, before | 0.03 | 0.06 | 0.09 | 0.10 | 0.11 | 0.12 |
  | Interior | 0.04 | 0.07 | 0.12 | 0.17 | 0.18 | 0.18 |

- **What else moved:** the stand-grown tree's upper half is over half as wide again. Its live crown stays within 0.62 to 0.75 of the height, and the branch targets hold.

**Cost** against be28f645, 1920 × 1080 output, Photoreal, TAA, two alternating rounds of 600 Frames, GPU Frame p50 / p95 in ms, means of two:

| Place | High, RTX 5090, before | After | Low, AMD integrated GPU, before | After |
| --- | --- | --- | --- | --- |
| `edge` | 2.05 / 4.38 | 2.04 / 4.38 | 35.78 / 36.60 | 35.82 / 36.68 |
| `edge`, walking | 2.09 / 4.52 | 2.09 / 5.08 | 36.89 / 39.72 | 36.95 / 39.82 |
| `close`, turning 12° a second | 2.67 / 4.81 | 2.66 / 4.69 | 34.85 / 40.93 | 34.91 / 40.99 |

- **Low costs at most 0.07 ms more at p50 and 0.11 at p95.** These runs are at 1080p; Low's 33.3 ms target is for 1280 × 720, where the same places take about 25 to 32 ms, so compare the columns, not the target.
- **High shows no difference.** The walk's higher p95 is in no pass: each is level, and the mean GPU Frame is lower (2.61 against 2.78 ms). The driver's 60 fps cap lets that GPU's clock wander between 1.6 and 1.9 GHz, so its p95 says little.
- **Memory and the number of meshes** are unchanged: the budgets and the leaf area are the same, and nine tree variants stay nine.
- **Generation:** 26.6 ms per spruce against 25.6 (Bench `Tree.Conifer`, five alternating runs; the 4% is under its threshold of three noise floors); beech and birch as before.

**Weak spots:** close up, the tip ends in a small round tuft, not a point, as the last leaf card is as wide as those below it. Stand-grown trees show their whorls as even plates. Open trees' tops are thinner than the photographs' (the outline is 50 to 75% filled, 52 to 87% there).

## The edge

**Result:** Built for Medium, High and Ultra (#274; [Reference Set and rule](../research/nature-forest-edge.md)). From the meadow, leaves reach the ground where a band of bare trunks stood. **Low still shows the band** ([#458](https://github.com/ShyRed/CaelithasEngine/issues/458)).

- **What closes it:** edge beeches whose crowns start at 0.1 of their height, about 20 young beeches and about 120 tall shrubs per 100 m. They draw the shrubs' and an edge beech's meshes at other scales, so the forest has no more meshes or Impostors than before. No tree, shrub or rock before them moved.
- **Lit leaves in the second tenth of the wall's height** (photographs 48 to 83%): High in a cloud's shadow 24% to 77%, High in the sun 12% to 59%, Low 30% to 29%.
- **Left out:** young spruces, bare poles at that scale ([#456](https://github.com/ShyRed/CaelithasEngine/issues/456)), and lower birch crowns, which broke the birches' tops into flat fans. The birches were what had helped Low.

**Cost**, GPU Frame p50 / p95 in ms, 1920 × 1080 output at High, 1280 × 720 at Low:

| Place | Before | After |
| --- | --- | --- |
| High, RTX 5090, `edge` | 2.04 / 4.14 | 2.15 / 4.34 |
| High, `edge`, walking | 2.18 / 4.42 | 2.07 / 4.40 |
| High, right in front of the shrubs | 2.55 / 3.71 | 2.69 / 3.93 |
| Low, AMD integrated GPU, `close` turning 60° a second | 26.48 / 32.28 | 26.23 / 32.19 |

- **High** is the mean of two rounds of a version with half as many young trees again (spruces too), and all edge crowns lowered. It was not measured again without them.
- **Low** is the median of three alternating rounds of the final version, and level.
- **Why Low goes without the shrubs:** with them the same turn took 33.0 ms p95 against 32.6 (medians of five), of 33.3.
- **Cold start** on the RTX 5090 with an empty cache: 24.8 and 24.4 s before, 24.5 and 24.3 s after, on that earlier version.

**Weak spots** (#456): young beeches are paler than the trees behind them in a cloud's shadow; the tall shrubs' leaves are too large close up and too bright in shade; the ground under them is bare. At Low the lower beech crowns show a few more bare limbs.
