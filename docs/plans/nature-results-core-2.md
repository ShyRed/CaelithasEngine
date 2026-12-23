# Nature foundation results: rendering core, continued

Status: running record · What each rendering-core slice of the [nature foundation](nature-foundation.md) measured, from N2c on. N1a to N2b are in [nature-results-core.md](nature-results-core.md).

## N2c. Render Scale and the upscaler seam

**Result:** Built ([render-scale.md](../design/render-scale.md); research [nature-render-scale.md](../research/nature-render-scale.md)).
- **Render Scale:** `RenderingSettings.RenderScale`, 50 to 100% while TAA is on, sizes the Scene Target, depth and the thin G-buffer.
- **Post Target:** TAA's resolve upscales into a new output-size Post Target, which the post passes read.
- **Reconstruction:** a 3 × 3 gather weighted by distance in output pixels, the Frame counting as its weight sum. Jitter cycles 8, 24 or 32 phases. The mip bias follows the scale.
- **Motion and sharpening:** a moving pixel averages at most 8 samples. RCAS sharpens at 0.25 at 100%, rising to 0.5 from 67% down.
- **Upscaler seam:** an internal seam takes FSR 3.1's inputs per View.

**Measured** on the RTX 5090 (driver 617.14) at 1920 × 1080 output, High, Photoreal, TAA on. One 20 s walk at each scale, run during a desktop hold, after a warm-up. Times are ms, p50 / p95:

| Pass | 100% | 67% | 50% |
| --- | --- | --- | --- |
| GPU Frame | 2.73 / 4.57 | 2.14 / 3.96 | 2.00 / 3.10 |
| `views` | 1.92 / 2.40 | 1.21 / 2.43 | 1.09 / 1.22 |
| solid shading | 0.296 / 0.639 | 0.181 / 0.197 | 0.145 / 0.160 |
| foliage shading | 0.576 / 0.934 | 0.384 / 1.215 | 0.344 / 0.413 |
| foliage draw (pre-pass) | 0.571 / 0.940 | 0.421 / 0.489 | 0.379 / 0.441 |
| GTAO | 0.029 / 0.032 | 0.018 / 0.019 | 0.013 / 0.014 |
| sky | 0.029 / 0.030 | 0.015 / 0.020 | 0.010 / 0.011 |
| `taa` | 0.083 / 0.294 | 0.083 / 0.087 | 0.081 / 0.083 |
| `taa sharpen` | 0.020 / 0.023 | 0.021 / 0.023 | 0.022 / 0.024 |

- **Area ratio:** the passes that are only per-pixel fall about with the area ratio (0.45 and 0.25): sky to 0.52 and 0.34 of their 100% time, GTAO to 0.62 and 0.45. Shading falls to 0.61 to 0.67 at 67%, because its vertex and draw work does not scale. The Frame falls to 0.79 and 0.73 of 100%.
- **TAA's cost:** `taa` stays at 0.08 ms whatever the scale, because it works at the output's size. `taa sharpen` adds 0.02 ms.
- **Content:** about 231,000 to 236,000 visible instances and 7.0M triangles at each scale.

**Laptop RTX 3070** (115 W, driver 617.14) on the same walk, 1920 × 1080, two rounds alternating 100, 67 and 50% after a warm-up, GPU busy 99% throughout. Times are ms, mean of the two rounds' p50 (p95):

| Pass | 100% | 67% | 50% |
| --- | --- | --- | --- |
| GPU Frame | 12.42 (18.17) | 9.70 (15.48) | 8.53 (14.24) |
| `views` | 7.88 (8.59) | 5.42 (6.14) | 4.42 (5.08) |
| `taa` | 0.44 (0.47) | 0.42 (0.90) | 0.40 (0.89) |
| `taa sharpen` | 0.12 (0.12) | 0.12 (0.12) | 0.11 (0.12) |
| bloom | 0.17 (0.18) | 0.17 (0.20) | 0.17 (0.18) |

- **The Frame:** 67% saves 22% of it (2.7 ms) and 50% saves 31%. `views` falls 31% and 44%, closer to the area ratio than on the 5090, as the laptop is more bound by pixels.
- **TAA's cost:** the laptop owed N2a's TAA timing. `taa` takes 0.44 ms at 100% and 0.42 at 67%, and `taa sharpen` adds 0.12. That is 5.3 times the 5090, as N0b's factor predicts.
- **p95 spikes:** `taa`'s p95 doubles below 100% on the laptop, while on the 5090 the 100% run had the spike (0.29). The shader does the same work at every scale, so N4a's tripwires should watch p50.
- **Glare and local exposure** read 0 on both GPUs: the sun is out of view at these stops, and Photoreal's local exposure is the identity.
- **The AMD iGPU** was not measured.

