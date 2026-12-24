# Nature foundation results: savings beside the trees and the ground

What the work after the half terrain grid, the cheaper shadows and the cheaper trees ([nature-results-igpu-slices.md](nature-results-igpu-slices.md)) took off Low on an AMD integrated GPU (RDNA 2, two compute units), towards 33.3 ms p95 at 1280 × 720 output ([#205](https://github.com/ShyRed/CaelithasEngine/issues/205)).

**How it was measured:** 2026-12-24, by the settings of [nature-results-igpu.md](nature-results-igpu.md#how-it-was-measured), at 54c03aa2 and the change in one launch of one build, in alternating segments. ms. Each table compares only within itself.

## TAA

TAA at a Render Scale of 50% resolves by blocks of 2 × 2 output pixels ([temporal-aa.md](../design/temporal-aa.md#the-two-passes)). The picture is the same.

GPU Frame, p50 / p95 / p99 / max, 6 s windows, two rounds that agree within 0.1 at p50 (round 1 shown):

| Place | Before | After |
| --- | --- | --- |
| `edge` | 27.0 / 28.4 / 29.0 / 31.7 | **23.9 / 24.3 / 26.0 / 28.6** |
| `edge`, walking | 28.4 / 30.8 / 33.0 / 33.0 ¹ | **25.3 / 27.3 / 30.1 / 38.5** ¹ |
| `interior` | 38.3 / 41.3 / 43.7 / 43.8 | **35.1 / 38.1 / 40.3 / 41.3** |
| `close` | 40.2 / 43.8 / 45.9 / 46.4 | **37.3 / 40.5 / 42.4 / 43.0** |
| `meadow` | 21.2 / 21.5 / 22.0 / 23.3 | **18.3 / 18.6 / 19.0 / 20.3** |

¹ One Frame of a walk is its max: 41.3 before and 39.0 after in round 2.

The `taa` pass went from 4.6 to 1.6 ms at every place, whatever is in view. `taa sharpen` stays at 0.8.

**Where the 4.6 ms went.** Variants of the pass at `meadow`, 1 s windows, one launch:

| Variant | `taa` | |
| --- | --- | --- |
| As it was | 4.6 | |
| No 3 × 3 moments (no clip box) | 2.2 | Shows the cost: the clip box is what keeps ghosts out |
| One history sample instead of Catmull-Rom's 16 loads | 3.4 | Softer in motion |
| Five-tap Catmull-Rom | 4.0 | Slightly softer |
| 3 × 3 colours loaded once a group, in group-shared memory | 4.2 | Same picture |
| 3 × 3 loads not repeated for the sample itself | 4.5 | Same picture |
| No moments, one sample | 1.5 | The floor of the pass |

So the arithmetic of the moments bounds it, not the texture reads that [lever 7](../research/nature-igpu-levers.md#2-the-levers) blamed. At 50% the four pixels of a block share their nine samples, so a thread a block does that arithmetic once instead of four times, and the full history filter can stay. A cheaper filter on top would save little and soften the picture: not taken.

**The same picture, but for roundings.** `TemporalAaTests` compares the two resolves after Frames of a turning camera before a tree. Over 29 Frames the mean difference was 0.00002 on the RTX 5090 and 0.00004 on the integrated GPU, of a range of 0 to 1, with at most two pixels past 0.01. Clips of `edge` and `close` standing, walking, strafing and turning are as sharp and as steady as before: the mean second difference between Frames moved by at most 0.06 of 255.
