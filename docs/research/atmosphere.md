# Atmosphere, absolute units and Sky Objects (CaelithasEngine) - 2026-12

M2 "A world to stand on". Legend: [V] read at the source this session. [S] secondary copy or snippet of a primary source. [M] memory, unverified. [calc] our arithmetic. [A] our analysis.

Extends [large-worlds.md](large-worlds.md) section 4, [hdr-output.md](hdr-output.md), [hdr-ui-and-agx.md](hdr-ui-and-agx.md).

## 1. Models and trade-offs

- Bruneton 2017: BSD-3-Clause, (c) Eric Bruneton; binaries reproduce it. Tables: transmittance 256x64; 4D scattering 256x128x32 (nu 8 x mu_s 32, mu 128, r 32), ~8 MiB at RGBA16F [calc]; irradiance 64x16. [V] https://raw.githubusercontent.com/ebruneton/precomputed_atmospheric_scattering/master/LICENSE , https://raw.githubusercontent.com/ebruneton/precomputed_atmospheric_scattering/master/atmosphere/constants.h , https://ebruneton.github.io/precomputed_atmospheric_scattering/
- Hillaire 2020 (EGSR): small ray-marched LUTs. PC: transmittance 256x64 (40 steps), sky-view 200x100 (30; code differs, section 6), aerial perspective (AP) 32^3 (30), multi-scattering 32^2 (20 steps, 64 directions). [S, readkong copy https://www.readkong.com/page/a-scalable-and-production-ready-sky-and-atmosphere-3211109 of the paper https://sebh.github.io/publications/egsr2020.pdf]
- Reference code (MIT, (c) Epic Games 2020): sky-view 192x108, AP 32 slices of 4 km (paper: 32 km total; the code wins), transmittance 40 fixed steps ("can go as low as 10 but energy lost starts to be visible"), multi-scatter 8x8 directions, 20 steps. [V] https://raw.githubusercontent.com/sebh/UnrealEngineSkyAtmosphere/master/Resources/RenderSkyCommon.hlsl , https://raw.githubusercontent.com/sebh/UnrealEngineSkyAtmosphere/master/Resources/RenderSkyRayMarching.hlsl , https://raw.githubusercontent.com/sebh/UnrealEngineSkyAtmosphere/master/LICENSE
- Cost, GTX 1080: transmittance 0.01, sky-view 0.05, AP 0.04, multi-scatter 0.07 ms; sky plus AP 0.14 ms at 720p; ray marching from space 0.33 ms; Bruneton full update 250 ms. Limits: orders 2+ assume an isotropic phase (dense atmospheres drift in hue); from space the sky-view LUT is "less accurate" (the paper ray-marches on screen); Bruneton loses the orange Mie sunset; the sun disc is composited after the LUT. [S, same copy]
- UE Sky Atmosphere: Sun and Moon lights, the second without multi-scattering. [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/sky-atmosphere-component-in-unreal-engine

**Answer**: Hillaire with Bruneton's transmittance mapping: small LUTs, free time of day, plain densities a Recipe can vary, ground to space. No 4D table. Own C# and Slang; both in the notices ([ADR 0022](../adr/0022-notices-ship-as-files-beside-the-game.md)).

## 2. Parameters

Earth, per metre at sea level, density `exp(-h/H)`; [S] Hillaire Table 1:

| | Scattering | Absorption | Scale height |
| --- | --- | --- | --- |
| Rayleigh | (5.802, 13.558, 33.1) e-6 | 0 | 8 km |
| Mie | 3.996e-6, g 0.8 | 0.444e-6 (Table 1 prints 4.40e-6, section 6) | 1.2 km |
| Ozone | 0 | (0.650, 1.881, 0.085) e-6 | tent, peak 25 km, half-width 15 km |


- Ground radius 6360 km; top 6460 km (Hillaire), 6420 km (Bruneton demo), 100 km high in UE. Ground albedo 0.3 (Hillaire's text; his code and RMSE tests use 0), 0.1 (Bruneton demo), 0.4 (UE, [M]).
- Check [V] https://raw.githubusercontent.com/ebruneton/precomputed_atmospheric_scattering/master/atmosphere/demo/demo.cc: Rayleigh `1.24062e-6 * lambda_um^-4` gives 33.1e-6 at 0.44 um [calc]; Mie 5.328e-3 / 1200 m x 0.9 = 4.0e-6; ozone 300 DU, 10-40 km.
- Blue Rayleigh vertical optical depth is 33.1e-6 x 8000 = 0.26; the horizon path is sqrt(pi R / 2H) = 35 times longer [calc], so blue transmittance at sunrise is about e^-9 = 1e-4, near FP16's normal limit of 6.1e-5. Store transmittance as RGBA32F (256 KiB) [A].

**Recipe to `AtmosphereDesc`** [A], by the Generator in doubles, restricted arithmetic ([ADR 0006](../adr/0006-pure-deterministic-generators.md)): scale height `H = k T / (mu g)` ([M]); Rayleigh scale `beta_earth * (p / 1 bar) * (T_earth / T) * composition factor`, keeping `lambda^-4`; Mie amount; absorber amount and tint; ground albedo.

**Clamps** [A, slice 1]: top above ground 0.5 km to 0.1 x ground radius; ground radius at least 100 km; each scale height 0.1 km to (top - ground) / 2; Mie g 0 to 0.95; albedo 0 to 1; vertical optical depth per channel (all species) at most 2 (Earth: 0.3): above that hue drifts and the limb turns opaque (M9's gas giants). Never divide by horizon transmittance.

## 3. Absolute units, exposure and the HDR pipeline

- Sun at zenith 120000 lux (0.545 deg disc), ~150000 on white diffuse with the sky; Moon 0.26 lux (0.568 deg). [V] UE page. Filament clear day: sun 100000-105000 lux [V] https://google.github.io/filament/Filament.md.html
- End of civil twilight ~3.4 lux, nautical ~8 mlux, clear moonless night under 1 mlux, full moon 0.05-0.3 lux. [S] https://en.wikipedia.org/wiki/Lux , Hanel et al. 2018 https://arxiv.org/pdf/1709.09558 Table 2. Civil twilight is Sun 0-6 deg below the horizon, nautical 6-12. [V] https://en.wikipedia.org/wiki/Twilight
- Filament: `EV100 = log2(L * 100 / 12.5)`; `E = 2^EV100 * 2.5` lux; `exposure = 1 / (1.2 * 2^EV100)`. Pre-exposed lights let shading run in half precision, which raw sun illuminance does not fit; sun disc ~1e9 cd/m2, starlight ~1e-5. [V]
- Unreal applies the previous frame's exposure before writing scene colour, to avoid overflow. Auto exposure: 64-bin log-luminance histogram, percentile average, adaptation in f-stops per second, min and max EV100; manual mode is a fixed EV100. [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/auto-exposure-in-unreal-engine

**Range** [calc]: sun on white diffuse is EV100 15.5, full moon -3.3, clear moonless night about -11. From 3.4-lux twilight to full sun spans 15 stops: no single exposure. Sun disc 1.6e9 cd/m2 (120 klux over 6.8e-5 sr): over FP16's 65504 above exposure 4e-5.

**hdr-output.md holds, with a gap.** "1.0 = paper white, 0.18 = middle grey" (:45) is the pre-exposed convention: white diffuse is 1.0 when `exposure = 1 / E_white`. AgX depends only on `peak / paper white` (:46), so scene exposure and display adaptation stay apart. No doc says where exposure applies (hdr-ui-and-agx.md:47: "before the tonemapper"). [A] CPU lights stay physical (lux, cd/m2); scene shaders multiply every light and LUT result by pre-exposure.

Underflow too: A magnitude-6 star is ~1.1e-2 cd/m2 per pixel [calc, section 4]; at a daytime exposure of 2.5e-5 that is ~2.7e-7. FP16 holds it only as a subnormal (smallest ~6e-8, smallest normal 6.1e-5), in ~4 steps: coarse, colour lost. Pre-exposure must follow the adapted exposure, one frame late as in Unreal; the output pass multiplies by `current / used`. The conclusions hold: the failure is precision loss, not zero.

**Policy** [A]: fixed `Exposure.Ev100` first (testable); histogram auto exposure when the dawn sample needs it, with a minimum EV100 so moonlight stays darker than 0.18 grey ([M]). Clamp the sun disc to FP16's maximum after exposure.

## 4. The Moon, planets and stars

- Moon: 1896 arcsec (31.6 arcmin); radius 1737.4 km; geometric albedo 0.12, Bond 0.11; full-moon magnitude -12.74; distance 363300-405500 km. [V] https://nssdc.gsfc.nasa.gov/planetary/factsheet/moonfact.html . `2 asin(r / d)` gives 0.548 deg at perigee, 0.491 deg at apogee [calc]: compute from the Orbital Body.
- Shading: a full Moon has no limb darkening: use Lommel-Seeliger, with a little Lambert by phase angle, plus a small opposition surge (Clementine: >40% brighter from 4 to 0 deg); an extra `mu0` factor restores limb darkening. [S, snippets of https://elib.dlr.de/203152/1/Bachelorarbeit_Alexander_Kuzminykh_20210818.pdf and http://graphics.ucsd.edu/~henrik/papers/night/night.pdf].
- Earthshine: a lunar night under full Earth is "about 43 times, sometimes 55 times" brighter than a night on Earth lit by the full Moon. [V] https://en.wikipedia.org/wiki/Earthlight_(astronomy)

**Any lit body** [calc]: `E = E_sun * p * (R/d)^2 * Phi(phase)`, p the geometric albedo, Phi = 1 at full. Moon: 1.28e5 x 0.12 x (1737.4/384400)^2 = 0.31 lux; UE says 0.26, magnitude -12.74 gives 0.33 (zero point 2.6e-6 lux; sun -26.74 = 128 klux). Earth from the Moon, p ~0.37 [M]: 12.9 lux = 43-55 x 0.26. It also gives disc radiance (`p E_sun / pi`, Moon ~4900 cd/m2) and earthshine on the dark side (~0.4 cd/m2, an ambient term). Phase: sun-body-observer angle,, CPU double.

**Atmosphere on Sky Objects** [A]: draw them at far depth, each times the per-channel transmittance along the view ray (sky-view alpha = mean), plus the sky-view in-scatter. Horizon reddening, moonrise and star extinction come free. The sky-view pass takes both lights.

**Stars at dawn**: `E = 2.6e-6 * 10^(-0.4 m)` lux; magnitude 6 is 2.6e-6 x 10^-2.4 = 1.04e-8 lux. One pixel (1080p, 60 deg vertical field of view, 9.5e-7 sr) shows ~2.7 cd/m2 at magnitude 0 and ~1.1e-2 at magnitude 6 [calc]. The zenith sky at the end of nautical twilight is 0.3-2 cd/m2 [S, Hanel], so dim stars vanish by plain addition once exposure adapts. Crumey's limit gives ~4.9 at 19.4 mag/arcsec2 (`m = 0.426 mu_sky - 2.365 - 2.5 log F`, F ~2) but is unreliable in twilight. [S] https://arxiv.org/pdf/1405.4209 . Plan: stars added physically, with extinction and a contrast fade against sky-view luminance.

## 5. Testability

- LUTs are pure functions of `AtmosphereDesc`, so a double C# reference is cheap: transmittance, multi-scatter (32^2 x 64 x 20) and sky-view (192x108 x 30) take ~1 M steps each, under a second (no `Slow` trait). Bruneton compares a C++ reference with the GLSL by PSNR on 640x360 tonemapped images: 47 dB (radiance), 40 dB (luminance), 35 dB (sunset or spectral albedo) at least. [V] https://raw.githubusercontent.com/ebruneton/precomputed_atmospheric_scattering/master/atmosphere/reference/model_test.cc
- Headless: closed forms (one layer `tau = beta H (1 - e^(-dh/H))`; empty atmosphere gives 1; no scattering and zero albedo gives black); multi-scatter factor below 1; transmittance falls with path; red > green > blue at sunrise; ground sun illuminance against 120 klux; Generator clamps; moon and star formulas; exposure through `OutputColor`.
- `Gpu` (lavapipe; check 3D RGBA16F storage [M]): compute passes, froxel apply; GPU LUTs against the reference, frames lavapipe to lavapipe ([testing-and-ci.md:42](../design/testing-and-ci.md)).
- Tolerances [A, fix after first run]: relative error 2e-3 for RGBA32F transmittance, 1e-2 for FP16 LUTs (5e-4 per FP16 store); at least 40 dB on tonemapped frames.
- Float32 spacing at 6360 km is 0.5 m [calc]: a camera 2 m up loses its height if shaders form `r = Rg + h`. Upload altitude (from doubles); derive `r^2` from it.

## 6. Primary sources (slice 16)

[V] this session: the paper's PDF (link above), https://inria.hal.science/inria-00288758/document (Bruneton and Neyret 2008), Hillaire's code (RSC and RSR are the two .hlsl files above) and Bruneton's `functions.glsl`, at master.

- **Table 1** matches section 2 but for Mie absorption: the code's extinction is 4.44e-6, so absorption 0.444e-6 and albedo 0.9, Bruneton's ratio; the printed 4.40e-6 gives 0.48. Radii 6360/6460 km, ozone `max(0, 1 - |h - 25| / 15)` km. [V]
- **Transmittance mapping** `x_mu = (d - d_min) / (d_max - d_min)`, `x_r = rho / H` is Bruneton 2017's; the 2008 paper maps only its 4D table (section 4). Bruneton maps texel centres onto the unit ends (`0.5/N + x (1 - 1/N)`); Hillaire's code skips this for transmittance (RSC:106, "No real impact so off") and uses `fromUnitToSubUvs`/`fromSubUvsToUnit` elsewhere, which are not inverses (N+1 against N-1). [V]
- **Multi-scattering**: 32^2; texel to `cos(sun zenith) = 2x - 1` and altitude (plus a 10 m offset, build only); 64 directions at stratified midpoints, `theta = 2 pi (i + 0.5)/8`, `cos phi = 1 - 2 (j + 0.5)/8`; 20 uniform steps, isotropic phase, sun illuminance 1; `Psi_ms = L_2nd / (1 - f_ms)` (equations 5, 7, 9, 10). Ground `NdotL albedo / pi` enters `L_2nd` only. [V]
- **Sky-view**: paper 200 x 100 at 30 steps; code 192 x 108 with `lerp(4, 14, saturate(t_max / 100 km))` steps by default (30 is an ignored initial value), quadratic segments sampled at 0.3. Latitude: `cos(ZHA c)`, `c = 1 - (1 - 2v)^2` above the horizon and `ZHA + beta (2v - 1)^2` below, `ZHA = pi - beta`, so the horizon sits at v = 0.5 at every altitude; azimuth squared too, `cos = 1 - 2u^2`, half a circle. [V]
- **Integrator** (RSR:140): fixed steps sample at `(s + 0.3)/N t_max` with `dt` between samples, so they cover `(N - 0.7)/N` of the ray. Mie phase is Cornette-Shanks (HG "also appropriate"); `hgPhase(g, -cosTheta)` negates twice, so the peak faces the sun. The Earth-shadow sphere is lifted 10 m. [V]
- **Paper numbers** (section 6, black ground, no sun disc, exposure unstated, so only loose bounds): RMSE x 1e-3 (R, G, B) Earth day, ours 0.94, 1.74, 5.07 (Bruneton 1.43, 2.28, 6.07); from space 0.95, 0.85, 1.23; Mie-only multi-scattering 0.0058 at g 0 and 0.039 at g 0.8. Bruneton 2008 gives no accuracy numbers. [V]
- **Licences**: MIT "Copyright (c) 2020 Epic Games, Inc."; BSD-3 "Copyright (c) 2017 Eric Bruneton". [V]

**Slice 16 choices** [A, measured]: Bruneton's texel rule on every table; segments ending at `t_max (s/n)^2`, sampled at their middles, everywhere (transmittance error against 100x the steps 1.2e-3, against 3.1e-3 for uniform; zenith 2.3e-4 against 9.8e-4); 30 fixed sky-view steps; an exact ground sphere for the shadow. Earth: 112 klux of sun on the ground, 1.2 kcd/m2 zenith at 60 deg sun, blue sunrise transmittance 5e-5, multi-scattering +77% at the horizon.

## Consequences for M2

**Technique**: Hillaire. Static per `AtmosphereDesc`, shared by a Zone's Views: transmittance 256x64 RGBA32F; multi-scatter 32x32 RGBA16F (sun zenith and altitude axes, sun-direction independent [A]). Per View and frame: sky-view 192x108 RGBA16F (alpha = mean transmittance); AP 32^3 RGBA16F, 4 km a slice. One workgroup writes the light buffer: sun and moon illuminance after transmittance, ambient SH from the sky-view (rendering.md:102). CPU units lux and cd/m2; pre-exposed Scene Target; fixed `Exposure.Ev100` first.

**Passes** (`RenderPhase.Scene`, `PostProcess`): `atmo transmittance`, `atmo multiscatter` (compute, on change); `atmo skyview`, `atmo aerial` (compute, per View); `sky` (stars, Moon, planets, sun disc, composite at far depth, after opaque); `aerial apply` (full screen, reads depth); `exposure` (compute); `output`.

**Confirms**: rendering.md:127 (LUTs from `AtmosphereDesc`, recomputed on change, for the two static LUTs) and :129 (HDR point sprites, now absolute); large-worlds.md:48 sizes ([V] now: 200x100 paper, 192x108 code) and :47 licences (BSD-3, MIT); hdr-output.md:45-46 and hdr-ui-and-agx.md:47 once an exposure stage exists; testing-and-ci.md:42.

**Contradicts or needs change**
- rendering.md:127, large-worlds.md:51 "one LUT set serves the space limb and terrain": the static LUTs do; the sky-view LUT does not from space (on-screen ray march): fine for M2, record for M9.
- rendering.md:52 "Atmosphere LUTs shared by Views": only the two static ones; sky-view and AP follow the camera.
- [universe.md:110](../design/universe.md): `AtmosphereDesc` lacks Mie absorption, phase g, absorber layer and ground albedo.
- render-graph.md:18, :24: no 3D extent or storage usage; :29: no depth target or static-LUT path (kept imports fit).
- hdr-output.md:45: add an Exposure subsection (pre-exposure, output ratio, EV100 policy).

**Slices** (camera-relative rendering first)
1. `AtmosphereDesc`, Recipe derivation, clamps, reference LUTs, tests.
2. Units, `Exposure.Ev100`, pre-exposed Scene Target, hdr-output.md.
3. Graph (3D and static targets, depth); GPU LUT passes, sky composite; GPU-vs-reference tests.
4. AP, light buffer, terrain lit at dawn.
5. Sky Objects: sun disc, Moon (phase, earthshine), stars (extinction, dawn fade).
6. Histogram auto exposure; the moonrise Scripted Run.