**Tested:**
- `RenderScaleTests`: sizes, phases, mip bias, jitter range and the FSR-shaped dispatch.
- `RenderGraphTests`: a Scaled target follows the render size.
- `TemporalAaTests` at 50%:
  - every target before the resolve is half the output;
  - a fake upscaler at the seam receives FSR's inputs;
  - the still tree converges to 0.017 against one 50% Frame's 0.035 (RTX 5090);
  - `taa-foliage-67` matches its golden;
  - an inset View leaves the clear colour around it;
  - turning TAA off restores full-size targets;
  - a Frame allocates nothing.
- The 100% tree converges to 0.0032 (unsharpened) and turns at 0.0124 against one Frame's 0.0210.
- Non-TAA goldens are unchanged. `taa-foliage` and `taa-foliage-anime` moved by 0.19 of 255 on average from the sharpening.

**Changed from the plan:**
- **Sharpening at 100% too:** RCAS at 0.25 and the motion sample cap answer N2a's softness in motion. On the test tree, turning detail rose from 0.86 to 0.92 of the reference.
- **Post Target:** the Scene Target stays what Scene passes draw into. Post passes moved to a new target, which is breaking for a game's own post passes.
- **The seam is internal** until N2d's plug-in makes it public.
- **Review fixes:**
  - the Post Target is cleared where no View reaches;
  - phases come in whole periods of 8;
  - `TargetSize.Scaled` comes after `Fixed`.

**Follow-ups:**
- **N2d:** sky motion in the motion target, a reactive mask, inset offsets, and binding or sharpening per upscaler.
- **N4a:** a sharpness setting in the Quality table, and the tripwires for `taa` and `taa sharpen`.
- **GTAO's half-size texels at odd View offsets**, still open from N1b.
- **Terrain's pixel error** follows the Render Scale; measure it with the terrain follow-up.

## N2d. FSR 3.1 as an upscaler plug-in

**Result:** Built ([fsr-upscaler.md](../design/fsr-upscaler.md); research [nature-fsr-plugin.md](../research/nature-fsr-plugin.md)).
- **Package:** `CaelithasEngine.Rendering.Fsr`, `UseFsr()`, picked by `RenderingSettings.Upscaler = "fsr"`; TAAU stays the default and the fallback.
- **Native:** FSR 3.1.4 from AMD's FidelityFX SDK v1.1.4, built by `fsr.yml` for win-x64 and linux-x64, reproducible byte for byte.
- **Linux:** builds, loads and passes the headless tests on `ubuntu`. FSR does not run on lavapipe: its context creation returns `FFX_ERROR_BACKEND_API_ERROR`, and the fallback leaves TAAU upscaling with one warning. No Linux GPU is among the test machines.
- **NativeAOT:** the sample publishes for win-x64 with the plug-in, without trim or AOT warnings, the library beside the executable.
- **Quality, still tree at 67%** (`TemporalAaTests`, RTX 5090): FSR converges to a mean error of 0.0150 against the 100% reference, from one Frame's 0.0237.

**Measured** on the walk, 1920 × 1080 output at a Render Scale of 67%, High, Photoreal, one 20 s walk each after a warm-up. The upscale is `upscaler inputs` + `taa` + `taa sharpen` (FSR sharpens inside `taa`). Times are ms, p50 (mean):

| | GPU Frame | `upscaler inputs` | `taa` | `taa sharpen` | Upscale |
| --- | --- | --- | --- | --- | --- |
| RTX 5090, TAAU | 2.07 (2.27) | — | 0.081 (0.080) | 0.021 (0.021) | 0.10 |
| RTX 5090, FSR | 2.20 (2.37) | 0.009 (0.010) | 0.172 (0.179) | 0 | 0.18 |
| Laptop RTX 3070, TAAU | 9.94 (10.84) | — | 0.414 (0.459) | 0.114 (0.120) | 0.53 |
| Laptop RTX 3070, FSR | 10.31 (11.25) | 0.029 (0.035) | 0.958 (1.031) | 0 | 0.99 |
| AMD iGPU, TAAU | 236.0 (235.1) | — | 9.85 (9.86) | 1.82 (1.82) | 11.7 |
| AMD iGPU, FSR | 246.7 (244.7) | 0.22 (0.23) | 15.89 (15.91) | 0 | 16.1 |

