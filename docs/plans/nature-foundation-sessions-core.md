# Nature foundation sessions: rendering core

Status: **accepted**, none started · Session briefs N1a to N2d and N4a to N4b, the rendering core lane of the [nature foundation](nature-foundation.md). What each N builds, in full: [nature-foundation-slices.md](nature-foundation-slices.md). Rules every session follows: [nature-foundation-sessions.md](nature-foundation-sessions.md). **GPU:** M measures on the local GPU and never overlaps another M slice; C takes it briefly for captures; – needs none.

## N1. Thin G-buffer pre-pass

### N1a. Depth pre-pass with `EQUAL` shading

- **Goal:** every solid, cut-out, terrain and Impostor draw writes depth, an octahedral normal (RG16), roughness and a material and preset byte (RG8) in a pre-pass. Shading draws then test depth `EQUAL` with no `discard`. Under MSAA the pre-pass shares the sample count.
- **Scope:** `Rendering`: `Views/ViewPass*.cs`, `Views/Msaa.cs`, `Terrain/TerrainDraw.cs`, `mesh.slang`, `terrain.slang`, `impostor.slang`, `shading.slang`. Docs: `rendering.md` (it claims a pre-pass that is not built), `views-and-depth.md`.
- **Research first:** Horizon's pre-pass and `EQUAL` shading, and how cut-outs with alpha to coverage behave under it ([visual-foundation-rendering.md](../research/visual-foundation-rendering.md#2-the-frames-structure)); the vertex-invariance rules (`invariant` position) that `EQUAL` needs on both vendors.
- **Done when:** the foliage draw's GPU time falls at equal content in the walk (record before and after, p50 and p95); shaded pixels match the old path; nothing draws twice into colour.
- **Tests:** an extended `ViewTests` or `FoliageTests` Gpu test that reads back the normal and material targets against a CPU expectation for a fixture mesh; a still Frame allocates nothing.
- **Goldens:** none may change by more than a pixel's rounding; any that does is investigated, not recaptured blindly. Both presets.
- **Depends on:** nothing · **GPU:** M · **Effort:** 3 to 4 days.

### N1b. GTAO on the pre-pass

- **Goal:** GTAO reads this Frame's depth and normals instead of rebuilding normals from depth and lagging a Frame. Anime's edge pass keeps reading depth: a normal target for its creases stays an M7 row in the roadmap.
- **Scope:** `Views/AmbientOcclusion.cs`, `Views/ViewPass.Ambient.cs`, `gtao.slang`. Docs: `sky-ambient.md`.
- **Research first:** XeGTAO's input with a G-buffer normal against its depth-only path, and the cost difference.
- **Done when:** GTAO uses this Frame's targets, with no Frame of lag on a moving camera; GTAO's GPU time before and after is recorded.
- **Tests:** the GTAO crease and canopy assertions in `AtmosphereTests` hold; one assertion that GTAO follows a moved object in the same Frame.
- **Goldens:** GTAO-bearing goldens (`dawn-*`, `foliage-*`, `terrain-*`), both presets, recaptured and checked by eye.
- **Depends on:** N1a · **GPU:** C · **Effort:** 2 to 3 days.

### N1c. Motion vectors

- **Goal:** the pre-pass writes motion (RG16F) for every vertex path: the camera's previous View constants; each MeshInstance's previous transform; wind evaluated again at the previous clock time; terrain's previous morph; an Impostor's centre and frame blend.
- **Scope:** `Views/InstancePool.cs`, `instances.slang`, `Views/CameraView.cs`, `Views/FoliageWind.cs`, `wind.slang`, `Terrain/TerrainMorph.cs`, the pre-pass shaders. Docs: `gpu-culling.md` (previous transforms), `foliage.md`, `views-and-depth.md`.
- **Research first:** Karis on procedural animation's motion; how Unreal and Decima handle motion for camera-facing cards and dithered fades.
- **Done when:** motion matches a CPU twin on lavapipe; a still scene has zero motion everywhere; the rule "every vertex path writes motion and normals" is in `rendering.md` for M4.
- **Tests:** one property test (still scene, zero motion, across Seeds and stops) and one readback against the twin for a moving camera, a swaying tree and a morphing terrain Node.
- **Goldens:** none change; a motion Debug View golden is optional.
- **Depends on:** N1a · **GPU:** – · **Effort:** 3 days. Runs beside N1b: different files.

