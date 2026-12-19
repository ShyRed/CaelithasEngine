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
- **Sun on meshes:** with an Atmosphere, the `DirectionalLight` direction is the sun, and its colour becomes `E · T / π · exposure`, with `T` from `AtmosphereReference.OpticalDepthToTop` at the camera, computed on the CPU. Since slice 21 the moon is a second light and the sky's ambient comes from each View's Sky-View Table, projected to harmonics after the tables ([sky-ambient.md](sky-ambient.md)).
- **Sun's glare:** `AtmospherePass.Sun(view)` gives the sun's direction and its pre-exposed, uncapped illuminance at each View's camera, `E · T · exposure`. The `glare` pass scales its PSF quad by it ([hdr-output.md](hdr-output.md#post-passes)), so the glare reddens and fades with the sun at the horizon.

Why the details: squared slices halve the worst aerial-perspective error against 4 km linear slices, and ending the fade at texel 0 rather than 2 km cuts it again; a short path adds light in proportion to its length, so the fade is linear in distance. FP32 linear filtering is optional in Vulkan, so the transmittance table is read with a four-tap lerp from `Load`. Every storage image declares its format in Slang ([research](../research/sky-rendering.md)). Geometry in the shaders uses the altitude form, `(r − b)(r + b)`, so float keeps metres at the ground. A viewer above the top starts its sky-view rays where they enter the Atmosphere.

## Units and exposure

A sun of `E` lux above the Atmosphere is white, `(E, E, E)`, so luminance is cd/m² per channel and photometric Y is `0.2126 R + 0.7152 G + 0.0722 B`. Earth at noon: 112 klux of sun on the ground from 128 klux above, and a 1.2 kcd/m² zenith with the sun 60° up. The Scene Target is pre-exposed with `Exposure.Ev100`, fixed (slice 17) or metered and adapted ([exposure.md](exposure.md), slice 19), and the sun disc is clamped below FP16's maximum after exposure ([hdr-output.md](hdr-output.md)). The stars' dawn fade compares physical luminance, not exposed values, so auto exposure does not fade them twice.

## Sky Objects

`Renderer.SkyObjects` (`SkyObjects`) holds the sun's angular radius, the `SkyMoon`, the stars, `SkyBrightness` and `Twinkle`. The `sky objects` pass (after `sky`, `engine/shaders/sky-objects.slang`) adds them by the share of the pixel no surface covers, `1 − alpha`, as light outside the Atmosphere times the transmittance along the view ray, read from the View's body table; the composite already added the in-scatter in front. It shares the Atmosphere's pipeline layout and descriptor sets (binding 9: the glow cube map), and its data goes through the push block's former padding, so the block stays 32 bytes. Per View, a full-screen triangle draws the glow, the sun and the moon; then one instanced quad per star. `SkyObjectLight` and `StarSplat` are the CPU twins the tests check. Research: [sky-objects.md](../research/sky-objects.md).

| Object | Light | Why |
| --- | --- | --- |
| Sun disc | `AtmosphereInstance.SunIlluminance` over the disc, limb-darkened `μ^α`, α = (0.455, 0.508, 0.605) at 610, 550 and 465 nm (Hestroffer and Magnan 1998), μ clamped to 0.02 | One number per channel; the mean keeps the illuminance, so the limb reddens without changing the light |
| Moon | `E = E_sun · p · (R/d)² · Φ(α)`, Φ Allen's lunar law to 150°, then Lommel–Seeliger's; shaded `μ0 / (μ0 + μ)` scaled by Φ/Φ_LS so the disc sums to E; p = 0.12 | Lommel–Seeliger alone is four times too bright at quarter; the phase follows the drawn directions ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)) |
| Earthshine | The home body as a Lambert sphere of geometric albedo 0.434 at phase 180° − α, seen at `SkyMoon.HomeAngularRadius` | Our moon's night side gets 1.2e-4 of sunlight at new moon |
| Stars | `GalaxySky` lux times the blackbody colour, faded by Hecht's contrast threshold (Schaefer's constants in lux and cd/m²) against the sky-view and glow behind, and twinkled | Stars leave as the dawn sky brightens: magnitude 6.5 at 2e-4 cd/m², 3.3 at 1 cd/m² |
| Glow | Glow Tile flux over its solid angle, as an RGBA16F cube map in units of 1e-4 cd/m² | FP16 keeps the faint band; Vulkan filters cube maps across faces |

