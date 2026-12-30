# Exposure

Status: fixed exposure built (M2 slice 17); histogram auto exposure and the dawn tuning built (M2 slice 19); night vision's adapted luminance (M3 slice 22); the metering band retuned (M3 slice 21); the compensation curve (N9c); metering for the land (#248); a low sun's own curve (#451) · Package: `CaelithasEngine.Rendering` · Code: `Exposure`, `AutoExposure`, `Renderer.Exposure`, `Renderer.AutoExposure`, `ExposurePass`, `ExposureMeter`, `engine/shaders/exposure.slang`

How the camera's **Exposure** is chosen each Frame: fixed, or metered from the scene and adapted over time as an eye does. Pre-exposure itself, the FP16 cap and the final pass are in [hdr-output.md](hdr-output.md#exposure); the physical units the sky is drawn in are in [atmosphere-and-sky.md](atmosphere-and-sky.md#units-and-exposure). Research: [auto-exposure.md](../research/auto-exposure.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Fixed or auto | `Renderer.AutoExposure` null keeps `Renderer.Exposure` fixed (the default); set, the exposure adapts | Goldens, cut-scenes and tools want a fixed EV; a walk from night to day wants an eye |
| Where it runs | The GPU counts a histogram; the CPU meters it two Frames late and adapts | The CPU already pre-exposes lights and sky in doubles (slice 17); the adaptation runs on the app's clock, so tests use fake time |
| Histogram | 128 bins of log2 pre-exposed luminance, −14 to +6, each pixel split between two bins; bin 0 is black | Pre-exposed values sit near Middle Grey whatever the EV, so the range follows the scene; the split stops flat scenes from hunting |
| Cost | One pixel of each 2 × 2, shared-memory atomics, counted in device memory and copied (512 B) to a host buffer per frame slot | 0.013 ms at 1440p on an RTX 5090; atomics straight into host memory cost 0.16 ms |
| Metering | The mean log luminance between the 10th and 90th percentile goes to Middle Grey (0.18), less `Compensation` (0) | Unreal's and Bevy's default window. The 60th to 95th held little but clouds and sky, and the land fell 2 to 3 stops under grey ([#248](https://github.com/ShyRed/CaelithasEngine/issues/248)) |
| Sky | A pixel no surface covers counts 0.1 of a surface's (`SkyWeight`) | The player looks at the land, and how much sky is in view should not set its brightness; a view of sky alone still meters |
| Adaptation | A steady speed, then exponential within 1.5 EV; 3 EV/s towards light, 1 EV/s towards dark | Unreal's transition; eyes adapt to light in seconds and to dark in minutes, compressed for play |
| Compensation curve | `CompensationCurve`, stops by the scene's level against the open light the Atmosphere's sky ambient names, empty by default; `AutoExposure.Landscape` keeps a forest up to 1.5 stops under grey | A meter puts any scene at grey, so a forest's shade read as bright as a meadow; Unreal's curve, keyed on light as Ghost of Tsushima's exposure is (N9c) |
| Low sun, bright ground | `LowSunCurve` instead while the sun stands under 8°, blended into the day's up to 16°; null by default. `Landscape` lets the sky set the exposure at sunrise and shows salt and snow up to a stop over grey by day ([exposure-by-light.md](exposure-by-light.md)) | Dark land at sunrise lies as far above the open light as salt or snow at noon: only the sun tells them apart |
| Firelight | What a `LocalLight` lights at night is held at or under a number of stops over Middle Grey, by its share of the picture ([exposure-at-night.md](exposure-at-night.md)) | The black around a fire would open the exposure until the lit part is white |
| Clamp | `MinEv100` to `MaxEv100` per scene, −6 to 17 by default | Without it a night is metered up to day |

## The loop

Each Frame, before anything is prepared, the renderer pre-exposes with the adapted EV100, and the `exposure` pass (compute, `RenderPhase.PostProcess`, so after every Scene pass) counts the Scene Target with that EV recorded for its frame slot. When the slot comes round, its fence has signalled: `ExposurePass.Collect` reads the counts, meters them against the EV that Frame was drawn at, and moves the EV towards the result by the time since the last Collect, on the app's `TimeProvider`. Nothing waits and nothing allocates.

So a histogram exposes the Frame three later: 50 ms at 60 Frames a second, against adaptation times of 0.5 to 1.5 s. The meter's result is a property of the scene (its luminance in cd/m²), not an error against the current EV, so the delay cannot make the loop overshoot or oscillate. Setting `Renderer.Exposure` jumps the adaptation there, as a camera cut wants. Turning auto exposure on or off adds or removes the pass and so compiles the graph, which idles the GPU: set it per scene. Changing its values costs nothing.

Only light in physical units follows the exposure: the Atmosphere, the sun on meshes and terrain, and Sky Objects. `Renderer.ClearColor`, `View.SkyColor` and a `DirectionalLight` without an Atmosphere are already in Scene Target units, so a scene of them meters to a clamp.

## Metering

`ExposureMeter` is the CPU half; the headless tests feed it through a CPU twin of the shader's binning. A pixel's luminance is `0.2126 R + 0.7152 G + 0.0722 B` of the pre-exposed Scene Target. Bin `i` (1 to 127) has its centre at `−14 + (i − ½) · 20/127` in log2; a pixel splits a weight of 256 between the two bins whose centres it lies between, so the mean of bin centres is its exact log2. Black, NaN and infinity go to bin 0 and are never metered (the shader guards and clamps explicitly, since mesh and terrain do not zero NaN); values outside the range go to the end bins. The trimmed mean takes the weight ranked between the two percentiles, counting a bin's part of the band. Because of the split it leans by less than a bin, at most 0.12 EV, but it is continuous in the exposure, which is what keeps the loop from hunting between two bins.

The scene's EV100 is `E = frameEv + meanLog2 − log2 0.18`, and the metered one `E − Compensation − curve(E)`, clamped. That is the saturation-based meter of Frostbite and Filament (K = 12.5) moved by +0.79 EV so the mean lands on Middle Grey rather than 0.10.

**The band and the sky** ([#248](https://github.com/ShyRed/CaelithasEngine/issues/248), [research](../research/nature-exposure-metering.md#6-what-was-built)). Slice 19 metered the brightest quarter and slice 21 the brightest 40%, while the ground had little light of its own. With the ground lit and clouds in the sky, that band exposed for the clouds. The sample's stops stand in a cloud's shadow, and there the land's median lay 2.2 to 2.6 stops under grey, though its light was right: shaded meadow at 0.30 of sunlit, clouds 1.7 EV above sunlit grass. Now the band is the middle 80%, and the shader gives a pixel at the far plane `SkyWeight` of a surface's weight. It reads the depth at the Render Scale, nearest. `SkyWeight` 1 meters the whole picture alike; 0 leaves the sky out, and a view of nothing but sky then keeps the exposure it had. Clouds do not blow out: a sunlit one over shaded land lands at about sRGB 223, on AgX's shoulder. Exposing by the open light under every view, as an incident meter does, was dropped: at sunrise the open ground is dark while the sky is not, and it exposed 3.8 EV brighter.

**By the open light.** A meter puts any scene at grey, a forest's shade and a salt flat alike. So the scene's level against the open light, and how high the sun stands, move the exposure off it: [exposure-by-light.md](exposure-by-light.md).

**A night with local lights** is exposed for what they light, not for the black around it: [exposure-at-night.md](exposure-at-night.md).

**Local exposure** stays the identity in Photoreal. Sucker Punch's typical setting pulls highlights in by a quarter and leaves shadows alone (Patry 2021): it would keep sunflecks from clipping, but it takes contrast away and cannot make shade darker, which is what the forest lacked.

## Adaptation

`ExposureMeter.Adapt` is the closed form of `d' = −s · min(1, d / 1.5)` for the distance `d` to the target, with `s` the speed on that side. So the EV moves at `s` EV per second until 1.5 EV away, then eases in exponentially with time constant `1.5 / s`, and any split of the time lands in the same place (a CsCheck property). An 8-stop step takes 3.5 s towards light and 10.6 s towards dark to come within 0.1 EV. `AutoExposure.DarkAdaptationTopSpeed` `t` makes it `−min(t, s · d / 1.5)` towards dark: large steps go faster, the last 1.5 EV as before ([exposure-at-night.md](exposure-at-night.md#back-into-the-dark)).

## Night vision

The final pass fades colour towards a blue night tint as rods take over from cones ([hdr-output.md](hdr-output.md#post-passes)). It needs the luminance the eye is adapted to, and takes it from the exposure: metering aims the scene at Middle Grey, so the adapted luminance is `0.18 / Exposure.Scale` cd/m². Each pixel uses the larger of that and its own luminance, so a lamp stays warm in a dark scene and a shadow at noon never turns blue. Dark adaptation therefore follows the exposure's 1 EV/s towards dark: the eye's minutes to the rod–cone break are compressed into seconds, as the exposure's own adaptation is, with no second adaptation state. That answers the "slow dark adaptation" this page left open. At the Dawn sample's EV100 −4 clamp the adapted luminance is 0.0135 cd/m², so the night scene is 86% rods.

## Dawn tuning

The Dawn sample's scene, a 5° moon rising before the sun over a generated terrain, is tuned with `AutoExposure.Landscape with { MinEv100 = −4, MaxEv100 = 15 }` and the night golden's `SkyBrightness(0.002, 10, 20)`; twinkle stays a reduced-motion choice. Measured on the goldens below: night and moonrise start on the EV100 −4 clamp and stay there, so the meter asks for −4 or less; those two goldens show the clamp, not a metered value. The stars and the reddened moon stay visible: near new moon its disc is earthshine-lit, with a thin sunlit crescent on the lower limb; sunrise settles at EV100 12.98 (12.85 before #248), where the horizon glow keeps its colour and the only white pixels are the sun's own splat. That is how the tests read "the sun not clipping": all three channels clip only inside a box of at most 17 px around the sun. The far ridges are paler than the near ones, which is the composite's aerial perspective on terrain; `AtmosphereTests` measures it on patches at 1, 8 and 64 km. In HDR the sun stays below peak by construction: AgX saturates at the headroom; the checklist's dawn scene is where a person checks it on a panel ([hdr-checklist.md](hdr-checklist.md)).

## Tests

- `ExposureMeterTests` (headless): the trimmed mean at Middle Grey ignores a sun, dark ground and broken pixels, the clamp bounds it, and a black Frame meters nothing; a curve holds the exposure while the scene darkens and refuses a curve that rises faster than 1 stop per EV; bright ground over grey by day and with the sky at a low sun, and a sun rising over salt without a jump; adapting is frame-rate independent and never overshoots (CsCheck); an 8-stop step converges at 60 Frames a second in 212 Frames towards light and 634 towards dark; a slow tilt from the land to the sky and back, through the whole loop with its three Frames of delay, moves the exposure over 2 EV at a low sun and 1.9 by day without swinging back or hunting at any angle.
- `ExposureTests` (Gpu, synchronization validation): an 8-stop light step at noon on 10 Frames a second of fake time, with an allocation-free Frame, then a compensation curve of slope 1 exposing by the open light alone, a grey card under the noon sky at grey whichever way the camera looks, then the sky's weight moving a view of sky and ground; and the dawn over terrain at night, moonrise and sunrise against lavapipe goldens, allocation-free, with the sun the only white.

Measured on an RTX 5090 (617.14), 2560 × 1440, Release: `exposure` 0.013 ms; reading the depth for the sky's weight added 0.002 ms on an integrated GPU and under 0.01 ms here ([results](../plans/nature-results-sky.md#the-exposure)). The light step settles at EV100 15.56 at noon and 7.62 with the sun 256 times dimmer (−7.94 EV, so the metering is linear); darker takes 95 Frames and lighter 33 at 10 Frames a second, readback included (#248).

## Not done

- A slower rod adaptation than the exposure's, as a Shading Preset option; and the Purkinje brightening of blues, whose rod matrices are not published ([research](../research/bloom-and-night-vision-sources.md#2-kirk-2011-and-patry-2021)).
- An exposure per View: splitscreen Views share one histogram.
- A debug view of the histogram.
- An answer for an Anime picture's bright clouds other than its exposure: a tone curve with more shoulder, or clouds lit for the style ([#447](https://github.com/ShyRed/CaelithasEngine/issues/447)).
