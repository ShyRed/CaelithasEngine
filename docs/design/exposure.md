# Exposure

Status: fixed exposure built (M2 slice 17); histogram auto exposure and the dawn tuning built (M2 slice 19); night vision's adapted luminance (M3 slice 22); the metering band retuned (M3 slice 21); the compensation curve (N9c) · Package: `CaelithasEngine.Rendering` · Code: `Exposure`, `AutoExposure`, `Renderer.Exposure`, `Renderer.AutoExposure`, `ExposurePass`, `ExposureMeter`, `engine/shaders/exposure.slang`

How the camera's **Exposure** is chosen each Frame: fixed, or metered from the scene and adapted over time as an eye does. Pre-exposure itself, the FP16 cap and the final pass are in [hdr-output.md](hdr-output.md#exposure); the physical units the sky is drawn in are in [atmosphere-and-sky.md](atmosphere-and-sky.md#units-and-exposure). Research: [auto-exposure.md](../research/auto-exposure.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Fixed or auto | `Renderer.AutoExposure` null keeps `Renderer.Exposure` fixed (the default); set, the exposure adapts | Goldens, cut-scenes and tools want a fixed EV; a walk from night to day wants an eye |
| Where it runs | The GPU counts a histogram; the CPU meters it two Frames late and adapts | The CPU already pre-exposes lights and sky in doubles (slice 17); the adaptation runs on the app's clock, so tests use fake time |
| Histogram | 128 bins of log2 pre-exposed luminance, −14 to +6, each pixel split between two bins; bin 0 is black | Pre-exposed values sit near Middle Grey whatever the EV, so the range follows the scene; the split stops flat scenes from hunting |
| Cost | One pixel of each 2 × 2, shared-memory atomics, counted in device memory and copied (512 B) to a host buffer per frame slot | 0.013 ms at 1440p on an RTX 5090; atomics straight into host memory cost 0.16 ms |
| Metering | The mean log luminance between the 60th and 95th percentile goes to Middle Grey (0.18), less `Compensation` (0) | Since the sky lights the ground (slice 21), the band takes in the lit ground and still leaves out the sun; 60 is the low end the research tried |
| Adaptation | A steady speed, then exponential within 1.5 EV; 3 EV/s towards light, 1 EV/s towards dark | Unreal's transition; eyes adapt to light in seconds and to dark in minutes, compressed for play |
| Compensation curve | `CompensationCurve`, stops by the scene's level against the open light the Atmosphere's sky ambient names, empty by default; the sample holds the exposure at the open ground's while a forest darkens up to 2 EV | A meter puts any scene at grey, so a forest's shade read as bright as a meadow; Unreal's curve, keyed on light as Ghost of Tsushima's exposure is (N9c) |
| Clamp | `MinEv100` to `MaxEv100` per scene, −6 to 17 by default | Without it a night is metered up to day |

## The loop

Each Frame, before anything is prepared, the renderer pre-exposes with the adapted EV100, and the `exposure` pass (compute, `RenderPhase.PostProcess`, so after every Scene pass) counts the Scene Target with that EV recorded for its frame slot. When the slot comes round, its fence has signalled: `ExposurePass.Collect` reads the counts, meters them against the EV that Frame was drawn at, and moves the EV towards the result by the time since the last Collect, on the app's `TimeProvider`. Nothing waits and nothing allocates.

So a histogram exposes the Frame three later: 50 ms at 60 Frames a second, against adaptation times of 0.5 to 1.5 s. The meter's result is a property of the scene (its luminance in cd/m²), not an error against the current EV, so the delay cannot make the loop overshoot or oscillate. Setting `Renderer.Exposure` jumps the adaptation there, as a camera cut wants. Turning auto exposure on or off adds or removes the pass and so compiles the graph, which idles the GPU: set it per scene. Changing its values costs nothing.

Only light in physical units follows the exposure: the Atmosphere, the sun on meshes and terrain, and Sky Objects. `Renderer.ClearColor`, `View.SkyColor` and a `DirectionalLight` without an Atmosphere are already in Scene Target units, so a scene of them meters to a clamp.

