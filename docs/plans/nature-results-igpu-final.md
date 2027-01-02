# Nature foundation results: Low on the integrated GPU, the final run

Where Low stands on an AMD integrated GPU (RDNA 2, two compute units) at afc26d08, against 33.3 ms p95 at 1280 × 720 output ([#205](https://github.com/ShyRed/CaelithasEngine/issues/205)). Measured on 2026-12-25 with the NativeAOT player's build. **Low counts as reached** (the maintainer, 2026-12-26), a start inside the forest left out.

**In short:** every place in the final list meets the target at p95, Photoreal and Anime, with one on the line: a fast turn at `close` has nine of ten rounds under it, at a median of 32.6, and one over it by 0.04 ms. The 60 s walk through the forest, the number #205 began with, went from 96.4 ms p95 to 30.0. A start inside the forest misses for its first five seconds, as known; the game itself starts at the meadow.

## Every place

GPU Frame, ms, p50 / p95, the worse of two rounds by p95. **Bold** misses the target. The first two columns are earlier commits by the same settings: the first measurement ([nature-results-igpu.md](nature-results-igpu.md#where-low-stands)), and 67c66416, before foliage was placed once an instance ([nature-results-igpu-savings.md](nature-results-igpu-savings.md#foliage-placed-once-an-instance)).

| Place, state | 2026-12-24 | 67c66416 | **Final, afc26d08** | Room at p95 |
| --- | --- | --- | --- | --- |
| `coast` | 23.5 / 23.8 | 12.8 / 13.3 | 13.5 / 13.9 | 19.4 |
| `orbit` | 32.9 / 33.1 | 17.4 / 17.7 | 17.6 / 17.9 | 15.4 |
| `meadow` | 31.1 / **41.0** | 17.7 / 18.0 | 18.5 / 18.8 | 14.5 |
| First 20 s after Play | 30.6 / **40.2** | 17.2 / 24.3 | 17.9 / 25.0 | 8.3 |
| `edge` | 46.7 / **73.6** | 23.6 / 24.0 | 24.5 / 25.1 | 8.2 |
| `edge`, walking | 51.8 / **78.4** | 24.2 / 25.3 | 25.2 / 27.8 | 5.5 |
| The 60 s walk ¹ | 60.0 / **88.4** | 26.3 / 29.7 | 26.5 / 30.0 | 3.3 |
| `interior` | 66.8 / **97.6** | 30.3 / 31.2 | 26.9 / 27.9 | 5.4 |
| `interior`, walking | not measured | 31.8 / **34.6** | 26.8 / 29.4 | 3.9 |
| `interior`, Anime | not measured | 33.3 / **34.5** | 28.4 / 29.6 | 3.7 |
| `close` | 69.4 / **100.7** | 31.4 / 32.5 | 27.6 / 28.8 | 4.5 |
| `close`, turning 6° a second | not measured | 31.4 / **33.7** | 27.8 / 30.5 | 2.8 |
| `close`, Anime | not measured | 34.8 / **35.7** | 29.6 / 31.0 | 2.3 |
| `close`, turning 60° a second | not measured | 29.6 / **35.9** | 26.3 / **33.34** ² | on the line |
| Start inside the forest ¹ | not measured | not in this table | 26.8 / **44.2** | known miss |

¹ One round. The walk runs in still air, as it always did.

² The worst of ten rounds; the median is 32.6 ([below](#the-tightest-place)).

## A week later: 2027-01-01

The same GPU and driver with main at 7741a3c7, after every shader stage got a module of its own ([amd-safe-shaders.md](amd-safe-shaders.md#the-first-run-2027-01-01)), and with the worlds' rivers, local lights, people and a horse. NativeAOT, 10 s a place, **one launch each,** so a difference under about 1 ms may be chance. **Every place is under 33.3 ms p95,** the fast turn by 0.2 ms.

| Place | GPU Frame, p50 / p95 | Room at p95 | p95 on 2026-12-25 |
| --- | --- | --- | --- |
| `coast` | 14.3 / 14.8 | 18.5 | 13.9 |
| `orbit` | 19.4 / 19.7 | 13.6 | 17.9 |
| `meadow` | 19.3 / 19.6 | 13.7 | 18.8 |
| `edge` | 25.0 / 25.6 | 7.7 | 25.1 |
| `interior` | 26.9 / 28.3 | 5.0 | 27.9 |
| `close` | 28.0 / 29.5 | 3.8 | 28.8 |
| `close`, turning 60° a second | 27.4 / **33.1** | 0.2 | 33.34, the worst of ten |
| A campfire from 3 m on the beach, night | 14.7 / 15.4 | 17.9 | |
| The ruined tower with a fire in it, night | 18.6 / 18.9 | 14.4 | |
| The guard before the tower, day | 19.8 / 20.3 | 13.0 | |
| The traveller from 3.5 m behind, a torch in the hand, night | 19.1 / 19.8 | 13.5 | |
| A horse with mane and tail near by, day | 23.1 / 23.4 | 9.9 | |

- **Two stand out** ([#747](https://github.com/ShyRed/CaelithasEngine/issues/747)): the fast turn, whose `shadows` take 2.5 ms at p50 and 6.7 at p95, and from Frame to Frame 33.4 ms p95; and `orbit`, 1.8 ms slower than a week before.
- **`orbit` was slower by its water,** which is mended since (#774): 1.64 of the 1.85 ms lay in the water's pre-pass and colour, which read rivers' lines also where no river is. Main and the mend by turns, two launches each on 2027-01-02, GPU Frame p50 / p95: `orbit` 19.8 / 20.3 and 19.5 / 19.8 before, 18.2 / 18.5 twice after; `coast` 14.5 / 15.1 and 14.3 / 14.8, then 13.8 / 14.3 twice; `meadow` 19.3 / 19.7 twice, then 18.9 / 19.2 and 18.9 / 19.3.
- **Contact shadows that know thin things** (#746) cost nothing at `meadow`: 19.24 / 19.53 ms in both rounds against main's 19.26 / 19.61 and 19.24 / 19.58, in turn.
- **A long Frame at the start of each window,** 140 to 205 ms, is most likely the switch to uncapped presents, which only a measured run makes. Not looked into.
- **Not measured:** the walks, Anime, a start inside the forest, and other worlds.

## The tightest place

`close`, turning 60° a second, by round, p95: 32.6, 33.34, 33.2, 32.4 and 32.3 ms; repeated once, because one was over: 32.5, 31.8, 33.2, 31.9 and 33.1. The median of the ten is 32.6.

The turn's slow Frames are the shadows': their p95 is 6.1 to 8.2 ms there, as the cached maps scroll and redraw, and 1.4 to 2.2 while standing in the forest.

## A turn on the spot

What the cached shadow maps redraw in the fast turn, counted cell by cell by its cause at Low ([#229](https://github.com/ShyRed/CaelithasEngine/issues/229), [#747](https://github.com/ShyRed/CaelithasEngine/issues/747)). The counts were taken on an RTX 5090 on 2027-01-01, the times on the integrated GPU [below](#what-it-gives-the-integrated-gpu). The table's are at a fixed clock step of 1/30 s, 240 Frames a window and the same poses for each; those of the twelve turns and of boxes around the camera came before, at some 30 or 60 Frames a second by the clock.

- **The boxes swing.** A cascade's box lies around its slice's sphere, whose centre is a whole slice length ahead of the camera in the sample's View. At 60° a second every box moves by 40% of its width each second, and its strips were 85 to 88% of the shadow triangles. All three maps scrolled in the same Frame in 71 and 77 Frames of 240.
- **The terrain's Nodes don't do it,** as #229 had it: in twelve full turns at four places, at 720, 1440 and 2160 lines, none came or went. They do while walking, by distance: in few Frames, but heavy ones.
- **The mend:** steps of 48 texels instead of 16, and out of phase. All three maps scroll in the same Frame in 2 and 5 Frames of 240, and there is a third of the strips.

Shadow triangles a Frame, thousands, p50 / p95:

| Place, state | Before | After |
| --- | --- | --- |
| `close`, turning 60° a second | 597 / 1,177 | 253 / **654** |
| `interior`, turning 60° a second | 543 / 1,064 | 227 / **678** |
| `interior`, at 4.5 m/s and turning 40° a second | 457 / 1,189 | 251 / 701 |
| `interior`, straight on at 4.5 m/s | 150 / 439 | 147 / 341 |
| `close`, standing | 79 / 264 | 77 / 256 |
| `interior`, standing | 78 / 222 | 81 / 240 |

### What it gives the integrated GPU

AMD integrated GPU (RDNA 2), Low, 1280 × 720, NativeAOT, 2027-01-02: 6236b8dd against 74c43122, two launches of each by turns, all at the chip's faster speed (`meadow` at 19.3 ms), 10 s a place. ms, p50 / p95, both launches.

| Place, state | GPU Frame, before | GPU Frame, after | `shadows`, before | `shadows`, after |
| --- | --- | --- | --- | --- |
| `close`, turning 60° a second | 26.5 / 31.9, 26.4 / 31.9 | 25.5 / **30.1**, 25.1 / **29.7** | 2.1 / 6.2, 2.0 / 6.1 | 0.9 / 5.6, 0.7 / 4.0 |
| `interior`, turning 60° a second | 25.6 / 31.0, 25.7 / 31.3 | 24.5 / **29.2**, 24.7 / **29.2** | 1.6 / 5.1, 1.3 / 5.5 | 0.6 / 3.7, 0.7 / 3.7 |
| `close`, standing | 27.9 / 29.4, 27.9 / 29.4 | 27.9 / 29.3, 27.9 / 29.1 | 0.4 / 1.6, 0.4 / 1.7 | 0.4 / 1.7, 0.4 / 1.7 |
| `interior`, standing | 27.1 / 28.2, 27.2 / 28.1 | 27.1 / 28.0, 27.1 / 28.2 | 0.4 / 1.4, 0.4 / 1.4 | 0.4 / 1.3, 0.4 / 1.5 |
| `meadow`, 5 s | 19.3 / 19.6, 19.3 / 19.6 | 19.3 / 19.6, 19.3 / 19.7 | 0.2 / 0.3, 0.2 / 0.3 | 0.2 / 0.3, 0.2 / 0.3 |

The fast turn has 3.2 to 3.6 ms of room at p95 at `close`, where it had 1.4 on the same day's main. Standing costs what it did. Single Frames over 33.3 ms stay, before and after alike: up to 3% of a window at `close`, turning or not, up to 2% at `interior`, and none at `meadow`.

**What else was counted, and left:**

- **Boxes around the camera** make a turn free, but move where the near maps end. With 1296² maps the middle one reaches 96 m ahead instead of 135, and the front of the forest at `edge` loses the shade its crowns cast on themselves. With 1808² it gains some, but a whole redraw for the sun draws 1.6 times the triangles, which standing pays for: twice the triangles at p95 at `close`. It would take whole redraws that fill only what is in view. Maps of unequal sizes need a shader change, as the cascades are layers of one image that wraps by its sampler.
- **One cascade a Frame, by turns,** was worse than phases: 897 and 717 at p95 in the two turns. It draws the strips along both axes in the same Frame, and scrolls more often.

## What else shows

- **Outside the forest** a Frame costs 0.2 to 1.1 ms more at p95 than at 67c66416, and 2.5 more walking at `edge`, one round of which was 1.2 better. In between came the flat cloud layer, which cost 0.60 to 0.89 ms at p50 when it was added ([nature-results-sky.md](nature-results-sky.md)), and the forest's closed edge ([nature-results-forest.md](nature-results-forest.md)). This run didn't split them.
- **Single Frames** are slower than the p95: up to 44 ms in the fast turn, 57 on the 60 s walk and 50 just after Play. At most 5.3% of a window's Frames were over 33.3 ms, but for the start inside the forest with 12.5%.
- **Starting inside the forest:** 46, 36, 36 and 41 ms at p50 in the first four seconds, single Frames up to 73, then the numbers of `interior`. The world is still being placed, and the shadows are redrawn for it.
- **Grass** costs 3.6 ms at `meadow` and 4.7 on the edge walk at p50 ([nature-results-grass.md](nature-results-grass.md)).

## How it was measured

By the settings of [nature-results-igpu.md](nature-results-igpu.md#how-it-was-measured): Low, 50% to 1280 × 720, TAA, SDR, the default wind, uncapped, driver 26.12.1. 10 s windows after 3 s of warm-up and 3 s of settling, two rounds in separate launches; 60 s for the walk; 20 s from Play for the starts. The first four Frames of a window are left out. The rounds agree within 0.4 ms at p50 and 1.2 at p95. No run lost the device or hung, and none was disturbed: a hold kept other jobs out, and the processors were idle before and after each block. The repeat of the fast turn waited until another program's work had ended.

**Not measured in this run:** turning at `edge` and `interior`, and `edge` in Anime. They were at most 32.3 ms p95 at 67c66416, before the forest got 3 to 5 ms cheaper.
