# Nature foundation: mid-range and low-spec calibration

Date: 2026-12-17. Slice N0b of the [nature foundation](../plans/nature-foundation.md). Question: what does one millisecond on the RTX 5090 at 1080p cost on a 3060-class GPU, per pass, in place of the budget's guessed ratio of 5.0; and what does the walk cost on a low-spec GPU? Summary and what it changes: [visual-foundation-budget.md](visual-foundation-budget.md#calibration-n0b).

Tags as in [visual-foundation.md](visual-foundation.md): [V] read at the source or measured here, [S] a secondary source (named), [calc] our arithmetic, [A] analysis.

## The points

The maintainer fixed the test points (D3, and a rule of 2026-12-17): the RTX 5090, a laptop RTX 3070 (115 W) and an AMD integrated GPU (RDNA), and nothing else. No session changes a GPU's clocks, power limits or driver settings, or emulates another class, so the planned locked-clock 5090 cross-check was skipped: the measured laptop gives the real mid-range point.

| GPU | Shaders, boost | Memory bandwidth | Board power | Source |
| --- | --- | --- | --- | --- |
| RTX 5090 | 21,760, 2.41 GHz (170 SMs [S]) | 1,792 GB/s [S] | 575 W | [V] https://www.nvidia.com/en-us/geforce/graphics-cards/50-series/rtx-5090/; [S] https://videocardz.net/nvidia-geforce-rtx-5090 |
| RTX 3060 12 GB (the class) | 3,584, 1.78 GHz (28 SMs [S]) | 360 GB/s [S] | 170 W | [V] https://www.nvidia.com/en-us/geforce/graphics-cards/30-series/rtx-3060-3060ti/; [S] TechPowerUp |
| Laptop RTX 3070 | 5,120, 1.29 to 1.62 GHz | 448 GB/s [S] | 115 W here | [V] https://www.nvidia.com/en-us/geforce/laptops/30-series/; [S] Notebookcheck's TGP list |
| AMD integrated GPU (RDNA 2) | 2 compute units, 2.2 GHz | shared DDR5-5600, 89.6 GB/s [calc] | the CPU's | [S] AMD's desktop processor specifications, from a search summary |

