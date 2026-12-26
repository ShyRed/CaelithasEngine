# Atmosphere and sky

Status: designed; `AtmosphereDesc`, the Atmosphere Generator and the CPU reference tables built (M2 slice 16); GPU tables, sky and aerial perspective built (M2 slice 17) · Packages: `CaelithasEngine.Universe` (`IAtmosphere`, `AtmosphereDesc`), `CaelithasEngine.Procedural` (Atmosphere Generator, `AtmosphereReference`), `CaelithasEngine.Rendering` (GPU tables, sky, Sky Objects)

Every Orbital Body may have an **Atmosphere**: a pure description that rendering, physics and audio all read, so the horizon, the drag and the muffling agree. The sky is drawn from it with Hillaire 2020's small tables, in absolute units (lux and cd/m²), so the sun, the moon and the stars share one exposure. Moved here from [rendering.md](rendering.md); the seam itself is in [universe.md](universe.md#atmosphere-seam). Research: [atmosphere.md](../research/atmosphere.md), [sky-rendering.md](../research/sky-rendering.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Technique | Hillaire 2020 tables, with Bruneton 2017's transmittance mapping | Small tables, any time of day, plain densities a Recipe can vary, ground to space |
| Description | `AtmosphereDesc`: radii, Rayleigh, Mie (scattering, absorption, phase g), absorber and its layer, ground albedo, air | One value every system reads |
| Derivation | An Atmosphere Generator, anchored at Earth; Pins win; clamps guard numbers ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)) | Earth's Recipe gives Hillaire's Earth bit for bit; fantasy worlds stay drawable |
| Units | Lux and cd/m² on the CPU; the GPU pre-exposes | Sun, moon and stars in one HDR range |
| Oracle | `AtmosphereReference`: the tables in C# doubles, checked for purity and against closed forms | The GPU tables are tested against it on lavapipe |
| GPU | Two passes: `atmosphere` (compute: tables) and `sky` (composite after `views`) | Tables once per body, per-View work once per View, two full-screen draws per View |

## Description and derivation

`AtmosphereDesc` (Universe) holds the ground and top radii, Rayleigh scattering and scale height, Mie scattering, absorption, scale height and phase g, the absorber's (Earth: ozone) absorption and its tent-shaped `AbsorberLayer`, the ground albedo, and the air at sea level: density, temperature and speed of sound. Colour coefficients are linear Rec.709 RGB per metre. `AtmosphereDesc.Earth` is Hillaire's Table 1 with the reference code's Mie absorption (0.444e-6 /m; the paper misprints 4.40e-6).

The Atmosphere Generator (`AtmosphereGenerator`, Procedural) turns an `AtmosphereRecipe` (gravity, sea-level pressure and temperature, molar mass, adiabatic index, scattering factor, haze, absorber amount, Mie g, ground albedo) into an `AtmosphereDesc`. Every value is Earth's times a physical ratio: an isothermal ideal gas sets the heights, the number density sets Rayleigh scattering, and haze and absorber keep their vertical optical depth relative to Earth's. Any derived value can be pinned. Clamps follow the [research](../research/atmosphere.md#2-parameters) and report each value they changed in `GeneratedAtmosphere.Clamped`; they apply to Pins too, listed in `ClampedPins`. The optical-depth clamp exists because the multi-scattering approximation breaks down in dense media, and it scales pinned coefficients as well. The limits are constants on `AtmosphereGenerator`.

### A body without air

`AtmosphereDesc.Empty` is an Atmosphere with nothing in it. The sun's disc, the stars and physical light come with an Atmosphere only, so a body without air has one too instead of a path of its own: the sky is black, the sun reaches the ground undimmed, and the sky light holds only what the ground gives back (0.12 of the light, as the Moon). It costs what a sky with air does, 1.2 ms on an AMD integrated GPU (RDNA 2) at Low, 1280 × 720. `BodyLook.Of` gives it to generated bodies under 0.02 bar.

## Tables: per body and per View

| Table | Size, GPU format | Depends on | Shared |
| --- | --- | --- | --- |
| Transmittance | 256 × 64, RGBA32F | `AtmosphereDesc` | Per body: every View in the Zone, rebuilt only when the description changes |
| Multi-scattering | 32 × 32, RGBA16F | `AtmosphereDesc` (sun-direction independent) | Per body, as transmittance |
| Sky-view | 192 × 108, RGBA16F | Description, view altitude, sun elevation and illuminance | Per View, every frame |
| Aerial perspective | 32³ froxels to 128 km, slice centres at 128 km ((k + ½)/32)², RGBA16F (alpha: mean transmittance) | As sky-view, plus the camera | Per View, every frame |

So shadows, Sky Objects and the two static tables are shared by Views in one Zone; the sky-view table and the froxels follow each camera. From space the sky-view table is too coarse at the limb; M9 ray-marches the limb on screen, as Hillaire's paper does.

`AtmosphereReference` documents each table's layout, parametrisation and units in its XML docs: the contract the GPU passes follow. In short: a texel `i` of `n` holds unit value `i / (n - 1)` (Bruneton's half-texel rule, on every table); rays march in segments ending at `t_max (s / n)²`, sampled at their middles; transmittance takes 40 segments, multi-scattering 64 directions of 20, sky-view 30. Both choices depart from Hillaire's code and cut transmittance error from 3.1e-3 to 1.2e-3 at 40 steps. The sky-view table stores luminance only; a Sky Object's extinction comes from the transmittance table along its view ray.