- **Cost:** FSR's upscale costs about 1.8 times TAAU's on the NVIDIA GPUs (+0.08 ms on the 5090, +0.46 ms on the laptop, 3.8% of its Frame) and 1.4 times on the iGPU (+4.4 ms). Its shaders run their wave32 FP32 permutations: the engine enables neither FP16 nor subgroup size control.
- **iGPU:** AMD driver 26.11.2, High at 1080p runs at about 4 Frames a second (82 to 86 Frames in 20 s), so only its pass ratios mean anything.
- **Runs:** the 5090 and the iGPU in one desktop hold (16:29 to 16:56); the laptop (driver 617.14) through Remote Control, with a second FSR walk for `upscaler inputs` (0.029 ms) and a second TAAU one (9.97 ms GPU p50). No run logged an `Upscaler … unavailable` warning.

## N4b. Camera stops as named poses

**Result:** Built ([sample-measuring.md](../design/sample-measuring.md), [sample-game.md](../design/sample-game.md)). `--stop meadow`, `edge`, `interior` or `close` puts the player at a Camera Stop at once (`CameraStop`, `DawnScene.GoTo`): the start's place and heading, turned to the stop's azimuth and moved its metres ahead, at sunrise+150m, with no warp or walk, and the View cut. Meadow keeps the start's heading; Edge faces 255°; Interior and Close face 255° and go 100 m and 120 m. They replace the `--until sunrise+150m`, `--face 255` and `--advance` arguments sessions used before (N2a, N9c, N5d). **Rescoped** by the maintainer, 2026-12-19: no scene goldens, as lavapipe draws too slowly for whole-scene goldens to pay their CI time and the recapture every look slice would owe; the look is judged on real-GPU stills at the stops.

**Absorbed:**
- **#212:** the avocado joins the renderer only once its mesh is resident, so neither a missing Pack nor the Frames before the mesh streams in draw the fallback cube at 20 m.
- **#192:** the walk with TAA on no longer times out at its third `--settle` on main (54 s on a laptop RTX 3070), most likely since PC2 stopped fades holding back Visible. The LocalGpu morning run keeps TAA on.
- **#203:** on a 20 s capture through the stops the maintainer judged TAA's softness and clipping in motion "Is fine" (2026-12-19). The [HDR checklist](../design/hdr-checklist.md#results) passed on the laptop's panel with post after the resolve. The sky objects' jitter is not small and moved to [#220](https://github.com/ShyRed/CaelithasEngine/issues/220).
- **#162** stays open: its goldens drift only with a Generator's look, so freezing their maps saves recaptures but no correctness.

**Stills** on a laptop RTX 3070 (115 W, driver 617.14), 1920 × 1080, High, Photoreal, TAA, SDR, after `--settle`, in `artifacts/approvals/n4b/`. The RTX 5090 and the AMD integrated GPU were not used (the maintainer, 2026-12-19).

## N4c. Engine captures

Built ([research](../research/nature-engine-captures.md)): `--record <length>:<path>` writes consecutive presented Frames as numbered PNGs from the engine's own readback with the game's clock stepped 1/30 s a Frame (`Client.FixedFrameStep`), then an external ffmpeg for a `.mp4` or `.webm`; `--output-size WxH` renders into an output target of that size, which a `present` pass blits into the window; `TakeScreenshot` and `Record` name their window. `--record` beside `--measure` fails `Build()`.