## Metering

`ExposureMeter` is the CPU half; the headless tests feed it through a CPU twin of the shader's binning. A pixel's luminance is `0.2126 R + 0.7152 G + 0.0722 B` of the pre-exposed Scene Target. Bin `i` (1 to 127) has its centre at `−14 + (i − ½) · 20/127` in log2; a pixel splits a weight of 256 between the two bins whose centres it lies between, so the mean of bin centres is its exact log2. Black, NaN and infinity go to bin 0 and are never metered (the shader guards and clamps explicitly, since mesh and terrain do not zero NaN); values outside the range go to the end bins. The trimmed mean takes the weight ranked between the two percentiles, counting a bin's part of the band. Because of the split it leans by less than a bin, at most 0.12 EV, but it is continuous in the exposure, which is what keeps the loop from hunting between two bins.

The scene's EV100 is `E = frameEv + meanLog2 − log2 0.18`, and the metered one `E − Compensation − curve(E)`, clamped. That is the saturation-based meter of Frostbite and Filament (K = 12.5) moved by +0.79 EV so the mean lands on Middle Grey rather than 0.10. Metering the brightest quarter is Epic's choice too; for us it also stands in for the sky ambient the ground still lacks, which would otherwise make every dawn meter on a black ground and clip the sky.

**The compensation curve** (N9c). A luminance meter renders a 10% and a 90% grey scene alike (Frostbite), so a forest whose shade gets 1 to 5% of open light meters to the same grey as the meadow outside, and nothing reads as shade ([nature-forest-light.md](../research/nature-forest-light.md#3-exposure)). `AutoExposure.CompensationCurve` gives stops of compensation against the scene's level, linear between rising points and flat past the ends, after Unreal's Exposure Compensation Curve and HDRP's Curve Mapping. Unreal's x is the scene's absolute EV100, which would darken open ground at twilight and leave a forest at noon at grey; ours is relative, as Ghost of Tsushima exposes for the light rather than the scene (Patry 2021). The Atmosphere's sky-ambient pass writes, beside the first View's harmonics (`AmbientLight.sh[0].w`), what a white surface on open level ground shows under the direct light and the sky above, pre-exposed; the exposure pass copies it after the bins, so it arrives with the histogram. The scene's level is `meanLog2 − log2(0.18 · open)`, the band's mean against a grey card in that light, at any hour: about 0 for open ground with sky in view (+1 over the noon test scene), −0.85 looking down at grass of albedo 0.1, a few EV below in a forest. Splitscreen Views share the histogram, and the open light is the first View's. Both sides are pre-exposed alike, so the level does not move with the exposure, and the curve's slopes lie within ±1 stop per EV, so a brighter scene never meters darker and the meter's lean of up to 0.12 EV cannot make it hunt. Without an Atmosphere there is no open light, and the curve gives 0. Empty by default, so every golden and the light step keep their linear metering; `ExposureTests` checks that a curve of slope 1, an incident meter, puts a grey card under noon's sun and sky at grey whichever way the camera looks. The Dawn sample sets `(−2, −2), (0, 0)`: a scene as bright as open ground or brighter meters as before; up to 2 EV darker the exposure holds at the open ground's, as an eye walking under trees keeps the meadow's adaptation; darker still it follows 2 stops under grey, Zone III to IV, where Adams put landscape shadows. Under a closed canopy the band's mean sits 2 to 5 EV below the open light ([research](../research/nature-forest-light.md#3-exposure)), so the forest lands 2 stops darker than grey.

**Local exposure** stays the identity in Photoreal. Sucker Punch's typical setting pulls highlights in by a quarter and leaves shadows alone (Patry 2021): it would keep sunflecks from clipping, but it takes contrast away and cannot make shade darker, which is what the forest lacked.

## Adaptation

`ExposureMeter.Adapt` is the closed form of `d' = −s · min(1, d / 1.5)` for the distance `d` to the target, with `s` the speed on that side. So the EV moves at `s` EV per second until 1.5 EV away, then eases in exponentially with time constant `1.5 / s`, and any split of the time lands in the same place (a CsCheck property). An 8-stop step takes 3.5 s towards light and 10.6 s towards dark to come within 0.1 EV.

## Night vision

The final pass fades colour towards a blue night tint as rods take over from cones ([hdr-output.md](hdr-output.md#post-passes)). It needs the luminance the eye is adapted to, and takes it from the exposure: metering aims the scene at Middle Grey, so the adapted luminance is `0.18 / Exposure.Scale` cd/m². Each pixel uses the larger of that and its own luminance, so a lamp stays warm in a dark scene and a shadow at noon never turns blue. Dark adaptation therefore follows the exposure's 1 EV/s towards dark: the eye's minutes to the rod–cone break are compressed into seconds, as the exposure's own adaptation is, with no second adaptation state. That answers the "slow dark adaptation" this page left open. At the Dawn sample's EV100 −4 clamp the adapted luminance is 0.0135 cd/m², so the night scene is 86% rods.

## Dawn tuning

The Dawn sample's scene, a 5° moon rising before the sun over a generated terrain, is tuned with `AutoExposure { MinEv100 = −4, MaxEv100 = 15 }` and the night golden's `SkyBrightness(0.002, 10, 20)`; twinkle stays a reduced-motion choice. Measured on the goldens below: night and moonrise start on the EV100 −4 clamp and stay there, so the meter asks for −4 or less; those two goldens show the clamp, not a metered value. The stars and the reddened moon stay visible: near new moon its disc is earthshine-lit, with a thin sunlit crescent on the lower limb; sunrise settles at EV100 12.67 (12.96 with the old 75th percentile), where the horizon glow keeps its colour and the only white pixels are the sun's own splat. That is how the tests read "the sun not clipping": all three channels clip only inside a box of at most 17 px around the sun. The far ridges are paler than the near ones, which is the composite's aerial perspective on terrain; `AtmosphereTests` measures it on patches at 1, 8 and 64 km. In HDR the sun stays below peak by construction: AgX saturates at the headroom; the checklist's dawn scene is where a person checks it on a panel ([hdr-checklist.md](hdr-checklist.md)).

## Tests

- `ExposureMeterTests` (headless): the trimmed mean at Middle Grey ignores a sun, dark ground and broken pixels, the clamp bounds it, and a black Frame meters nothing; the forest curve holds the exposure while the scene darkens and refuses a curve that rises faster than 1 stop per EV; adapting is frame-rate independent and never overshoots (CsCheck); an 8-stop step converges at 60 Frames a second in 212 Frames towards light and 634 towards dark.
- `ExposureTests` (Gpu, synchronization validation): an 8-stop light step at noon on 10 Frames a second of fake time, with an allocation-free Frame; and the dawn over terrain at night, moonrise and sunrise against lavapipe goldens, allocation-free, with the sun the only white.

Measured on an RTX 5090 (617.14), 2560 × 1440, Release: `exposure` 0.013 ms. The light step settles at EV100 15.70 at noon and 7.76 with the sun 256 times dimmer (−7.94 EV, so the metering is linear); darker takes 95 Frames and lighter 33 at 10 Frames a second, readback included (slice 21, with sky ambient and the 60th percentile).

## Not done

- A slower rod adaptation than the exposure's, as a Shading Preset option; and the Purkinje brightening of blues, whose rod matrices are not published ([research](../research/bloom-and-night-vision-sources.md#2-kirk-2011-and-patry-2021)).
- An exposure per View: splitscreen Views share one histogram.
- A debug view of the histogram.
- The percentile band was retuned in slice 21, once the sky lit the ground: 75, 70, 65 and 60 were tried on the dawn goldens. Each step of 5 brightened sunrise by 0.1 to 0.15 EV, the sun stayed the only clipped area, and night and moonrise stayed on the EV100 −4 clamp. 60 keeps the ground readable against the glow, so `Compensation` stays 0 and the −4 floor stays. A band below 60 is untried.
