# Nature foundation results: the budget baseline

Status: running record · What N4a of the [nature foundation](nature-foundation.md) built and measured: the Quality table, the per-pass tripwires, start-up, and Low on the AMD integrated GPU. Research: [nature-tripwires.md](../research/nature-tripwires.md). Earlier rendering-core results: [nature-results-core-2.md](nature-results-core-2.md).

## N4a. Per-pass tripwires and the Quality table

**Result:** Built.

- **Quality table** ([sample-game.md](../design/sample-game.md#the-forest-m3)): each Graphics Quality sets the Render Scale (Low 50%, Medium and High 67%, Ultra 100%) and the sharpness; Low turns GTAO off; grass reaches 40 m at Low and 60 m at Medium (`ScatterQuality`).
- **Sharpness:** `RenderingSettings.Sharpness`, null for the Render Scale's own rule, taken by TAA's resolve and an upscaler plug-in alike ([render-scale.md](../design/render-scale.md)).
- **Tripwires:** `--measure` checks nine pass groups at p50 or p95 against their share of the Quality's GPU Frame on the RTX 5090 at 1080p output, and lists those over (`Tripwire`); the shares and the rule for each statistic are in [nature-tripwires.md](../research/nature-tripwires.md#pass-shares-of-highs-23-ms).
- **Start-up:** `--measure 0:` right after Play records the terrain's first drawn Node and first complete view, the most Surface Chunks in flight, and chunks integrated per Frame, beside the forest's Assets.

- **Uncapped presents:** `RenderingSettings.VSync` (from the multi-segment `--measure` work) turns FIFO off; a timed `--measure` presents uncapped and writes the present mode it ran with; start-up keeps vsync.

**Method:** slice 23's 60 s walk (Play, warp to 150 minutes after sunrise, face 255°, W and Shift), 1920 × 1080 output, SDR, Photoreal, each Quality as the table sets it, TAA's own upscale. Per GPU a cold run (an empty Asset Cache), then two warm; the median of the three per pass. GPU time from timestamps. The 5090 and the laptop run driver 617.14, the iGPU AMD's 26.11.2. These runs presented in FIFO, before the VSync setting landed.

### High at 67%

Times are ms, the median of three walks per pass, p50 / p95; factors are from the unrounded medians. Content is close: 10.8M (5090) and 10.1M (laptop) triangles at p50, 232,000 visible instances on both.

| Group | RTX 5090 | Laptop RTX 3070 | Factor p50 / p95 | Tripwire (5090) |
| --- | --- | --- | --- | --- |
| **GPU Frame** | 2.57 / 3.76 | 12.24 / 19.72 | 4.8 / 5.2 | 2.3 p95: **over** |
| `shadows` | 0.79 / 1.81 | 4.45 / 12.12 | 5.6 / 6.7 | 0.45 p95: **over** |
| foliage draw | 0.54 / 0.60 | 2.01 / 2.62 | 3.7 / 4.4 | |
| foliage shading | 0.55 / 0.57 | 2.50 / 3.03 | 4.5 / 5.3 | |
| foliage group | – / 1.43 | – / 5.46 | 3.8 at p95 | 0.70 p95: **over** |
| early draw group (with `cull`) | – / 0.28 | – / 1.21 | 4.3 at p95 | 0.20 p95: **over** |
| solid shading | 0.17 / 0.20 | 1.00 / 1.62 | 6.0 / 8.2 | 0.20 p95: at it |
| GTAO | 0.018 | 0.087 | 4.8 | 0.03 p50 |
| TAA group (`taa` and `taa sharpen`; `upscaler inputs`, `post clear` and `scene copy` near 0) | 0.092 | 0.532 | 5.8 | 0.20 p50 |
| sky (`atmosphere`, `sky`, `sky objects`) | 0.098 | 0.240 | 2.4 | 0.12 p50 |
| post | 0.071 | 0.337 | 4.7 | 0.10 p50 |

- **Against M3's close:** the 5090's Frame fell from 4.15 / 5.52 ms at 100% ([nature-calibration.md](../research/nature-calibration.md)) to 2.57 / 3.76 at 67%, and the laptop's from 21.72 / 29.22 to 12.24 / 19.72: 38% and 32% off the 5090's p50 and p95, 44% and 33% off the laptop's.
- **Against the World share (11.5 ms on the laptop):** the p50 is 6% over, the p95 71% over. Shadows are most of the tail: 12.1 ms of the laptop's 19.7 ms p95, 2.7 times their p50, from the far cascades' redraws. N9a's Caster Levels and shadow cache are the lever.
- **Factors:** 4.8 at p50 and 5.2 at p95 on the whole Frame, as N0b's 5.2 and 5.3; shadows 6.7 at p95, as N0b's 6.8. So N0b's 2.2 ms (11.5 ÷ 5.3) and the plan's 2.3 ms differ by less than the 5090's run-to-run spread (below).
- **The 5090's spread:** its three walks' p50 are 3.06 (cold), 2.57 and 2.15 ms. It ran 3,600 Frames a walk, 60 a second: the desktop's driver caps the Frame rate at 60, so the 5090 idles about 85% of each Frame at High and its clocks move. Uncapped presents do not lift it (an `ImmediateKHR` smoke walk still ran at 16.7 ms), and no session changes driver settings; the maintainer keeps the cap. The laptop, GPU-bound at about 80 fps, spread 12.18 to 12.31. So a tripwire on the 5090 flags only changes over about 20%, and the laptop is the precise check.
- **Earlier 5090 baselines** (M3's, N0b's, N1a's, N2c's) ran under the same 60 Hz pacing, so their absolute numbers may read high; comparisons within one set of runs stand.
- **Flags at the baseline:** at High the GPU Frame, shadows, foliage and early draw are over their tripwires, and every Quality's Frame is over its own: the tripwires are the phase's targets, so until its levers land a flag is read against these numbers, not as a regression by itself. They hold only for a Quality as the table sets it (no override, Photoreal, TAA's own upscale).
- **p50 or p95:** `taa`'s p95 spiked to 0.42 ms in the cold run against its 0.08 p50, as N2c saw; the full-screen groups stay on p50. `shadows`' p95 is 2.3 to 2.7 times its p50 on both GPUs in every run: real redraws, so p95.
- **Measured again on the RTX 5090 (2026-12-25, 45e576f2):** 2.51 / 4.92 and 2.49 / 4.91 ms, over the 2.3 ms p95. Over their shares are shadows (1.07 to 1.09 ms p95), foliage (1.62 to 1.65), early draw (0.73), grass (0.36), solid shading (0.37 to 0.39) and clouds (0.36 p50). Most of that p95 is low GPU clocks under the 60 fps cap: on the Frames at speed the walk takes 2.45 / 3.0 to 3.1 ms, and only shadows, foliage and clouds are over. The full table: [nature-results-exit.md](nature-results-exit.md).

### Medium and Low on the 5090 and the laptop

One warm walk each at 1080p output (the laptop's Low also at 720p). ms p50 / p95.

| | RTX 5090 | Laptop RTX 3070 | World share on the class | 5090 tripwire |
| --- | --- | --- | --- | --- |
| Medium (67%) | 1.92 / 2.86 | 9.67 / 15.89 | 8.5 ms: 87% over at p95 | 1.7: over |
| Low (50%) | 1.10 / 3.04 | 4.91 / 5.81 | 5 ms: 16% over at p95 | 1.0: over |
| Low at 720p output | – | 3.60 / 4.30 | | |

- **Medium's tail is shadows too:** 10.1 ms p95 on the laptop, as Medium keeps four 2048² cascades.
- **Low on the laptop** is close to its World share: 4.9 ms p50, 5.8 p95, against N0b's estimate of 7.0 / 8.2 for M3's Low at 50%. Its shadows (three 1024² cascades) cost 0.79 / 1.81 ms, by chance the 5090's at High. Its Frame interval ran 10 to 20% above its GPU time, at the same Frame count at 720p and 1080p: at Low the laptop is no longer GPU-bound.
- **Low on the 5090** idles about 93% of each 60 Hz Frame. Its p95, three times its p50, is the clocks ramping, not work; its p50 of 1.10 ms is near the 1.0 ms tripwire.

### Cascades: why the budget's counts were not taken

The budget's table asks for 2 cascades at Low and 3 at Medium. Here the two nearest cascades redraw every Frame with meshes, and Impostors cast only from the third on ([sun-shadows.md](../design/sun-shadows.md#casters)). With fewer cascades, the Level 3 trees that Impostors stand in for today fall into an every-Frame cascade: slice 23 measured that cut's absence as 21.8M shadow triangles at p95 against 10.1M ([m3-results-sample.md](m3-results-sample.md)). So Low keeps three 1024² cascades and Medium four 2048², and N9a, which owns the casters and the shadow cache, revisits the counts.

### Start-up

`--measure 0:` from Play. Terrain complete: the first three Frames with no Surface Chunk requested or integrated. Settled: the forest's Assets made, every Node in reach placed and every Impostor drawn.

| | Terrain complete, cold / warm | Forest Assets, cold / warm | Forest settled, cold / warm | Chunks in flight, most | Integrated per integrating Frame, cold / warm (most) |
| --- | --- | --- | --- | --- | --- |
| RTX 5090 | 2.42 s / 3.19 to 3.20 s | 5.39 s / 0.86 to 1.09 s | 27.0 s / 8.9 to 9.0 s | 61 | 6.7 / 4.8 to 4.9 (8) |
| Laptop | 3.01 s / 4.03 to 4.07 s | 6.17 s / 1.00 to 1.01 s | 41.3 s / 14.1 s | 64 (the cap) | 2.6 / 1.8 to 2.0 (8) |

- **Warm is slower than cold** on both, as N0b found: with the Assets cached the forest's Nodes build at once and compete with the terrain's Generation, which integrates fewer chunks a Frame.
- **Risk 12's trigger is met:** the laptop's warm terrain start-up, 4.0 s, is over M3's 2 s bar ([nature-foundation-risks.md](nature-foundation-risks.md)); its cold one, 3.0 s, is under the 15 s bar. The 13 s first view did not recur.

### Low on the AMD integrated GPU

Low as the table sets it (50%, three 1024² cascades, grass to 40 m, no GTAO, 60% density to 1 km) at 1280 × 720 output, so 640 × 360 drawn: the plan's exit setting. Three 60 s walks with the forest's Assets cached, picked by `VK_LOADER_DRIVERS_SELECT` and `RenderingSettings.Device`, nothing else on the CPU, under a desktop hold. ms:

| Group | p50 | p95 |
| --- | --- | --- |
| **GPU Frame** | **63.6** (15.7 fps) | **96.4** (10.4 fps) |
| `shadows` | 12.7 | 45.3 |
| early draw part (`EarlyDraw`) | 12.2 | 12.4 |
| foliage (draw 9.5, shading 7.9, cull 0.8) | 18.3 | 21.6 |
| solid shading | 9.9 | 11.3 |
| TAA (`taa` 4.4, `taa sharpen` 0.8) | 5.2 | |
| post | 2.0 | |
| sky | 1.2 | |

- **Repeatable:** the three walks' p50 agree within 0.2% (63.58 to 63.68) and their p95 within 0.3%, 887 to 889 Frames each.
- **Against the plan's 30 fps (33.3 ms p95):** 2.9 times over, so risk 7's trigger (a miss by over 50%) is met.
- **Geometry-bound:** 4.4M triangles and 1.6M shadow triangles at p50. The early draw, a depth-only pass, costs 12.2 ms at 360p, and the per-pixel passes are small, so a lower Render Scale or output buys little. The levers are triangles (density, reach, the Detail Level bias) and the shadow tail, 45 ms at p95 from the far cascades' redraws, which N9a's shadow cache targets.
- **Since #152** the same walk at M3's Low (100%, GTAO Low) ran at about 82 ms a Frame; the table's Low saves about 22%.
- **Caveats:** two RDNA 2 compute units at 2.2 GHz sharing DDR5-5600 (89.6 GB/s) and the package's power with the CPU ([nature-calibration.md](../research/nature-calibration.md)); it presents to a window on the 5090's display, a cross-adapter copy; a display-class GPU below the GTX 1650 and RTX 3050 the budget's Low row names. Start-up there: terrain complete in 3.9 to 4.0 s warm.
- **A hang:** two of the three runs did not end after their walk: the closing `--settle`, in the forest's interior, did not finish within 7 minutes at about 16 fps, and the runs were stopped after `walk.json` was written; the third ended normally. A follow-up.

### Low's target

**Fixed by the maintainer (2026-12-18): Low keeps the budget's 30 fps, 33.3 ms p95, on the AMD integrated GPU at 720p output.** There is no lower floor for the iGPU, and the 3060 class's 5 ms World share does not replace it. N4a proposed a 20 fps floor beside the class's 5 ms; the maintainer chose the plan's figure.

- **Measured again on 2026-12-24:** 88.4 ms p95 on this walk, and each stop and lever on its own: [nature-results-igpu.md](nature-results-igpu.md).
- **Where it stood at N4a:** 96.4 ms p95, 2.9 times over, so [risk 7](nature-foundation-risks.md) stays triggered: Low must become plainer.
- **The levers** a plainer Low needs, from the iGPU's numbers (follow-up work, not N4a's; Low's content is unchanged here):
  - **The shadow tail:** `shadows` 12.7 ms p50 and 45.3 ms p95, the far cascades' redraws. N9a's shadow cache takes the tail toward the p50.
  - **Triangles:** 4.4M at p50, which the early draw (12.2 ms, depth only at 360p), the foliage (18.3 ms) and solid shading (9.9 ms) all pay for. The density (60%), the reach (1 km) and the Detail Level bias (1) cut them.
  - **Cascades:** Low's three 1024² cascades with 1.6M shadow triangles at p50. Fewer cascades or Minimal's one need Impostor casters in an every-Frame cascade first (above), which N9a owns.
- **Not a lever there:** the Render Scale and the output. At 360p the per-pixel passes are already small (TAA 5.2 ms, post 2.0, sky 1.2).

**Tested:** `KingdomsTests` reads each Graphics Quality from the settings file and checks its row of the table, and that the file's Render Scale, sharpness and TAA win. `TemporalAaTests` sets sharpness through the settings, and the recording fake checks that it reaches a plug-in.

**Changed from the plan:**
- **Cascades** stay the Shadow Quality's (above).
- **Clouds** are not in the table yet: N10 adds them.
- **Tripwires below High** scale High's shares by their Frame tripwire, a first cut each look slice refines.
- **The upscaler** is the player's choice, not the Quality's: FSR 3.1 is a plug-in a game may leave out.

**Holds** (desktop, 2026-12-18): the RTX 5090 18:16 to 18:41 (five walks); the iGPU 18:41 to 19:05 (three walks). The laptop's six walks ran through Remote Control, one after another, nothing else on it, at its 115 W limit (NVIDIA's software power cap the whole walk).

**Full suite:** two tests failed once in a whole-solution `dotnet test`, `DawnRunTests` (10 validation errors) and the `terrain-corner` golden, and both passed run alone on the 5090: test projects share the GPU when the solution runs at once.
