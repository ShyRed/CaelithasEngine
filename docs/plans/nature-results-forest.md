# Nature foundation results: the forest from outside

How the sample's forest looks from the meadow, after N7c ([nature-results-trees.md](nature-results-trees.md#n7c-the-samples-forest-by-context)) left two gaps: the spruces' tops ([#275](https://github.com/ShyRed/CaelithasEngine/issues/275)) and the bare trunks at the edge ([#274](https://github.com/ShyRed/CaelithasEngine/issues/274), open).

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