- **Star Splats:** a Gaussian of 0.8 px integrated over each pixel by erf and normalised over its `(2⌈3σ⌉ + 1)²` block, so a star's light is exact at any sub-pixel position and its peak flickers 1.4 times at most. Past a peak of 1.0 (Paper White) σ grows, to 2.5 px, conserving its light, so bright stars look larger; the cap applies to the peak, not the star.
- **Small discs:** a disc drawn by pixel coverage gets its light wrong below a few pixels (19 times at 0.1 px), so a sun or moon under 2 px in radius is a splat carrying its whole illuminance, σ = √(0.8² + ρ²/4), fading into the disc by 3 px. The disc's light is divided by the edge ramp's extra area, 1 + 1/(12ρ²). Light kept within 1.5% at any size and position (`StarSplat.WriteDisc`, a property test).
- **Brightness Multipliers:** moonlight (sunlit and earthshine), starlight (also in the threshold) and glow, on top of `SkyParameters.GlowStrength`. A 5° moon reflects 92 times our moon's light, and its earthshine is 92 times brighter too: keeping that is a choice.
- **Twinkle:** a swing of `Twinkle · sec(z)^1.5`, at most 2.5 times the zenith's and at most 1, so the mean stays 1, by two sines of 6 to 20 Hz per star, whole cycles in the clock's 600 s wrap; 0.2 by default. A game sets it to 0 under reduced motion: no WCAG criterion requires it, but it is ambient motion the game adds.
- **FP16:** each object is scaled, keeping its hue, so that it plus the sky behind it stays under the 32,768 cap; NaN becomes 0 and infinity finite first. A star over the glow can pass it by the glow's value. Glow beyond FP16 holds at its largest value. A moon with multiplier 0 is not drawn and hides nothing.
- **The query** never runs on the main thread, which runs the Frame: a query from a new place costs a jump, about 10 ms. A worker owns the `GalaxySky`, queries into one of two buffers when the observer moves far enough to change the sky (never on a planet), and queues the filled one to the main thread. There `SetStars` copies it (about 0.1 ms for 11,000 objects) and the buffer goes back; each frame slot uploads it once per change. Nothing allocates once grown (the night test hands a sky over every Frame).

Approaching a star goes point, disc, then a real **Orbital Body** with Surface and Atmosphere, without a pop (later). Moonlight reaches meshes and the terrain through the sky ambient ([sky-ambient.md](sky-ambient.md)). Not yet: Sky Objects without an Atmosphere, the moon's Surface (maria), planets in the sky, the opposition surge, Glare around the moon (only the sun has it, [hdr-output.md](hdr-output.md#post-passes)), a smoothed background for the threshold.

Clouds (the `clouds` pass after `atmosphere`, behind surfaces and inside the Aerial Perspective), their Recipe and the Weather Map: [clouds-and-weather-look.md](clouds-and-weather-look.md).

## Tests

The CPU reference is headless and pure; its tables are Visual Output, so no hash pins them ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md); `Procedural.Tests`, the purity check `Slow`, so nightly). Its tests: closed-form zenith transmittance, convergence against 20 times the steps, an empty Atmosphere clear and dark, a blue zenith and a red sunset, mapping round trips, and the clamps as a property test. Build time is in Bench (`Atmosphere.*`). `AtmosphereTests` (Gpu, under synchronization validation): the GPU tables against the reference by PSNR, with floors 14 dB or more under the values measured on lavapipe; a two-View dawn over slice 12's test scene against its lavapipe golden, allocating nothing per Frame and keeping the graph when a View joins and leaves; a night from slice 4's Rails with the 5° moon, stars and glow against its golden, allocating nothing; and since slice 21 the sky light, a moonlit pixel and Aerial Perspective on black and white patches at 1, 8 and 64 km against the reference ([sky-ambient.md](sky-ambient.md#tests)). `SkyObjectLightTests` (headless): a lunar moon summed over its shaded disc gives 0.31 lux full and Schaefer's quarter, the limb-darkened sun keeps its illuminance per channel, the threshold at a dark and a twilight sky, the splat's light and centroid under sub-pixel motion, and a sun's or moon's light at any size (CsCheck); new moon gives no light. The passes' GPU time is logged there, never asserted: budgets belong in Bench.

Measured (slice 17): PSNR on lavapipe 139.8 dB transmittance, 78.2 multi-scattering, 64.6 sky-view, 77.6 aerial-perspective light and 71.1 its transmittance (RTX 5090: 140, 78, 77, 78, 71). GPU time on an RTX 5090 (driver 617.14), one View at 2560 × 1440, mean over 120 Frames: `atmosphere` 0.053 ms plus `sky` 0.020 ms, against a 0.3 ms target. One run, not yet a Bench case. `sky objects` (slice 18): 0.039 ms on the same GPU at 2560 × 1440 with 9,798 stars at a starlight multiplier of 10.

## Sources

- [atmosphere research](../research/atmosphere.md); Hillaire, "A Scalable and Production Ready Sky and Atmosphere Rendering Technique", EGSR 2020; Bruneton and Neyret, "Precomputed Atmospheric Scattering", EGSR 2008; Bruneton's 2017 implementation (BSD-3) and Hillaire's reference code (MIT), both in `CaelithasEngine.Procedural/notices`.
- ADRs [0006](../adr/0006-pure-deterministic-generators.md), [0022](../adr/0022-notices-ship-as-files-beside-the-game.md), [0023](../adr/0023-physics-derives-defaults-overrides-win.md).
