# Nature foundation: per-pass tripwires and the Quality table

Date: 2026-12-18. Slice N4a of the [nature foundation](../plans/nature-foundation.md). Questions: how to split High's 2.3 ms on the RTX 5090 into pass shares; whether each pass is checked at p50 or p95; how to measure start-up; and what to watch on the AMD integrated GPU. The measured numbers are in [nature-results-baseline.md](../plans/nature-results-baseline.md).

Tags as in [visual-foundation.md](visual-foundation.md): [V] read at the source, [S] a secondary source or search summary (named), [calc] our arithmetic, [A] analysis.

## What others publish

- [V] Epic budgets per feature, not per sub-pass: Lumen's GI, reflections and fog get 4 ms of a 60 fps console Frame at about 1080p internal (https://dev.epicgames.com/documentation/unreal-engine/lumen-performance-guide-for-unreal-engine). TSR costs about 1.5 ms there ([visual-foundation-budget.md](visual-foundation-budget.md)).
- [V] Intel's XeGTAO: High at 1080p costs 0.56 ms on an RTX 2060 and 2.39 ms on an i7-1195G7's integrated GPU; Medium is about two thirds of High, Low two thirds of Medium (https://github.com/GameTechDev/XeGTAO).
- [V] AMD's FSR 2 at 1080p output: 0.5 ms on an RX 6700 XT, 1.3 ms on an RX 590, at Quality (https://gpuopen.com/manuals/fidelityfx_sdk/techniques/super-resolution-temporal/).
- [V] Hillaire's atmosphere on a GTX 1080: the four LUTs about 0.17 ms, sky and aerial perspective 0.14 ms (https://www.readkong.com/page/a-scalable-and-production-ready-sky-and-atmosphere-3211109).
- [S] Ghost of Tsushima's grass is reported at about 83,000 blades in about 2.5 ms on PS4, not checked against the slides (https://gdcvault.com/play/1027033/Advanced-Graphics-Summit-Procedural-Grass).
- No public per-pass table for shadows or post from a shipped engine was found; the shares below are ours.

## Percentile: p50 or p95

- [S] Mozilla's Perfherder compares medians of about 12 revisions each side with a t-test and an effect-size threshold, and is adding Mann-Whitney U (https://wiki.mozilla.org/TestEngineering/Performance/Sheriffing, https://github.com/mozilla/treeherder/pull/9997). A regression alarm wants a robust centre first.
- [S] At equal sample counts a median is about eight times as precise as a p99 (https://diogoribeiro7.github.io/statistics/percentile_metrics_latency_experiments/). [calc] A 60 s walk keeps 3,600 Frames at a 60 Hz cap and about 4,600 on the laptop, some 180 to 230 past the p95, so the Frame count is not the limit: run-to-run differences are (the path, the cache's state, which Frame a far cascade redraws in, and on a capped GPU its clocks).
- [V] N2c: `taa`'s p95 doubled below 100% on the laptop while its work is the same at every scale; on the 5090 the 100% run had the spike ([nature-results-core-2.md](../plans/nature-results-core-2.md)).

[A] **The rule, per pass:**

- **p95** where the work changes along the walk, and the tail is work a player sees as a hitch: the GPU Frame (the exit criterion is p95), the early draw, the foliage, solid shading and shadows, whose far cascades redraw on alternate Frames when their cells change.
- **p50** where the work is the same full-screen pass every Frame: GTAO, TAA (or FSR), the sky and the post passes. Their p95 measures clocks and contention, not the pass.

## Pass shares of High's 2.3 ms

[A] The groups are what `--measure` can time apart (graph passes and the first View's parts), plus shares held for the passes the later slices add: grass blades (N6b), contact shadows (N9b) and clouds (N10a). The GPU Scatter's flower Clumps stay in the foliage's share. Shares at p95 sum past 2.3 ms because the tails of different passes rarely fall in the same Frame.

| Group | Passes | Statistic | Share at High |
| --- | --- | --- | --- |
| GPU Frame | all | p95 | 2.3 ms |
| early draw | `cull`, early draw, pyramid, late cull and draw | p95 | 0.20 ms |
| foliage | foliage pyramid, cull, draw and shading | p95 | 0.70 ms |
| solid shading | solid shading, finish | p95 | 0.20 ms |
| shadows | `shadows` | p95 | 0.45 ms |
| GTAO | occlusion | p50 | 0.04 ms (0.03 before #645) |
| TAA | `upscaler inputs`, `post clear`, `taa`, `taa sharpen`, `scene copy` | p50 | 0.20 ms (FSR's 0.18 fits) |
| sky | `atmosphere`, `sky`, `sky objects` | p50 | 0.12 ms |
| post | exposure, glare, bloom, local exposure, output | p50 | 0.10 ms |
| grass blades (N6b) | `GrassBlades`, `GrassDraw`, `GrassShading` | p95 | 0.30 ms |
| contact shadows (N9b) | held | p50 | 0.05 ms |
| clouds (N10a) | `clouds` | p50 | 0.15 ms |

- [V] GTAO went from 0.03 to 0.04 ms because the pass does more since #645, 8 slices under TAA in place of 2, not because a run failed. Its p50 at 1920 × 1080 in a fast turn, two launches each, before and after: High 19.3 and 31.6 µs, Ultra 33.6 and 50.2, Medium, with 2 slices in place of 1, about 18 and 19.5. The new limit is a quarter over High's value, for the spread of 20%.
- [V] Launches in which the memory clock idled at 810 MHz are left out of that: most passes are over their tripwire there, before the change too. Medium's are the exception: both launches from before idled, both from after didn't, so its two numbers don't compare well.
- [A] Low, Medium and Ultra scale each share by their Frame tripwire against High's (1.0, 1.7 and 3.5 ms against 2.3). A first cut: each look slice that measures records its own group's number at every Quality, and refines its row.
- [A] The tripwires hold only on the RTX 5090 at 1920 × 1080 output, where they were set; elsewhere `--measure` writes the numbers and flags nothing. The budget proper is the 3060 class's World share (11.5 ms at High), which the laptop measures directly ([nature-calibration.md](nature-calibration.md)).

## Start-up

- [V] Unreal reports texture streaming by Wanted Mips (at 100% it stops issuing reads) and requests in flight (https://dev.epicgames.com/documentation/en-us/unreal-engine/texture-streaming-metrics-in-unreal-engine). No engine document defining a time to first complete view was found.
- [A] Ours, as N0b's harness measured it, now in `--measure 0:` right after Play: the time to the terrain's first drawn Node, and to its first complete view, three Frames with no Surface Chunk requested or integrated; the most chunks in flight and the chunks integrated per Frame.

## The integrated GPU

- [S] On an integrated GPU the CPU and GPU share the memory controller and the package's power, so CPU work lowers the GPU's clocks; Intel's guides point to memory counters to tell a bandwidth-bound Frame (https://www.intel.com/content/dam/develop/external/us/en/documents/5th-gen-core-graphics-developer-guide-166010.pdf).
- [S] AMD's profiler forces peak clocks while it captures, so a capture can undershoot an ordinary run (https://gpuopen.com/manuals/rdp_manual/system/). [A] So the iGPU is timed by timestamps in an ordinary run, with nothing else on the CPU, under a desktop hold.
- [S] Valve's Steam Deck Verified asks for at least 30 fps at 1280 × 800 with default settings (https://www.gamingonlinux.com/guides/view/what-steam-deck-steam-machine-steam-frame-and-steamos-verified-ratings-mean/): the same order as the plan's 30 fps at 720p for Low, on a GPU of eight RDNA 2 compute units [M] against our two.
