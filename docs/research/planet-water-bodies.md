# Planet water bodies: oceans, waves, coasts, rivers, ice and other liquids

Research note for water on true-scale Orbital Bodies when wind and weather drive it. The surface renderer is designed ([water.md](../design/water.md)). This note covers what the Bake, Climate and Weather layers must feed `ISurface.Liquid`, what a pure function can and cannot supply, and what goes wrong in practice. Detail tables and sources: [planet-water-bodies-sources.md](planet-water-bodies-sources.md). Legend: [V] verified at the source this session, [S] abstract, search summary or secondary source, [M] memory/unverified, [calc] computed here, [A] our analysis. Formulas are restated, not copied.

## 1. Wind-driven wave spectra

| Item | Fact | Tag |
| --- | --- | --- |
| Renderers | Tessendorf-style FFT synthesis from a random-phase spectrum (Sea of Thieves, stylised); Horvath 2015 uses TMA (JONSWAP with a depth factor), spreading functions and a swell parameter | [S] companion |
| JONSWAP | The spectral peak moves to lower frequency and the energy constant falls as fetch grows: peak 22 (g²/(U₁₀·X))^(1/3), constant 0.076 (U₁₀²/(X·g))^0.22, peak factor 3.3 | [V] [arXiv 2606.28165](https://arxiv.org/html/2606.28165v1) |
| Fully developed height (Earth) | Pierson-Moskowitz: significant height about 0.21 U²/g, U at 19.5 m | [V] same |
| Earth example | 10 m/s gives about 2.1 m | [calc] |
| Depth | TMA removes long waves in shallow water; long-wave speed √(g·h) | [M] |

### Swell from a pure function

Swell is energy that left its storm long ago. Deep-water group speed is g/(2ω), half the phase speed, so low frequencies arrive first. A storm of known place, start and strength gives an exact arrival time per frequency: at distance D and time t after the storm, the frequency present is ω = g·(t − t0)/(2D) [calc]. A 10 s swell has a 156 m wavelength and 7.8 m/s group speed and crosses 5,000 km in about 7.4 days; a 16 s swell takes about 4.6 days [calc].

[A] Pure-function weather can supply swell if storms are a deterministic list (position, start, duration, wind, fetch) derived from Seed and Universe Time. The observer sums, per storm in reach, a narrow band of the spectrum at its arrival frequency: tens of storms, not thousands. Cheaper fallback: one slowly varying swell direction and height per ocean cell of the body map.

### Other bodies

| Item | Fact | Tag |
| --- | --- | --- |
| Scaling | Fully developed height depends on wind and gravity; liquid and air density change how fast waves grow. Viscosity sets the wind needed to start waves | [S] [Lorenz and Hayes 2012](https://www.sciencedirect.com/science/article/abs/pii/S0019103512000875) |
| Titan model | H_s ≈ 0.2 U² in SI units, with Titan's gravity already inside: about 0.2 m at 1 m/s. In dimensionless form it is close to the Earth rule 0.2 U²/g | [S] same, via search summaries |
| Titan, other numbers | At 1 m/s: peak wavelength about 4.6 m, period 4.6 s, about 17 km of fetch for a fully developed sea | [V] [arXiv 1905.11251](https://arxiv.org/html/1905.11251) |
| Threshold | 0.4 to 0.7 m/s to start waves, by liquid viscosity | [S] Lorenz and Hayes |
| Measured | Ligeia Mare about 1 mm rms (Cassini altimetry); Ontario Lacus under 3 mm over a 100 m Fresnel zone. Winds were presumably below threshold | [S] [Zebker 2014](https://agupubs.onlinelibrary.wiley.com/doi/full/10.1002/2013GL058877), [Wye 2009](https://agupubs.onlinelibrary.wiley.com/doi/10.1029/2009GL039588) |
| Newer models | 0.2 U² fits low wind and overpredicts at high wind (Schneck 2026); storm waves up to 48 cm on Ligeia (Detelich 2026) | [S] companion |

[calc] The earlier worry that "0.2·U²/g" and "0.2 m at 1 m/s" disagree by a factor of g came from mixing two forms. The Earth rule is 0.21 U²/g. The Titan fit 0.2 U² is dimensional: with g = 1.35 m/s² it equals about 0.27 U²/g, about 1.3 times the gravity-scaled Earth rule (0.16 m at 1 m/s).

[A] One wave model with gravity, liquid density, surface tension and a wind threshold covers Earth water, Titan methane and lava. Physics default (ADR 0023): height = c·U²/g with c = 0.21, overridable per `LiquidKind` or body (about 0.27 for Titan). Dispersion with surface tension: ω² = (g·k + σ·k³/ρ)·tanh(k·h) [M]. Below threshold the sea is a mirror: right for Titan, and a free look win.

## 2. Deterministic waves for buoyancy

| Approach | What it does | Tag |
| --- | --- | --- |
| One Gerstner function on CPU and GPU | Godot kit: the CPU finds the rest position in four fixed-point passes (checked against 30). Agreement with the shader rests on shared formulas and clock; there is no direct comparison test. The shader fades waves 140 to 420 m from the camera; the CPU query does not | [V] [devlog](https://reeboolabs.itch.io/godot-water-kit/devlog/1824674/boats-on-gerstner-waves-in-godot-4-one-wave-function-in-the-shader-and-in-gdscript) |
| Crest queries | Asynchronous: positions go to a compute shader; call each frame until results are ready; one query per id per frame; a minimum length drops short waves. CPU queries exist for authoritative servers | [V] [Crest](https://docs.crest.waveharmonic.com/Manual/Advanced/Queries.html) |
| Black Flag | FFT ocean on one mesh for every Beaufort level; boat contact faked | [S] |
| UE5 Water | 10 floating bodies quoted at 0.1 to 0.3 ms CPU | [S] |

Gerstner waves move water sideways, so height at (x, z) is not the height of the point drawn there: solve for the rest position by a few fixed-point passes [V].

[A] ADR 0029 mapping: the **Gameplay Output** wave field is a small deterministic sum (16 to 32 components, wavelengths above about 4 m, restricted arithmetic with the engine's exact sine) of Gerstner components drawn from the spectrum at the current wind. Buoyancy, wading and damage read only this. **Visual Output** adds an FFT cascade for short waves, foam and chop. Boats with 8 to 32 buoyancy points cannot feel metre-scale chop anyway. The FFT's long band must match the Gameplay sum or be dropped in its favour, or hulls ride waves the player cannot see. A GPU FFT is not bit-identical to a CPU one (summation order, fused multiply-add), so FFT never feeds gameplay. Fixed seeds and phases make the sum a pure function of (Recipe, wind, Universe Time). Crest's own split (GPU queries for rendering, CPU queries for authoritative servers) agrees.

## 3. Coasts, shorelines, tides, sea level

| Item | Fact | Tag |
| --- | --- | --- |
| Shoaling | As depth falls, speed falls as √(g·h), wavelength shortens, height grows roughly as h^(-1/4) (Green's law) | [M] |
| Breaking | Waves break when height reaches about 0.8 of depth | [M] |
| Equilibrium tide | Rigid Earth, lunar: +0.36 m to −0.18 m, 0.54 m peak to trough; solar 0.45 of that; spring sum about 0.78 m [calc]. Height scales as R·M/(ρ·d³) | [V] [Murphy](https://tmurphy.physics.ucsd.edu/apollo/doc/tides.pdf) |
| Real range | Open ocean about 0.5 to 1 m [S]. Bay of Fundy up to 16 m when factors are in phase, from basin resonance (natural period about 13 h vs the 12 h 25 min tide) | [V] [JPL](https://www.jpl.nasa.gov/images/pia01912-bay-of-fundy/) |

[A] Shoreline: the body map stores sea level and a seabed height per cell; the Surface Chunk height function is the truth, and the shoreline is where terrain crosses `Liquid.Level(position, time)`. No shoreline polyline is stored. At 10 km cells the map only classifies ocean, land and lake basin.

[A] Tides: the equilibrium tide is a closed-form sum over Rails bodies (each moon and the star), cheap and pure, under a metre on an Earth-like body. Real coastal range comes from resonance and shape, which no cheap model captures. Recommendation: one scalar added to sea level, times a per-coast amplification flagged by the Bake (1 on open coasts up to about 20 on resonant funnels: Fundy's 16 m over 0.78 m). A close massive moon gives large tides; the formula handles it.

## 4. Rivers

| Item | Fact | Tag |
| --- | --- | --- |
| Manning | Velocity = R^(2/3)·S^(1/2)/n; discharge = velocity × area. Base n: gravel 0.028 to 0.035, cobble 0.03 to 0.05, boulder 0.04 to 0.07; dense floodplain vegetation adds up to about 0.1 to 0.2 | [S] [USGS WSP 2339](https://pubs.usgs.gov/wsp/2339/report.pdf) |
| Example | R 2 m, S 0.001, n 0.03 gives 1.67 m/s | [calc] |
| Flow maps | 2D flow vectors distort a tiled normal map; noise hides repetition (Valve 2010). Uncharted 4 baked offline fluid simulations into surface and flow data | [S], [V] companion |

[A] A lake is one level plus an extent; a river is not one level. Store each river as a polyline of nodes with position, bed height, width, discharge and a parent id for confluences ([erosion-and-hydrology.md](erosion-and-hydrology.md), option B). Discharge is flow accumulation times a Climate runoff factor; width and depth follow hydraulic geometry. A query finds the nearest segment, interpolates the level, carves the channel (Gameplay Output) and bakes the flow map (Visual Output). Level never rises downstream. Refinement inside a chunk is keyed by segment id and arc length, not by chunk, so it agrees at borders.

Velocity: Manning for the gameplay current with a per-biome n. A rapid is where the Froude number V/√(g·depth) nears 1 [M]; flag it for foam, particles and audio. Mouths take the tide-adjusted sea level and widen into an estuary; confluences sum discharge.

## 5. Waterfalls

Origins: hard rock over soft, hanging valleys, faults, base-level drops; they retreat upstream [S]. Niagara: 51 m, 2,400 m³/s, retreat 1 to 1.5 m a year historically [V]; more in the companion.

[A] Stream power in the Bake makes knickpoints as profile steps. Mark node pairs whose bed drop exceeds a threshold (say 5 m over a chunk distance) as a fall: height, discharge, plunge pool. The face is a Gameplay Output cliff; the sheet, mist sized from discharge and height, and foam ring are Visual Output. Audio loudness from discharge × √height. Falls wider than a chunk key the sheet by river node.

## 6. Ice

Lake ice thickens with the square root of freezing degree-days (Stefan); about 10 cm of clear ice holds a person; river ice is weaker [S] (companion).

[A] Thickness = C·√(freezing degree-days since freeze-up), from the Calendar and a latitude and altitude temperature model, with no daily state. Walkable ice (Gameplay Output) above 10 cm sets a collider and friction. Thaw mirrors it. Rivers freeze later and thinner; salt water at a lower point. Calving faces are Bake shape plus cosmetic bergs; moving bergs would be replicated state, so keep them static or Visual.

## 7. Non-water liquids

Titan: calm, threshold 0.4 to 0.7 m/s, near-mirror radar surface [S]. Io's Loki Patera: a basaltic lava lake near 1475 K with a crust up to about 7 m that founders over a 540-day cycle [S]; how runny Io lava is remains disputed [S].

[A] A `LiquidKind` record: density, viscosity, surface tension, refractive index, absorption and scattering, emission and temperature (lava), freezing and boiling points (so ice and vapour follow Climate), wave threshold, a crust flag. Physics derives defaults (ADR 0023), the Recipe overrides. Venus's sulphuric acid is cloud, so it belongs in `AtmosphereDesc`. Brines are a salinity scalar moving density and freezing point. Lava crust walkability and damage are Gameplay Output; glow is Visual Output and needs tone mapping.

## 8. Seasonal and weather-driven water

[A] Pure functions can give: discharge scaled by a seasonal runoff curve from Climate, seasonal lake levels, ephemeral lakes in endorheic basins, tide, ice. Each stays inside the Bake's channels and basins. Flood levels follow discharge, so they are Gameplay Output only if the Authority evaluates the same function. Not pure: water moved by players (dams, digging) and flood memory; out of scope. Time-varying procedural levels are uncommon in games [M]; test early.

## 9. LOD and budgets

[A] From orbit: a sphere at sea level with Atmosphere-aware colour, Fresnel sky reflection and sun glint whose roughness comes from wave slope variance at the current wind: one number per cell, so glint follows weather without waves. Mid range: Gerstner or a coarse FFT cascade on a camera-centred grid. Near: FFT cascades (about 3; a measured budget), foam and shoreline in the chunk shader. Ice, delta colour and turbid coasts come from the body map.

Starting budgets to measure on the laptop RTX 3070 and the AMD integrated GPU: one 256² FFT cascade a frame; Gerstner on Low. [calc] Gameplay sum: 32 components × 32 points × (1 + 4 rest-position passes) ≈ 5,000 component evaluations per boat per tick, fine for a few boats.

## 10. Gotchas

- A sea needs hours and fetch to build. Drive height from fetch and duration (a Weather storm age) and a low-pass of wind over the last hour, never from gusts.
- GPU FFT and CPU waves never match to the bit; FFT buoyancy risks desync on a networked Authority [A].
- Gerstner displacement moves which water sits at (x, z); naive height lookup is wrong [V].
- A shader distance fade must be mirrored, or deliberately ignored, on the CPU [V].
- Crest's GPU queries are asynchronous: fine for rendering, unusable for rollback or the Authority [V].
- Rivers cross chunk borders: key refinement on global ids.
- A 10 km body map misses small streams; stream-order thresholds decide which rivers exist.
- Tides on a gentle beach move the shoreline far: 0.5 m on a 1:500 slope is 250 m [calc].
- A mirror sea (Titan) has no wave normals, so reflections must show the correct sky and horizon.
- Lava has no refraction look and strong HDR emission; do not reuse the water absorption path.

## 11. What this means for CaelithasEngine [A]

- **Bake:** ocean/land per cell, basin levels, river polylines with discharge and bed, knickpoints, glacier outlines, coast amplification flags.
- **Climate:** per-cell runoff, seasonal temperature (ice), prevailing wind and an open-water fetch estimate, sea-ice extent.
- **Weather:** `Wind(position, time)`, a storm list for swell, a smoothed wind history for sea state. A Weather Override may force a storm; keep it one scalar (a sea-state level), not a field.
- **`ISurface.Liquid`:** `Level(position, time)`, `Waves(position, time)` and `Kind`. Lake: level and extent. River: polyline with a level profile. Sea: sea level + tide + Gameplay wave sum. One function, three readers (render, buoyancy, audio).
- **ADR 0029:** Gameplay Output is the wave sum, tide, river level and current, ice thickness. Visual Output is FFT, foam, flow-map detail, glint, mist, bergs.
- **N10 Clouds:** share the storm list, so a storm at sea has clouds and rain where it raises waves.
- **Docs to touch later:** `water.md` (it says the CPU evaluates "the same wave function" as the FFT; that becomes the Gameplay sum), `universe.md` (`Liquid` contract), `terrain.md` (river polylines).

## 12. Open questions for the maintainer

1. **Swell.** None; per-cell persistent swell; storm-dispersion swell. Recommend storm dispersion if Weather has a storm list, else per cell.
2. **Wave authority.** Gameplay sum with FFT for looks (recommended, keeps ADR 0029); FFT with an approximate CPU twin; Gerstner only.
3. **Gameplay components.** 16, 32 or 64? Recommend 32, tuned by a boat test.
4. **Tides.** Skip; equilibrium only; equilibrium plus per-coast amplification. Recommend the last, off by default per Recipe: it costs one scalar.
5. **River form.** Polylines with a level profile (recommended) or a per-chunk level raster.
6. **Smallest river.** A Recipe parameter, default near 10 m wide at Earth size?
7. **Seasonal level.** Pure function of Climate (recommended) or fixed. Are floods Gameplay Output?
8. **Ice.** Walkable lake and river ice, or visual only? Recommend walkable lakes, visual sea ice first.
9. **Liquids.** Water only; plus lava; plus methane? Recommend water and lava, with `LiquidKind` complete from the start.
10. **Waterfalls.** Bake-flagged sites only (recommended, height cap per Recipe) or any steep segment?
11. **Shoreline.** Confirm terrain-level crossing as the only shoreline (recommended), so tides and floods move it for free.
12. **Orbit look.** Sun glint from slope variance in the first atmosphere pass, or later?