## N2. TAA with a Render Scale

### N2a. Jitter, history and the resolve

- **Goal:** TAA at 100% Render Scale: Halton (2, 3) jitter; an RGBA16F history; variance clipping in YCoCg; disocclusion rejection by depth and motion; resets on camera cuts, Zone and Reference Frame changes; a reactive mask; TAA as the firewall before bloom, Glare, local exposure, the histogram and the UI. MSAA turns off whenever TAA is on.
- **Scope:** a new `Views/TemporalAa.cs` and `taa.slang`; `Views/CameraView.cs` (jitter); `Views/HiZ.cs` and `Views/SunShadows.cs` (unjittered matrices); `Post/PostPhases.cs`; the settings in `RenderingFeature.cs`. Docs: `rendering.md`, `views-and-depth.md`, `foliage.md` (the known gap).
- **Research first:** Karis, Salvi and Unreal's TSR on clipping, the `1/(1 + luma)` weight and sharpening; how lavapipe goldens of a temporal pass stay byte-identical across runners.
- **Done when:** TAA costs at most 0.1 ms on the 5090 at 1080p; slice 23's shimmer is gone by eye at the three walk stops; Scripted Runs stay allocation-free.
- **Tests:** a Gpu test that converges a fixed scene over a fixed jitter sequence and compares it with a supersampled reference within a bound; a cut resets history.
- **Goldens:** renderer goldens keep TAA off. New `taa-*` goldens, converged from a fixed jitter phase. Both presets.
- **Approval:** capture at the three stops, TAA off against on.
- **Depends on:** N1b, N1c · **GPU:** M · **Effort:** 4 days.

### N2b. Temporal dither, fades and GTAO

