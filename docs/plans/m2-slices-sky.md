# M2 slices: sky, exposure and the dawn sample

Status: all done (slices 17 to 20) · Slices 17 to 20 of the [M2 plan](m2-a-world-to-stand-on.md). Other slices: 1a to 2 in [m2-slices.md](m2-slices.md), 3 to 6 in [m2-slices-universe.md](m2-slices-universe.md), 7 to 8b in [m2-slices-assets.md](m2-slices-assets.md), 9 to 11 in [m2-slices-import.md](m2-slices-import.md), and 12 to 16 in [m2-slices-rendering.md](m2-slices-rendering.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 17. Sky rendering

- In `Rendering`:
  - **Pre-exposure:** the FP16 Scene Target is pre-exposed with a fixed `Exposure.Ev100`, and exposure is applied there. [hdr-output.md](../design/hdr-output.md) gets updated to say so.
  - **Shared tables:** GPU transmittance and multi-scatter tables per body.
  - **3D targets:** 3D and storage targets in the render graph. [render-graph.md](../design/render-graph.md) gets updated.
  - **Per-View:** the sky-view table and aerial perspective froxels, 32³ at 4 km a slice.
  - **Composite:** sky composite and aerial perspective on slice 12's test scene.
- Measured:
  - GPU tables match the CPU reference by a PSNR floor on lavapipe;
  - Atmosphere GPU time on the local GPU (target 0.3 ms);
  - a dawn golden on lavapipe.
- Research first: froxel depth distribution for ground views; how Unreal handles the Scene Target's pre-exposure with FP16 overflow at the sun.

**Result:** built as specified in [atmosphere-and-sky.md](../design/atmosphere-and-sky.md#gpu-passes), with squared froxel slices to 128 km ([research](../research/sky-rendering.md)) and a CPU aerial-perspective reference. Measured there; GPU 0.072 ms at 1440p. Not done: sky ambient.

### 18. Sky Objects

- In `Rendering`:
  - **Sun disc:** with limb darkening, clamped below FP16's range.
  - **Moon:** a disc with phase, Lommel–Seeliger shading and earthshine, from `E = E_sun · p · (R/d)² · Φ`.
  - **Stars:** from `GalaxySky.Query`, as energy-conserving Gaussian splats in HDR. Transmittance gives extinction, plus a contrast fade at dawn.
  - **Galaxy glow:** the band from far Sectors.
  - **Brightness multipliers** for moonlight, starlight and the galaxy glow, per [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md). Values stay in lux and cd/m², so exposure and HDR keep working. A 5° moon reflects about 100 times the light of ours, and the multiplier makes that a choice.
- Measured:
  - full-moon illuminance within 10% of 0.31 lux for a physical moon of lunar size, with multiplier 1;
  - star splats conserve energy under sub-pixel motion, checked by a property test on the CPU splat;
  - a night golden on lavapipe.
- Research first: the moon's opposition surge and albedo for a generated moon; star twinkling (and whether reduced motion turns it off).

**Result:** built as specified in [atmosphere-and-sky.md](../design/atmosphere-and-sky.md#sky-objects) ([research](../research/sky-objects.md)). The moon summed over its shaded disc gives 0.31 lux full and 0.029 at quarter, within 10%; Lommel–Seeliger alone would be four times too bright at quarter, so the disc follows Allen's phase law. The opposition surge is left out: about 20% within 0.25° of full, a few percent out to a few degrees. Twinkle stays on by default, and a game turns it off under reduced motion. The star query never runs on the main thread: a worker owns `GalaxySky` and queues its output to `SetStars`. Suns and moons under 3 px fade into splats that keep their light. `sky objects` costs 0.039 ms at 1440p with 9,798 stars. Not done: Sky Objects without an Atmosphere, moonlight on meshes, the moon's Surface, planets in the sky.

### 19. Exposure and dawn

- **Aerial perspective** on the terrain Surface, from slice 17's froxels.
- **Exposure:** histogram auto exposure with adaptation speeds for dark and light, clamped to a range per scene, and a setting for a fixed EV.
- **Dawn tuning:** tune the scene from dusk to dawn: stars visible at night, the moonrise readable, and the sun not clipping at sunrise.
- **HDR checklist:** gains a dawn scene with paper white for the UI, sun highlights below peak, and the SDR fallback.
- Measured:
  - exposure converges within a set number of Frames on a scripted light step;
  - the auto exposure histogram allocates nothing;
  - goldens at night, at moonrise and at sunrise.
- Research first: the luminance histogram in compute (Unreal, AMD's FidelityFX luminance pyramid); eye adaptation curves for night vision.

**Result:** see [exposure.md](../design/exposure.md) ([research](../research/auto-exposure.md)). `Renderer.AutoExposure` (null keeps the fixed `Exposure`) meters a 128-bin log-luminance histogram two Frames late on the CPU: the mean between the 75th and 95th percentile goes to Middle Grey, within a clamp per scene, adapting at 3 EV/s towards light and 1 EV/s towards dark, exponentially within 1.5 EV. An 8-stop light step comes within 0.1 EV in 212 Frames towards light and 634 towards dark at 60 Frames a second; on the GPU at 10 Frames a second of fake time, within 0.25 EV in 33 and 94 Frames, with a metered shift of 7.97 EV for 8. The histogram path allocates nothing, and `exposure` costs 0.013 ms at 1440p. Goldens at night, moonrise and sunrise over terrain: night and moonrise sit on the EV100 −4 clamp, so they show the clamp, not the meter; sunrise meters to 12.96. "The sun not clipping" is tested as: only the sun's splat clips, inside a 17 px box. Aerial perspective already reached the terrain through the composite: the paler far ridges at sunrise show it in the goldens only, and no test measures it. The HDR checklist has a dawn scene, not yet run on a panel. Not done: scotopic tint, bloom and glare, an exposure per View, haze past 124 km, and revisiting the 75th-percentile default once sky ambient lights the ground.

### 20. Dawn sample

- `CaelithasKingdoms.Game`:
  - **Play:** generates the Universe from the sample's Recipe and puts the player on the home body before dawn, at the place and time from the rise search.
  - **The moon:** the Recipe pins its apparent size (about 5°) and our moon's period, and sets the moonlight multiplier. Both are tuned by eye on the local GPU, and the slice note records the values.
  - **Controls:** the ground camera walks by Actions, and a time-warp Action exists.
  - **Assets:** the cooked `.cpack` gives the ground textures and one glTF model on the ground.
  - **Back to the menu:** Escape or Start opens a pause Screen with Resume, Settings and Main menu.
- The exit criterion's Scripted Run in the nightly `gpu-tests` job. The Game stays in `aot-publish`. The HDR checklist's dawn scene is run on the local GPU.
- Measured on the local GPU at 2560 × 1440: a dawn Frame within 4 ms GPU and 4 ms CPU, the terrain Surface within 1 ms GPU, and the Atmosphere within 0.3 ms GPU.
- Answers ([testing-and-ci.md](../design/testing-and-ci.md#open-questions)): how long the dawn Scripted Run takes on lavapipe.
- Research first: how other games present a time-of-day start (skip, fast-forward, a calm first minute); motion comfort for walking cameras on curved ground.

**Result:** see [sample-game.md](../design/sample-game.md) ([research](../research/dawn-sample.md)). `DawnRecipe.Sample` pins a 5° moon with our moon's period over a 24-hour day around a 1.08 M☉ star, and the Rise Search puts moonrise 3 h before sunrise at 40° north. The player starts 30 min before moonrise, facing it: a crescent (phase 132°) rises in the east, and the sun follows 3 hours later. Tuned by eye on the RTX 5090: moonlight 0.0002 of physical, starlight 10, galaxy glow 20. At 0.002 the low moon clipped to one orange disc, and at 0.00005 the crescent faded into the earthshine. Universe Time runs at 20×; Time Warp eases to 300×, or 60× whenever the sun is above 6° below the horizon (twilight and day). Walking is 1.4 m/s (3 m/s sprinting) with eased starts and turns, no head bob, a 65° field of view, and pitch held within ±85°. New engine pieces: `TerrainMaterial` (textures for shore, flat and steep ground, tiled per Node so that both of its samples join where Nodes of a face meet; cube-face edges show a seam; [terrain-rendering.md](../design/terrain-rendering.md#ground-textures)) and the Scripted Run steps `--hold` and `--release`. `DawnRunTests` plays the morning with fake time under validation, compares screenshots at night, at moonrise and after sunrise (after walking about 4 m) with the `llvmpipe` goldens `morning-*`, and checks that a Frame on the ground allocates nothing. The goldens come from nightly run 49176245751 (Mesa 26.2.4 lavapipe, [README](../../tests/CaelithasKingdoms.Tests/Goldens/README.md)). On lavapipe the run takes 221 s for 544 Frames, which answers the open question in [testing-and-ci.md](../design/testing-and-ci.md#open-questions). Measured at 2560 × 1440 in Release on the RTX 5090 (driver 617.14), 600 settled Frames each at night, moonrise and sunrise: GPU Frame 0.40 to 0.44 ms (budget 4); main-thread CPU 0.34 to 0.42 ms mean, 0.57 ms at the 95th percentile, not counting waits on the swapchain (budget 4); terrain at most 0.26 ms, the whole `views` pass with the model (budget 1); Atmosphere 0.06 to 0.10 ms, `atmosphere` plus `sky` (budget 0.3). The HDR checklist's dawn scene ran in SDR only, because this machine's OS HDR was off ([hdr-checklist.md](../design/hdr-checklist.md#results)). **M2's HDR check is waiting on a person at an HDR panel**: steps 1 to 6 and the PQ parts of step 7.

Not done:
- moonlight and skylight on the ground, so the ground stays black until sunrise (exposure's sky-ambient follow-up);
- mouse look;
- an on-screen warp readout.

From the research, not built:
- hold-to-warp as a setting;
- a turn-sensitivity slider and a field-of-view setting;
- Scripted Runs setting the rate directly (they press the Time Warp Action);
- a critically damped follow of the ground's height (it is first-order).