- [calc] 1,792 ÷ 360 = 4.98: the old ratio is the bandwidth ratio.
- [S] Per-game comparisons put a 115 W laptop 3070 at 0.85 to 1.09 of a desktop 3060 (Notebookcheck, https://www.notebookcheck.net/GeForce-RTX-3070-Laptop-GPU-vs-NVIDIA-GeForce-RTX-3060_10476_10960.247598.0.html; TechSpot, https://www.techspot.com/review/2206-geforce-rtx-3070-laptop-vs-desktop/). So the laptop stands for the class directly.
- [A] Two compute units is about 0.56 TFLOPS [calc], well below a GTX 1650 or RTX 3050. It is a display-class iGPU, not the budget's Low card.

## Method

- **Build:** main at 0391e98, M3's close, in Release, on every point, so the numbers compare with M3's baseline ([m3-results-sample.md](../plans/m3-results-sample.md#23-forest-sample)). N1a's pre-pass landed later and is not in them.
- **Walk:** slice 23's, unchanged: Play, warp to 150 minutes after sunrise, face 255°, settle, then W and Shift for 60 s under `--measure`. 1920 × 1080, SDR, Photoreal, High (MSAA off). A throwaway harness drives it, with one added observer: terrain start-up, from Play to three Frames with no Surface Chunk requested or integrated.
- **Runs:** per GPU, one with an empty Asset Cache (cold start-up), then two warm; the walk's median of the three per pass. GPU time from timestamps, not Frame intervals: the laptop's panel and the 5090's display pace presents.
- **Laptop:** plugged in, Windows' Best performance, the panel driven by the NVIDIA GPU, driver 617.14. The maintainer gave it 30 minutes, so the discarded warm-up run became the cold run (by its walk the GPU had worked for minutes), and the validation pass of the Gpu tests there moves to N4a. Clock and power logged every 500 ms.
- **5090:** driver 617.14, CPU otherwise idle. Two further runs are void: one lost window focus, which releases held keys, so the player stood still; in the other, other sessions' GPU tests started midway.

## Per-pass factors

Medians of three walks, p50 / p95, in ms. Content is equal: 10.3M (5090) and 9.9M (laptop) triangles at p50, 235,000 visible instances on both.

| Pass | RTX 5090 | Laptop RTX 3070 | Factor p50 / p95 |
| --- | --- | --- | --- |
| **GPU Frame** | 4.15 / 5.52 | 21.72 / 29.22 | **5.2 / 5.3** |
| `views` | 3.02 / 3.72 | 15.64 / 18.00 | 5.2 / 4.8 |
| of which early draw | 0.67 / 1.09 | 3.90 / 4.73 | 5.8 / 4.3 |
| of which foliage draw | 1.95 / 2.73 | 11.33 / 13.55 | 5.8 / 5.0 |
| of which foliage cull | 0.067 / 0.069 | 0.177 / 0.186 | 2.6 / 2.7 |
| `shadows` | 0.75 / 1.69 | 4.67 / 11.41 | 6.2 / 6.8 |
| `cull` | 0.042 / 0.134 | 0.165 / 0.542 | 3.9 / 4.0 |
| `atmosphere` | 0.071 / 0.075 | 0.111 / 0.117 | 1.6 / 1.6 |
| sky, sky objects, exposure, bloom, output | 0.13 together at p50 | 0.62 together | 4.2 to 5.6 each |
| Main thread, less swapchain waits | 0.91 / 1.23 | 1.93 / 2.25 | (the laptop's CPU) |

- [V] The laptop ran at its 115 W limit the whole walk (NVIDIA reports a software power cap), at a median 1,425 to 1,440 MHz and 60 °C: not thermally limited. Its three walks agree within 0.11 ms at p50 (21.65 to 21.76); the 5090's spread is 3.8 to 4.2 ms.
- [A] **The 5090 under-states the mid-range card, not over-states it.** The budget expected fixed costs to make 5090 time × 5 too pessimistic. The heavy passes, which are most of the Frame, scale by 5.2 to 6.2 at p50; at p95 the draws scale less (4.3 to 5.0) and shadows more (6.8), and the whole Frame by 5.3. Only small dispatches scale less (the atmosphere's tables at 1.6, the foliage cull at 2.6), and they are under 0.3 ms together on the laptop. NVIDIA notes that "low resolution usually means less pixel warps and thus more idle time for the SMs" ([V] https://developer.nvidia.com/blog/advanced-api-performance-async-compute-and-overlap); at 1080p that share is small.
- [A] Shadows scale worst (6.2 at p50, 6.8 at p95): cascade redraws are vertex and fill bound with little to overlap. Foliage and early draw at 5.8 (p50) are fragment bound. A single ratio of 5.0 misses both.

## What it changes

[calc] With the measured whole-Frame factor of 5.3 at p95, the World shares translate to 5090 tripwires slightly below the budget's. N0b proposes them; N4a fixes them with the maintainer, and until then the plans keep 2.3 ms for High:

| Graphics Quality | World share on the class | Tripwire with 5.0 | Tripwire with 5.3 |
| --- | --- | --- | --- |
| Low | 5 ms | 1.0 ms | 0.94 ms |
| Medium | 8.5 ms | 1.7 ms | 1.6 ms |
| High | 11.5 ms | 2.3 ms | 2.2 ms |

- [A] N4a should check each pass's p95 by its own p95 factor (shadows 6.8, the draws 4.3 to 5.0, small dispatches as measured) rather than one ratio. The exit criterion's real test is the laptop's own time, which N4a measures at High 67%.
- [calc] At M3's close, High costs 21.7 ms p50 and 29.2 ms p95 on the laptop, which stands for the class: 46 fps, against a World share of 11.5 ms. The phase must take about 60% off at p95, which is in line with the levers the budget lists (Render Scale 67%, the pre-pass, cheaper shadows).

## Start-up

| | Terrain quiet after Play, cold / warm | Forest Assets, cold / warm | Slow Frames while starting, cold / warm |
| --- | --- | --- | --- |
| RTX 5090 | 2.5 s / 3.1 to 3.2 s | 5.5 s / 0.9 to 1.0 s | 292 / 10 to 41 |
| Laptop | 2.9 s / 4.3 to 4.4 s | 5.9 s / 1.0 to 1.1 s | 135 / 6 to 10 |

- [V] Surface Chunks in flight reach the cap of 64 (61 to 64), and integrate at a mean of 2 to 7 a Frame (at most 6 to 8). The 13 s first view behind [risk 12](../plans/nature-foundation-risks.md) did not recur in the forest sample's runs.
- [A] Warm terrain start-up is slower than cold on both machines, probably because with a warm Asset Cache the forest's Nodes build at once and compete with the terrain's Generation. Both are over M3's 2 s warm bar, which is risk 12's trigger at N4a.
- [V] A laptop batch whose display had gone to sleep presented at about 2 Hz, and its terrain took 28.6 to 29.1 s to settle, against 2.9 to 4.4 s at a normal Frame rate. [A] At very low Frame rates start-up is bound by the per-Frame integration; at normal rates it is not (the laptop at about 155 fps integrated fewer a Frame than the 5090 at 60). The 13 s first view may have been a throttled window. N4a measures start-up with the display awake and the window in focus.

## The integrated GPU: blocked

- [V] No Renderer could start on it at 0391e98: AMD's Windows driver (26.11.2) reports the update-after-bind descriptor limits as 0xFFFFFFFF ("no limit"), the Vulkan bindings expose these uint32 limits as signed ints, so they read as -1, the material table asked for -1 texture slots, and `vkCreateDescriptorPool` failed with `VK_ERROR_UNKNOWN`. Validation is silent. Fixed in its own pull request, [#147](https://github.com/ShyRed/CaelithasEngine/pull/147).
- [V] With the fix the device is lost a few seconds after Play, every time: Frames 1,993, 364, 356 and 252 across Debug and Release, with and without validation, at Low 720p, and with the forest's generated Assets cached. Terrain streams fine before it (3.9 s at about 29 ms a Frame at Low 720p). No validation message and no display-driver timeout event. Diagnosis: [#144](https://github.com/ShyRed/CaelithasEngine/issues/144). A crash then hung the process on dispose: [#142](https://github.com/ShyRed/CaelithasEngine/issues/142), fixed by #148.
- [V] The Gpu test classes on the iGPU under validation, through the loader's `VK_LOADER_DRIVERS_SELECT` (https://github.com/KhronosGroup/Vulkan-Loader/blob/main/docs/LoaderInterfaceArchitecture.md), hiding the NVIDIA driver (the iGPU presents to a window on the 5090's display, so no offscreen path is needed): 9 passed and 49 failed before the fix, every failure that one pool. After it, without the forest walks (`LocalGpu`, 8 tests), 49 of 50 counted passed; the Rendering tests after a hung one did not run. The atmosphere's transmittance table reached 42.1 dB against its 80 dB floor (lavapipe 139.8, the 5090 140), filed as [#146](https://github.com/ShyRed/CaelithasEngine/issues/146). A grass Scatter test hung and was killed at 10 minutes, which fits #144.
- [V] `--device <name>` now picks a GPU from the command line and fails at start when none matches, so a measuring run never lands on the other GPU unnoticed.

## Low on the laptop

[V] M3's Low (3 cascades at 1,024, grass Low, GTAO Low, 60% density; the plan's Low has 2 cascades and no GTAO, so it costs less), the same walk, 0391e98, on the laptop with the display awake. One cold run and one warm at 720p, one warm at 1080p, not the brief's three each, as the laptop's time was short; at 115 W, 1,515 to 1,560 MHz. Content: 4.2M triangles and 59,000 visible instances at p50, against 9.9M and 235,000 at High.

| Low on the laptop | GPU p50 / p95 | `views` | of which foliage draw | of which early draw | `shadows` |
| --- | --- | --- | --- | --- | --- |
| 1280 × 720 (two runs) | 8.90 / 10.49 | 7.26 | 4.88 | 2.17 | 0.96 / 2.42 |
| 1920 × 1080 | 14.42 / 17.00 | 12.42 | 8.19 | 3.95 | 0.97 / 2.87 |

- [calc] Splitting the 1080p and 720p Frames into a fixed part and a per-pixel part (720p has 44% of the pixels): 4.5 ms fixed and 9.9 ms per 1080p screen at p50, 5.3 and 11.7 at p95. Shadows do not scale with pixels; the foliage draw mostly does.
- [calc] The budget's Low, 50% Render Scale at 1080p output (540p, 25% of the pixels): about **7.0 ms p50 and 8.2 ms p95** on the 3060 class. That matches the budget's "about 7 ms on a 3060", and is 64% over Low's World share of 5 ms at M3's close.
- [calc] The exit criterion's iGPU setting, 50% at 720p output (360p, 11% of the pixels): about 5.6 ms p50 and 6.6 ms p95 on the laptop.

## Proposed Low target

[A] **Provisional until the iGPU runs:** derived from the laptop and the iGPU's specifications, not measured on low-spec hardware.

- **On the 3060 class (the laptop):** Low at 1080p output and 50% Render Scale within its **World share of 5 ms p95**, against an estimated 8.2 ms today with M3's Low; the 5090 tripwire is 0.94 ms.
- **On the AMD iGPU:** the exit criterion's **30 fps (33.3 ms p95)** at the same settings stays as the goal, with the iGPU's caveats (shared memory and bandwidth, the CPU's power limit). [calc] Against the laptop the iGPU has about 1/26 of the shader rate (2 CUs at 2.2 GHz against 40 SMs at about 1.44 GHz) and 1/5 of the bandwidth, so the laptop's 6.6 ms at 360p becomes 33 to 170 ms depending on which limits it. Only a bandwidth-bound Frame would meet 33 ms.
- [A] That makes a miss by more than 50% likely, which is risk 7's trigger: the maintainer then lowers Low's output or frame rate. N4a measures the iGPU once #144 is fixed and fixes the figure with the maintainer; if it stays blocked, Low's target is the laptop's.
