# Nature foundation results: Low on the integrated GPU, measured again

Where Low stands on an AMD integrated GPU (RDNA 2, two compute units) after every saving in [nature-results-igpu-slices.md](nature-results-igpu-slices.md) and [nature-results-igpu-savings.md](nature-results-igpu-savings.md), against 33.3 ms p95 at 1280 × 720 output ([#205](https://github.com/ShyRed/CaelithasEngine/issues/205)). Measured on 2026-12-25.

**In short:** outside the forest everything meets the target before the still near shadows, Photoreal and Anime, standing, walking, turning and just after Play. Inside it nothing does, and the 60 s walk, which goes through it, misses by 2.4 ms. The still, cached near shadows ([#432](https://github.com/ShyRed/CaelithasEngine/pull/432), merged afterwards) bring Photoreal there while standing and turning slowly. Four cases stay over by 1.2 to 2.6 ms: Anime at both stops, walking, and a fast turn. A slow turn at `close` lies on the line.

**Since then** the cull places each tree once for all its vertices, and the forest's cases meet the target too: 26.5 to 29.8 ms p95, and 32.0 in the fast turn ([measured](nature-results-igpu-savings.md#foliage-placed-once-an-instance)). The table below is from before that.

## Every place

GPU Frame, ms, p50 / p95, the worse of two rounds by p95. The first column is the first measurement ([nature-results-igpu.md](nature-results-igpu.md#where-low-stands)), at another commit but by the same settings. **Bold** misses the target.

| Place, state | First, 2026-12-24 | Without #432 (4ea83772) | With #432 |
| --- | --- | --- | --- |
| `coast` | 23.5 / 23.8 | 13.0 / 13.5 | 12.8 / 13.3 |
| `orbit` | 32.9 / 33.1 | 17.5 / 17.8 | 17.4 / 17.7 |
| `meadow` | 31.1 / **41.0** | 18.0 / 18.3 | 17.7 / 18.0 |
| First 20 s after Play | 30.6 / **40.2** | 17.6 / 22.0 | 17.2 / 24.3 |
| `edge` | 46.7 / **73.6** | 23.9 / 24.3 | 23.6 / 24.0 |
| `edge`, Anime | 46.3 / **73.8** | 23.5 / 23.9 | 23.2 / 23.6 |
| `edge`, walking | 51.8 / **78.4** | 24.9 / 27.3 | 24.2 / 25.3 |
| `edge`, turning 6° a second | 46.3 / **58.4** | 25.3 / 27.0 | 23.5 / 24.5 |
| `edge`, turning 60° a second | not measured | 22.3 / 27.8 | 20.9 / 25.7 |
| The 60 s walk | 60.0 / **88.4** | 30.9 / **35.7** ¹ | 26.3 / 29.7 ¹ |
| `interior` | 66.8 / **97.6** | 35.2 / **38.1** | 30.3 / 31.2 |
| `interior`, walking | not measured | 36.8 / **40.6** | 31.8 / **34.6** |
| `interior`, turning 6° | not measured | 37.4 / **39.6** | 30.3 / 32.3 |
| `interior`, Anime | not measured | 38.2 / **41.4** | 33.3 / **34.5** |
| `close` | 69.4 / **100.7** | 36.6 / **40.1** | 31.4 / 32.5 |
| `close`, turning 6° | not measured | 39.7 / **41.3** | 31.4 / **33.7** ² |
| `close`, turning 60° | not measured | 35.8 / **42.5** | 29.6 / **35.9** |
| `close`, Anime | not measured | 40.8 / **44.0** | 34.8 / **35.7** |

¹ One round.

² On the line: 33.0 in the other round.

## What is left

- **Anime in the forest** costs about 3.5 ms more than Photoreal: 2.8 in `FoliageDraw` and 0.8 in `FoliageShading`, most likely its outline hull, which draws each tree a second time ([#433](https://github.com/ShyRed/CaelithasEngine/issues/433)). At `edge` it costs nothing extra.
- **Walking and fast turns inside the forest** miss by 1.3 and 2.6 ms with #432, in one Frame of 12 and one of 6. The trees are half of a Frame there: 9.7 ms to draw and 6.4 to shade, of 31.3 standing at `close`.
- **Starting inside the forest** takes 5 s to settle: 36 to 47 ms at p50 in each second, with single Frames up to 64 (68 with #432), then the numbers of `interior`. The world is still being placed, and the shadows are redrawn for it. The game itself starts at the meadow.
- **#432 costs a little just after Play:** the p95 of the first 20 s is about 2 ms higher and the slowest Frame 46 to 47 ms instead of 35 to 43, as the shadows are redrawn while content arrives. The mean is the same.

## How it was measured

By the settings of [nature-results-igpu.md](nature-results-igpu.md#how-it-was-measured), with NativeAOT builds of 4ea83772 and of #432 at 67c66416. 10 s windows after 3 s of warm-up and 3 s of settling, in two alternating rounds of three launches each; 60 s for the walk, and two launches a build for the start. The first four Frames of a window are left out. The two builds ran in separate launches; #432's own before and after in one launch agree with this within 2 ms at p95. The rounds agree within 0.3 ms at p50 and 1 at p95. No run lost the device or hung.