## GPU passes

`Renderer.AddAtmosphere(desc, centre)` returns an `AtmosphereInstance`: the description (setting it rebuilds that body's tables), the body centre as a Universe Position, and the sun's illuminance above the Atmosphere (128 klux). `AtmospherePass` holds up to 16 bodies and draws up to 8 Views; each View uses the nearest body.

- **`atmosphere`** (compute, `RenderPhase.Scene`): rebuilds transmittance and multi-scattering only for a body whose description changed, then for each View marches its sky-view table and froxels. The body tables are images the pass owns, kept in `GENERAL` and shared by every View. They outlive Frames, and a graph target starts each Frame undefined ([render-graph.md](render-graph.md#declaring)). The per-View tables are graph targets tiled by View index: sky-view 192 × (108 · 8), froxels (32 · 8) × 32 × 32.
- **`sky`** (after `views`): two full-screen triangles per View. The Scene Target's alpha is the share of each pixel a surface covers: the scene clears to transparent black under an Atmosphere and every surface writes 1, so it is 1 or 0, or a share at an edge under MSAA ([foliage.md](foliage.md#msaa)). The first reads depth: surfaces take the froxel at `w = sqrt(d / 128 km)`, faded linearly in distance to clear air below the first slice centre (31 m), and blend as `colour · T + in-scatter · alpha`. The second adds the sky-view table by `1 − alpha`. This replaces the flat sky fill of [views-and-depth.md](views-and-depth.md). The terrain Surface draws inside the Views pass and writes depth, so the composite hazes it like any mesh (slice 19: the far ridges in the dawn goldens turn paler). Past the last slice centre (124 km) a surface keeps that slice's haze: from the ground only above about 1.3 km of eye height does the horizon lie farther.
- **From high up** (W1c): the froxels start at the eye, so past 128 km they hold no air at all, and rings of it on the way. Between 0.15 and 0.3 of the air's thickness (15 to 30 km on Earth) the composite blends to the sky-view table, which holds the whole way to the ground, less the air under the surface's own height, and to the mean of the transmittance from the surface to the eye. The table's march then takes its fine steps at the ground's end, where the air is: at the eye's end they found 36% of the aerosol's column. One transmittance for all channels, as below, leaves ground light about 9% weak in red and 13% strong in blue. The limb is M9's.
- **Sun on meshes:** with an Atmosphere, the `DirectionalLight` direction is the sun, and its colour becomes `E · T / π · exposure`, with `T` from `AtmosphereReference.OpticalDepthToTop` at the camera, computed on the CPU. From 5 to 40 km up the height it is taken at sinks to the ground's, whose light it then is, and the moon's with it; the sun's disc and glare keep the camera's (W1c). The sky's ambient still comes from the camera's height, so from orbit surfaces get almost none ([#375](https://github.com/ShyRed/CaelithasEngine/issues/375)). Since slice 21 the moon is a second light and the sky's ambient comes from each View's Sky-View Table, projected to harmonics after the tables ([sky-ambient.md](sky-ambient.md)).
- **Sun's glare:** `AtmospherePass.Sun(view)` gives the sun's direction and its pre-exposed, uncapped illuminance at each View's camera, `E · T · exposure`. The `glare` pass scales its PSF quad by it ([hdr-output.md](hdr-output.md#post-passes)), so the glare reddens and fades with the sun at the horizon.

Why the details: squared slices halve the worst aerial-perspective error against 4 km linear slices, and ending the fade at texel 0 rather than 2 km cuts it again; a short path adds light in proportion to its length, so the fade is linear in distance. FP32 linear filtering is optional in Vulkan, so the transmittance table is read with a four-tap lerp from `Load`. Every storage image declares its format in Slang ([research](../research/sky-rendering.md)). Geometry in the shaders uses the altitude form, `(r − b)(r + b)`, so float keeps metres at the ground. A viewer above the top starts its sky-view rays where they enter the Atmosphere.

## Units and exposure

A sun of `E` lux above the Atmosphere is white, `(E, E, E)`, so luminance is cd/m² per channel and photometric Y is `0.2126 R + 0.7152 G + 0.0722 B`. Earth at noon: 112 klux of sun on the ground from 128 klux above, and a 1.2 kcd/m² zenith with the sun 60° up. The Scene Target is pre-exposed with `Exposure.Ev100`, fixed (slice 17) or metered and adapted ([exposure.md](exposure.md), slice 19), and the sun disc is clamped below FP16's maximum after exposure ([hdr-output.md](hdr-output.md)). The stars' dawn fade compares physical luminance, not exposed values, so auto exposure does not fade them twice.

Clouds, their Recipe and the Weather Map: [clouds-and-weather-look.md](clouds-and-weather-look.md). The sun, moon, stars and galaxy glow: [sky-objects.md](sky-objects.md).

## Tests

The CPU reference is headless and pure; its tables are Visual Output, so no hash pins them ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md); `Procedural.Tests`, the purity check `Slow`, so nightly). Its tests: closed-form zenith transmittance, convergence against 20 times the steps, an empty Atmosphere clear and dark, a blue zenith and a red sunset, mapping round trips, and the clamps as a property test. Build time is in Bench (`Atmosphere.*`). `AtmosphereTests` (Gpu, under synchronization validation): the GPU tables against the reference by PSNR, with floors 14 dB or more under the values measured on lavapipe; a two-View dawn over slice 12's test scene against its lavapipe golden, allocating nothing per Frame and keeping the graph when a View joins and leaves; a night from slice 4's Rails with the 5° moon, stars and glow against its golden, allocating nothing; and since slice 21 the sky light, a moonlit pixel and Aerial Perspective on black and white patches at 1, 8 and 64 km against the reference ([sky-ambient.md](sky-ambient.md#tests)). `SkyObjectLightTests` (headless): a lunar moon summed over its shaded disc gives 0.31 lux full and Schaefer's quarter, the limb-darkened sun keeps its illuminance per channel, the threshold at a dark and a twilight sky, the splat's light and centroid under sub-pixel motion, and a sun's or moon's light at any size (CsCheck); new moon gives no light. The passes' GPU time is logged there, never asserted: budgets belong in Bench.

Measured (slice 17): PSNR on lavapipe 139.8 dB transmittance, 78.2 multi-scattering, 64.6 sky-view, 77.6 aerial-perspective light and 71.1 its transmittance (RTX 5090: 140, 78, 77, 78, 71). GPU time on an RTX 5090 (driver 617.14), one View at 2560 × 1440, mean over 120 Frames: `atmosphere` 0.053 ms plus `sky` 0.020 ms, against a 0.3 ms target. One run, not yet a Bench case. `sky objects` (slice 18): 0.039 ms on the same GPU at 2560 × 1440 with 9,798 stars at a starlight multiplier of 10.

## Sources

- [atmosphere research](../research/atmosphere.md); Hillaire, "A Scalable and Production Ready Sky and Atmosphere Rendering Technique", EGSR 2020; Bruneton and Neyret, "Precomputed Atmospheric Scattering", EGSR 2008; Bruneton's 2017 implementation (BSD-3) and Hillaire's reference code (MIT), both in `CaelithasEngine.Procedural/notices`.
- ADRs [0006](../adr/0006-pure-deterministic-generators.md), [0022](../adr/0022-notices-ship-as-files-beside-the-game.md), [0023](../adr/0023-physics-derives-defaults-overrides-win.md).