- **Goal:** under TAA, cut-out dither and Detail Level fades use a per-Frame threshold offset, and GTAO accumulates through the same reprojection. Without TAA, the dither thresholds at one sample.
- **Also (from N1a):** inside a fade band both Detail Levels shade where their triangles coincide, as the shading draws test `EQUAL` without the dither ([depth-prepass.md](../design/depth-prepass.md#known-limits)). Remove the double shading if the reworked fade allows it cheaply, or measure and keep it.
- **Scope:** `mesh.slang`, `impostor.slang`, `gtao.slang`, `Views/AmbientOcclusion.cs`. Docs: `foliage.md`, `sky-ambient.md`.
- **Research first:** Wyman and McGuire's hashed alpha; blue-noise against hashed thresholds under TAA.
- **Done when:** the Close stop's leaves read as soft coverage, not pixel noise, in motion; GTAO's resolution or cost can drop at equal look.
- **Tests:** a property test that the dither threshold sequence averages to the coverage over its period.
- **Goldens:** `foliage-*`, `impostor-trees*` and the `taa-*` goldens.
- **Approval:** a Close and Edge capture, before against after.
- **Depends on:** N2a · **GPU:** C · **Effort:** 2 to 3 days.

### N2c. Render Scale and the upscaler seam

- **Goal:** `RenderingSettings.RenderScale` from 50 to 100% sizes every target before the resolve, TAA upscales to output (TAAU), the texture mip bias follows, and an upscaler seam takes exactly FSR's inputs.
- **Scope:** `RenderingFeature.cs`; target sizing in `Views/ViewPass.cs`, `Views/HiZ.cs`, `Views/AmbientOcclusion.cs`, `Post/BloomChain.cs`, `AutoExposure.cs`, `Views/SunShadows.cs` (first-View fit); `Views/TemporalAa.cs`. Docs: `rendering.md`, `views-and-depth.md`.
- **Research first:** FSR 2 and 3.1's input contract, so the seam fits it; TAAU's reconstruction filter at 50 to 67%.
- **Done when:** the walk at High and 67% shows no visible blur against 100% at the stops; the per-pixel passes' time falls by about the area ratio; record the numbers.
- **Tests:** an extended settings test that every target follows the scale; one Gpu test at 50%.
- **Goldens:** one `taa-*` golden at 67%.
- **Approval:** stops at 67% against 100%.
- **Depends on:** N2b · **GPU:** M · **Effort:** 3 to 4 days.

### N2d. FSR 3.1 as an upscaler plug-in

- **Goal:** AMD's FSR 3.1 upscaler behind N2c's seam, as an optional plug-in package. Our TAAU stays the default, and the fallback whenever the plug-in is absent, fails to load, or the device lacks what it needs. No frame generation.
- **Scope:** a new package, `CaelithasEngine.Rendering.Fsr`, with its row in the package layers of `architecture.md` and the architecture tests; a native build of the FidelityFX SDK's FSR 3.1 Vulkan backend from a pinned commit, built in CI as `texenc.yml` builds `caelithas_texenc`, for win-x64 and linux-x64; `LibraryImport` interop; the notices; the seam in `Views/TemporalAa.cs`. Docs: `rendering.md`, `views-and-depth.md`.
- **Research first:**
  - the FidelityFX SDK's licence (expected MIT) and every library it bundles;
  - whether its Vulkan backend builds and runs on Linux, where AMD's support is not official;
  - its C API, and how it takes our device, command buffer and images with no reflection, so the plug-in stays NativeAOT and trim safe;
  - its shader blobs, memory, and the reactive and transparency masks.
- **Done when:** FSR's cost at 1080p output from 67% is recorded beside TAAU's on the 5090, the laptop and the iGPU; the maintainer has compared the two at the three stops; switching at run time allocates nothing per Frame; a missing native library falls back to TAAU with one log line.
- **Tests:** a headless test of the fallback; a Gpu test that the plug-in upscales on lavapipe if the SDK runs there, else on the local GPU only, as the pull request says.
- **Goldens:** none; TAAU keeps the golden path.
- **Approval:** stops at 67%, TAAU against FSR, with a capture.
- **Depends on:** N2c · **GPU:** M · **Effort:** 4 to 5 days. If Linux or AOT fails, it ships for Windows only, or moves out of the phase (risk 10).

## N4. Budget baseline and scene goldens

### N4a. Per-pass tripwires and the Quality table

- **Goal:** the Quality presets take the budget research's table (Render Scale, upscaler, grass distance, cascades, GTAO, clouds); the measuring run reports p50 and p95 per pass and flags each pass over its tripwire; the High tripwire is 2.3 ms p95, and Low gets its target on the integrated GPU.
- **Scope:** `RenderingFeature.cs` (Quality), the sample's `--measure` and settings; `docs/design/sample-game.md`; a new `nature-results-baseline.md`.
- **Research first:** N0b's laptop and iGPU numbers; split the 2.3 ms into pass shares (early draw, foliage, grass, shadows, GTAO, TAA, sky, post).
- **Start-up:** the measuring run also records terrain streaming start-up on the laptop and the 5090, with a cold and a warm Asset Cache: wall time from Play to the first View's terrain complete (no Surface Chunk pending for it), chunks in flight, and chunks integrated per Frame. On the laptop the dawn sample's first view took about 13 s, with Generation at `TerrainOptions.Threads = 2`, below normal priority, saturated at the 64-chunk in-flight cap (risk 12).
- **Done when:** the results doc shows per-pass numbers at High 67% on the 5090, the laptop's per pass at High 67%, the start-up times, and Low on the iGPU with its caveats; the maintainer has fixed the Low target.
- **Tests:** a settings test of the table.
- **Goldens:** none.
- **Depends on:** N2c, N0b · **GPU:** M · **Effort:** 2 to 3 days.

### N4b. Scene goldens at the camera stops

- **Goal:** the Meadow, Edge and Interior stops as named poses: single-Frame fixed scenes, pre-placed with no streaming wait, captured on lavapipe and compared by FLIP; or, where a stop needs the whole game, captures on the local real GPU, outside CI ([ci-pipeline.md](../design/ci-pipeline.md#ci-tiers)).
- **Scope:** `tests/CaelithasKingdoms.Tests` and its `Goldens/`; a way to pre-place the sample's scene at a stop without streaming.
- **Done when:** the maintainer approves the three goldens; their FLIP bounds are recorded.
- **Goldens:** `scene-meadow`, `scene-edge`, `scene-interior` (new).
- **Depends on:** N3c, N4a · **GPU:** – (CI capture) · **Effort:** 1 to 2 days.