- **Clip:** `--stop edge --settle --output-size 1920x1080 --hold Key/W --record 20:…/edge-walk.mp4` on a laptop RTX 3070 (115 W) after N9a: 600 Frames, 20.0 s, H.264 at an 8 Mbit/s cap, 20.4 MB, wind and N9a's shadows; the window was 1280 × 720 and HDR, the recording switched it to SDR and back. It doubles as N9a's deferred Edge capture with wind.
- **Still:** the same run's `--screenshot` at `--output-size 1920x1080` is exactly 1920 × 1080 (16-bit PQ, the panel being HDR).
- **Present pass:** 0.039 ms mean (0.016 to 0.54) for 1920 × 1080 into 1280 × 720, against the output pass's 0.115 ms, over the run's 2,334 timed Frames: an unmeasured run, so indicative. N11 measures at 1080p output with it ([sample-measuring.md](../design/sample-measuring.md#output-size-and-clips)).
- **DPI:** the sample declares PerMonitorV2 in a manifest; SDL3 asks for the same at start-up, so its 1280 × 720 window is 1280 × 720 real pixels at 150%. Opening it at the content scale is [#237](https://github.com/ShyRed/CaelithasEngine/issues/237).
- **#228** closes: DPI-aware, `--output-size` reaches 1920 × 1080 on the laptop, and cooked Packs in `artifacts/packs` are copied beside the sample's executable.
- **Follow-ups:** a draw-based present ([#235](https://github.com/ShyRed/CaelithasEngine/issues/235)), a test of the presented image ([#236](https://github.com/ShyRed/CaelithasEngine/issues/236)), Authority Ticks under a fixed step ([#238](https://github.com/ShyRed/CaelithasEngine/issues/238)).

## #320. Leaves and twigs against the sky

**Result:** Built ([temporal-aa.md](../design/temporal-aa.md#disocclusion)). TAA restarts a pixel whose nearer surface is gone only if that surface moved, so the jitter's misses of a leaf or a twig no longer make it blink.

**Measured** on a laptop RTX 3070 (115 W) at 1920 × 1080, High, Render Scale 67%, TAA, SDR, Edge stop, still camera and air: pixels in the crown band (1420 × 170 from (0, 320)) whose brightness varies by more than 80, 40 or 20 of 255 over 16 stills, the mean of two rounds in opposite order.

| Limit, px a Frame | Photoreal > 80 | > 40 | > 20 | Anime > 80 | > 40 | > 20 |
| --- | --- | --- | --- | --- | --- | --- |
| before | 813 | 2234 | 5527 | 903 | 2557 | 6282 |
| **0.1 (built)** | **14** | **457** | **2866** | **21** | **617** | **3629** |
| 0.25 | 17 | 447 | 2824 | 18 | 602 | 3613 |
| 0.5 | 15 | 457 | 2870 | 17 | 633 | 3728 |
| never restart | 12 | 434 | 2764 | 21 | 606 | 3615 |

- **48 Frames in a row** agree: over 80, 1047 to 19 in Photoreal and 1250 to 25 in Anime.
- **In the default wind** (7 m/s, 1/30 s a Frame) 88% of the leaf pixels move less than 0.1 px a Frame, and 99% less than 0.2 px, which is about 0.1 px at 60 Hz.

**Before and after with the same jitter phases, gusts and clouds,** 96 Frames in a row at 1/60 s a Frame, one take each. A blink is a jump of more than 40 of 255 and straight back, counted per Frame:

| | Photoreal > 80 | Blinks | Anime > 80 | Blinks |
| --- | --- | --- | --- | --- |
| Still air | 1052 → 21 | 68.5 → 0.0 | 1251 → 24 | 90.1 → 0.0 |
| Wind, 7 m/s | 2072 → 230 | 72.9 → 0.8 | 2137 → 216 | 74.5 → 0.9 |

In wind leaves really move, so part of what varies is no flicker. At 1/30 s a Frame the gain is smaller: 77 blinks fell to 19, in single takes whose gusts differed.

**Ghosts:**
- **Walking past near trees** (Close stop, 2 s): in the middle quarter of the picture 92 to 135 of 518,400 pixels differ from before by more than 20 of 255, with no trail to see.
- **The whole forest removed in one Frame** (Edge stop): dark edges stay along the hills and clouds behind it. 7,745 pixels lie more than 40 from before after one Frame, 2,379 after 8, 163 after 16 and 18 after 24, 0.4 s at 60 Hz.

**Cost** at the Edge stop, still air, High, Photoreal, two launches a build in the order after, before, before, after, two 10 s windows each, mean of the four p50s: `taa` 0.398 → 0.410 ms (+3%, the ranges of the windows don't overlap); GPU Frame 8.295 → 8.327 ms, whose ranges do. Anime, wind and walking were not measured.

**Goldens:** `taa-foliage`, `taa-foliage-anime` and `taa-foliage-67` recaptured from run 51348240842; only pixels at leaf and twig edges moved.

**Follow-up:** the weak variation that is left ([#353](https://github.com/ShyRed/CaelithasEngine/issues/353)).
