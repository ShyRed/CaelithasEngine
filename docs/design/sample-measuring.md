# Measuring the sample

How the sample's Scripted Runs measure the GPU budget: `--measure` and its segments. The phase's rule for how much to measure is in [nature-foundation-sessions.md](../plans/nature-foundation-sessions.md) ("Measure no more than the question needs"). How the walk was first measured: [m3-results-sample.md](../plans/m3-results-sample.md).

## One window: `--measure`

`--measure <length>:<path>` records every Frame of a window and writes one JSON (`MeasureStep`): per-pass, View-part and clouds-part (`cloudPartsMs`: the shadow map, the sky light's trace, the trace, reprojection, edges, the sun and the sky light's sum, the first three overlapping) p50, p95, mean and max, GPU Frame, main-thread and Frame-interval times, draw and triangle counts, the cached shadow cascades redrawn whole (`shadowCascadesRedrawn`), the Ground Cover map's redraws in the window for its centre and for its Nodes (`groundCoverRecentres`, `groundCoverNodeRedraws`), the most grass cards in a Frame (`grassCards`) and the Frames whose grass lists overflowed (`grassOverflowFrames`), the forest's counts, slow Frames, the tripwires, and what it ran with (GPU, driver, Quality, size, TAA, Render Scale, upscaler). A length is seconds (`20`, `20s`) or measured Frames (`3000f`); the percentiles always skip the first 4 Frames, whose GPU timings belong to Frames before the window. `--measure 0:<path>` right after Play measures start-up instead (against its bars only [in the NativeAOT build](#start-up-in-the-nativeaot-build)), until the forest has settled and the terrain is quiet. It writes, in seconds from Play, the first terrain Node drawn, the terrain complete, the first trees drawn (`firstTreeSeconds`, their own meshes or Stand-ins; `firstTreeFromNodeSeconds` counts from the first Node holding trees being placed), the near reach Placed and Visible look at (`forestVisibleReachMetres`) and each step of the forest's Readiness (`forestPlacedSeconds`, `forestVisibleSeconds`, `forestSettledSeconds`; -1 for one not reached), with the Frames slower than 60 fps meanwhile. `forestMeshSeconds`, every variant's own mesh made at a rung, replaced `forestAssetSeconds`, every Asset made, which the forest no longer waits for ([progressive-content.md](progressive-content.md#how-it-is-measured)).

`--measure-frames` before a `--measure` also writes every measured Frame's times beside each of its JSONs, as `walk.frames.csv` for `walk.json`: the GPU Frame, the main thread and the interval, every pass, the first View's parts (`views/GrassDraw`) and the clouds' (`clouds/…`), in ms. It also holds the Generation pool's busy threads, waiting requests and threads in a run that takes several (`generationBusy`, `generationQueued`, `generationTeam`); the JSON has their percentiles. Use it for a group of parts: sum them per Frame, then take the percentile. Adding up the parts' p95 is wrong, because on the laptop each present costs one or two pulses of about 0.45 ms that fall on whichever pass is running ([#383](https://github.com/ShyRed/CaelithasEngine/issues/383)). A single pass's p95 can be that much too high for the same reason, and its p50 too when the pulse keeps hitting it (`EarlyDraw`: 0.33 or 0.80).

A timed window presents uncapped, with the swapchain's VSync off and never saved, so a GPU the display would pace does not idle and change its clocks between Frames. Start-up keeps the game's vsync, as its Frame rate paces the streaming it measures. Every output names its `presentMode`. A display or driver cap still applies: the desktop's driver holds the RTX 5090 at 60 fps, a setting no run changes. GPU times there spread about 20%, so precise GPU comparisons belong on the laptop, which is GPU-bound. The AMD integrated GPU runs a whole launch at one of two speeds (15.7 or 21.1 ms for one scene): compare only launches of one speed.

Every output also has `launchSeconds`, the time since the process started, and on NVIDIA GPUs `gpuSensors`: graphics and memory clocks, power and temperature over the window, from one `nvidia-smi` that prints them once a second (`--loop-ms`), read on a worker thread (`GpuSensors`), so no process starts inside a window. These are only read: no run changes a GPU's clocks, power limits or driver settings. On other GPUs, or without `nvidia-smi` (the AMD integrated GPU, lavapipe), the output has no `gpuSensors`, and the log says why once.

## Start-up in the NativeAOT build

The start-up bars count on the build players get ([progressive-content.md](progressive-content.md#how-it-is-measured)). Publish it as the nightly does, with the cooked Pack in `packs` beside the executable, and check one `--screenshot` before measuring:

```bash
dotnet publish samples/CaelithasKingdoms/CaelithasKingdoms.Game -c Release -r win-x64 -o artifacts/aot/CaelithasKingdoms.Game
```

## Wind

Since the sample's default wind (7 m/s, [sample-game.md](sample-game.md#the-forest-m3)), measured walks sway: foliage vertices and shadow cascade 0's casters (not on Low, where it is cached) move, and the wind widens their cull bounds by the most it moves them, while N9a's cached cascades keep the rest pose. The wind's clock is the game's, which a return to the mark doesn't reset, so alternating rounds meet different gusts. Numbers from before it ran in still air, so they are not strictly comparable: compare with `--wind 0` for still air, or re-measure.

## Output size and clips

`--output-size 1920x1080` renders at that size whatever the window's (`RenderingOptions.OutputSize`, N4c): every target follows it, the Render Scale's included, and `size` in the output says it. A `present` pass then blits it into the window, timed in the per-pass list: about 0.04 ms for 1080p into 1280 × 720 on a laptop RTX 3070, unmeasured ([results](../plans/nature-results-core-2.md#n4c-engine-captures)). It is the one difference from a 1080p window, so runs at `--output-size 1920x1080` compare with 1080p windows less that pass. A run that measures, captures or ends by itself (`--quit`, `--timeout`) has a window of 1280 × 720 real pixels at any display scale (the sample is DPI-aware), so its numbers compare across machines and only `--output-size` reaches 1080p. The player's own window opens at the display's scale (`KingdomsGame.MainWindow`, [platform.md](platform.md#windows-and-displays)).

Clips come from `--record <length>:<path>` (seconds or `600f`), never a screen grab: PNGs at a fixed clock step of 1/30 s, then ffmpeg for a `.mp4` or `.webm`, in SDR. Once the clip is made its PNGs are deleted, as half a minute of them takes gigabytes; a path without an ending, such as `20:out/walk`, writes the PNGs alone and keeps them, for counting pixels. It can't share a launch with `--measure`. `--turn <degrees a second>` pans the camera steadily for a clip, as across the clouds (`--turn 6`). A run started with `dotnet run` after a cook finds the Pack: the build copies `artifacts/packs/*.cpack` beside the executable.

## The same still twice

Two launches of one build give the same still at a camera stop in still air, but for one level in a few sky pixels: `--wind 0 … --stop edge --settle --screenshot out/edge.png` ([#244](https://github.com/ShyRed/CaelithasEngine/issues/244)). So a before/after sheet shows the change and not the launch. `--settle` sees to it with 288 Frames at its end, about 5 s at 60 fps: the exposure closes in for 96, then it is held on a hundredth of an EV and the camera cuts, and 192 more bring every still to the same step of every cycle.

Pixels that differ between two launches with `--wind 0`, at all and by more than 2 of 255:

| Stop | RTX 5090, High, before | After | AMD integrated GPU, Low, after |
| --- | --- | --- | --- |
| `meadow` | 56.7%, 5.3% | 0.14%, none | 24 pixels, none |
| `edge` | 2.2%, under 0.01% ¹ | 0.04%, none | 53 pixels, none |
| `interior` | 54.8%, 6.6% | 2 pixels, none | 15 pixels, none |

¹ Both launches happened to stop at the same jitter phase.

**What made them differ,** one cause let loose at a time on the RTX 5090:

| Cause | Differ | By more than 2 |
| --- | --- | --- |
| TAA's jitter one or two phases apart, as each launch settles after another number of Frames | 19 to 53% | 1.3 to 8.3% |
| The clouds at another step of what they refresh a part a Frame | 3 to 7% | under 0.01% |
| The exposure, still closing in by some 0.00001 EV | 0.2 to 4% | under 0.01% |
| TAA's history from before the settle | 1.6% (`interior`) | under 0.01% |
| The clouds' shadow map, which blends some 1,000 Frames, on the sea and far hills | 0.1 to 1% | up to 0.04% |
| Universe Time in the captured Frame, the cached shadow cascades, the wind's clock in still air | none | none |

**What still differs:**
- **The sky by one level** (two in single pixels), in the share above. It fades with the held Frames: with 384 instead of 192 none was left at `meadow`, for 3 s more a still.
- **Wind.** Leaves, grass and clouds move by a clock that runs with the app's, so at `edge` in the default wind 80% of the pixels differ, 55% by more than 2. Take stills to compare with `--wind 0`.
- **A still without a `--settle` right before it,** and a `--record` after its first Frame: what moves then follows the real clock.
- **Another GPU, driver or Quality.** Only launches at the same settings on one GPU compare this way.

## Settings for a whole run

`--settings Quality=Low,Upscaler=fsr` starts the sample with these settings over the player's ([#403](https://github.com/ShyRed/CaelithasEngine/issues/403)), so `--measure 0:`, `--screenshot`, `--record` and `--descend` draw with them from the first Frame. The names and values are a segment's (`--measure-segment`, below), and settings read only at the start work too, though `--device` names a GPU more safely: it fails when none matches. A renderer setting it names holds for the whole run, over the Quality's and over a segment's Quality; a segment that names the same setting wins. One flag names them all. A name the settings file doesn't have or a value it wouldn't take fails before a window opens; what the file takes acts as it does there, so `RenderScale=9` is clamped and an unknown `Upscaler` logs a warning. A `--measure` output lists them as `settings`.

A Scripted Run that names no Quality, over a settings file that holds none, draws at High on every GPU, not at the one the first start would pick ([sample-game.md](sample-game.md#the-forest-m3)).

A run with `--settings` never writes, creates or deletes the settings file, not even from the Settings screen. Two choices stay other flags': a Scripted Run draws in SDR unless `--hdr` says otherwise, and a timed `--measure` presents uncapped, whatever `Hdr` and `VSync` say here.

## Several settings in one launch: segments

Most of a measured run is start-up: launching, loading or generating Assets and streaming the terrain. `--stop <name>` puts the player at a [camera stop](../plans/nature-foundation-sessions.md#visual-checkpoints-with-the-maintainer) at once (`CameraStop`), so no run warps or walks there. A launch per setting repeats all of that, so one launch measures a list of **segments** instead:

```text
--expect-focus Play --press Key/Enter --stop edge --settle
--hold Key/W --hold Key/ShiftLeft
--measure-segment high:Quality=High --measure-segment medium:Quality=Medium
--measure-repeat 2 --measure-warm-up 10
--measure 20:out/quality.json
--release Key/ShiftLeft --release Key/W --quit --timeout 1800
```

| Step | Sets, for the next `--measure` |
| --- | --- |
| `--measure-segment <name>:<Key>=<Value>,…` | One segment: its name, used in its file names, and its settings by the settings file's own names. `KingdomsGraphics` first (Quality, Shading, Density, TemporalAa, RenderScale, Sharpness), then `RenderingSettings` (Upscaler, Shadows, AmbientOcclusion and the rest). `Rendering.<Key>` names the renderer's where both have one. `Feet=false` walks without pressing the grass ([grass-interaction.md](grass-interaction.md)); settle over 20 s with it, so an earlier run's trail has risen. `Walkers=false` hides the stone walkers. A segment presents uncapped unless it names `VSync`, so `VSync=true` measures it capped on purpose. `Length=3000f` gives the segment its own length, and `Pace=40` its own pace in m/s. Names are unique. |
| `--measure-repeat <n>` | Rounds: every segment runs `n` times, round-robin, so two segments give A, B, A, B. |
| `--measure-warm-up <length>` | One run of the first segment before the first round, above zero, measured and discarded. |
| `--measure-settle <seconds>` | The least settle before each run, 1 s by default. |

Without any of these steps, `--measure` works as before. With only `--measure-repeat` or `--measure-warm-up`, it repeats the current settings: a baseline's three runs in one launch. A key or value the settings file would not take fails when the command line is read, not at the end of a long run, and these steps without a `--measure` after them fail the run.

### The same walk

The first Frame of a segmented `--measure` marks the walk (`DawnScene.MarkWalk`): the player's place, heading, pitch and pace, the eye's ease over the ground, and Universe Time with its rate. Each run returns there (`DawnScene.ReturnTo`) before it measures, with the walk and Universe Time held. The held Actions (`--hold Key/W`) then carry the player along the same straight line at the same pace, so every segment walks the same path under the same sun. The return cuts the camera, so TAA's history starts again in the settle and never in the window. The settle holds Universe Time's rate too, so a mark taken while time warp eases still starts every window at the same rate.

When the segments place different forests (their density, reach or grass differ), every run places its forest anew at the mark, so each round of a segment starts from a fresh placement rather than from what the run before streamed along the path. When they all place the same forest, it stays, warm from the warm-up.

### Settling between runs

A run switches its settings over the player's on its first Frame: the `KingdomsGraphics` and `RenderingSettings` records, the forest placed again when its fields change, a new Ground Camera. Whatever a setting recreates (targets for a new Render Scale, the upscaler, pipelines for a new MSAA, the swapchain for uncapped presents) is recreated then. The run then settles at the mark, unmeasured, until all of these hold:

- streaming is quiet for 3 Frames in a row, as `--settle` waits: no Surface Chunk requested or integrated, ground textures and the model resident, the forest settled;
- the exposure holds still by the game's clock, as `--settle`'s does (`ExposureSettle`): its half-second means move under 0.01 EV a second twice in a row. A meter that never holds still, as dappled light under wind makes it on a slow GPU, gives up after 30 s with a log line, and the run's `exposureStill` is false;
- at least 30 Frames and `--measure-settle` seconds have passed, so TAA has converged and new pipelines are warm.

Only then do the walk and Universe Time go on and the window opens. Settling and measuring Frames allocate nothing. Each run's settle Frames and seconds are in its output, apart from the window's.

### Output

`--measure 20:out/quality.json` writes `out/quality.<segment>.<round>.json` per measured run, in the one-window format with a `segment` object (name, round, settings, length, settle). `out/quality.json` is the launch's index: every run in order, the warm-up first, with its file, settle, window, GPU Frame p50 and p95, `launchSeconds` for the whole launch and `segmentedSeconds` from the mark to the end. The player's settings come back after the last run, so the settings file keeps them.

### Limits

- Settings that take effect only at the next start, such as `Device`, cannot be segmented; `--settings` sets them for a launch.
- The settle waits for streaming like `--settle`. Segments that place different forests (High against Medium differ in density) place one at every switch, with the Asset Cache warm: 10 to 60 s of settle on the RTX 5090. Segments with the same forest, such as TAAU against FSR or two Render Scales, settle in seconds.
- One A/B/A/B pair of 20 s walks with a 10 s warm-up took 482 s of wall time on the RTX 5090, 227 s of it start-up. Four launches would take about 990 s, and each further segment or round costs about 20 s plus a settle instead of a launch.
- Runs on one launch share its heat: a laptop's clocks still drift over the launch, which is why rounds alternate and `gpuSensors` is recorded.
