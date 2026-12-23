# Planetary climate and biomes for procedural Orbital Bodies

Primary-source note for the Climate layer: how a body's temperature, wind, rain and biome class can be derived from star flux, rotation, tilt, orbit, pressure and sea level, cheaply and deterministically, for any body from Mars-like to ocean worlds to tidally locked rocks. It feeds a later design doc and ADR, and tests the four-layer proposal (Bake, Climate, Weather, local visual effects). Detail tables and the full source list are in [planet-climate-sources.md](planet-climate-sources.md). Legend: [V] verified at the source this session (page or abstract read), [S] secondary source, search summary or abstract only, [M] memory/unverified, [calc] computed here, [A] our analysis. Formulas are restated, no code is copied.

## 1. Insolation: flux by latitude, season and time of day

| Item | Fact | Tag |
| --- | --- | --- |
| Daily mean top-of-atmosphere flux | Solar constant over pi, times (a/r)², times [h0 sin(lat) sin(dec) + cos(lat) cos(dec) sin(h0)], h0 the sunset hour angle | [S] https://en.wikipedia.org/wiki/Solar_irradiance (cites Berger 1978, https://doi.org/10.1175/1520-0469(1978)035<2362:LTVODI>2.0.CO;2); [V] https://climlab.readthedocs.io/en/latest/api/climlab.solar.insolation.html |
| Sunset hour angle | cos(h0) = -tan(lat) tan(dec); h0 = pi in polar day, flux 0 in polar night | [S] same |
| Declination | sin(dec) = sin(obliquity) x sin(true solar longitude) | [S] same |
| Distance factor | (a/r)² = ((1 + e cos(true anomaly)) / (1 - e²))², from the orbit equation r = a(1 - e²)/(1 + e cos ν) | [S] same; [calc] |
| Earth global annual mean | about 341.4 W/m² (S0/4); eccentricity changes it only a little, obliquity moves energy between pole and equator | [V] https://climlab.readthedocs.io/en/latest/courseware/Insolation.html |
| Obliquity crossover | Annual-mean insolation is nearly flat at about 54 degrees obliquity; above it the poles get more than the equator (Ward 1974) | [S] Ferreira et al. 2014, Icarus |
| Eccentric orbit | Seasons depend on where perihelion falls. Titan's southern summer comes at perihelion and its south has far fewer lakes (0.3% vs 12% of the area poleward of 50 degrees) | [S] Aharonson et al. 2009; Hayes 2016 |
| High tilt or eccentricity | Strong seasons keep ice-free areas much farther from the star | [V, abstract] https://arxiv.org/abs/1401.5323 |

**Tie to Rails and Calendar [A].** `universe-rails.md` gives each body its rotation with tilt and tidal lock, and the star direction in the body frame is a pure function of Universe Time. So the engine needs no orbital-element series. Two routes, both pure:

1. Closed form: true anomaly from Rails gives the true solar longitude; the formula above gives a daily mean per latitude, for seasonal temperature.
2. Direct: dot the surface normal with the Rails star direction, clamp at zero, scale by 1/r². Exact for hourly sun and consistent with the sky the player sees. One clock, as `gameplay.md` demands.

Tidal lock: insolation is cos(angle from the substellar point), with no day-night cycle and, on a circular orbit, no seasons [A].

## 2. Energy balance: how much model is enough

| Model | What it gives | Numbers | Tag |
| --- | --- | --- | --- |
| Zero-dimensional | One mean temperature from absorbed flux and an effective emissivity | n/a | [A] |
| Budyko / Sellers 1969 | Zonal mean temperature per band; transport as relaxation to the global mean; ice albedo switches at an ice line | | [S] https://arxiv.org/html/1105.4918 |
| Diffusive EBM (North 1975; North, Cahalan and Coakley 1981) | Same, with heat diffusing down the temperature gradient; Legendre solution | OLR = 203.3 + 2.09 T (W/m², T in °C; fit by North and Coakley 1979); D = 0.649 W/m²/°C; ice edge at the -10 °C annual-mean isotherm | [S] https://doi.org/10.1029/RG019i001p00091 |
| Idealised moist GCM | Winds, jets, Hadley cells, precipitation | Supercomputer time | [V, abstract] https://arxiv.org/abs/1407.6349 |

- **D is Earth-tuned.** It multiplies an operator in x = sin(latitude), so it already folds in Earth's radius, air mass and rotation. A body with other rotation or air mass needs D scaled, and slow rotators transport far more heat [A]. The A and B fit is to Earth's present air and does not carry to other greenhouses [A].
- **Ice-albedo bistability.** A warm and a frozen state can both be stable for the same flux and greenhouse [S] (Roe and Baker 2010). [A] So the Recipe must name the branch; a solver started from noise flips a body between ice and ocean on a one-bit change.
- **Eccentric and high-tilt orbits:** 1D EBMs agree with a GCM on circular orbits but differ significantly on eccentric ones [V, abstract] https://arxiv.org/abs/1401.5323. An annual-mean-only EBM is wrong for exactly the exotic bodies a procedural engine will make; run it seasonally.
- **Lapse rate.** Dry adiabat g / cp (about 9.8 K/km on Earth), moist about 3 to 7 K/km, mean tropospheric 6.5 K/km [S] https://en.wikipedia.org/wiki/Lapse_rate. [A] For a generic body use g / cp from the Recipe's gas mix, times a moist factor in 0.5 to 1. Thin air (Mars: about 5 K greenhouse, 50 to 100 K day-night swing [S]) follows local insolation almost at once; gate on column mass.
- **Greenhouse as one number.** An effective grey optical depth tau, surface temperature about T_eq (1 + 0.75 tau)^(1/4) [M, standard grey-gas result]. One scalar per body with an ADR 0023 override.

## 3. Circulation scaling: what changes with rotation

- **Hadley edge.** Axisymmetric theory (Held and Hou 1980, https://doi.org/10.1175/1520-0469(1980)037<0515:NASCIA>2.0.CO;2) gives an edge scaling as 1/Ω [S]. With eddies, Held (2000) gives about Ω^(-1/2), which fits idealised simulations better [S] (Frierson et al. 2007; Walker and Schneider 2006). Kaspi and Showman 2015 plot width against rotation with an Ω^-1 line only as a reference and fit no exponent [V].
- **Global cell.** In an aquaplanet the Hadley cell nearly reaches the poles at 1/8 of Earth's rotation and covers both hemispheres at 1/16 [V] https://doi.org/10.5194/wcd-6-489-2025.
- **Faster rotation:** more jets, stronger pole-equator contrast, with a kink in that contrast at Earth's rotation [V] Kaspi and Showman 2015.
- **Tidally locked:** night side does not fall below about 240 K in a thick aquaplanet [V, abstract] Merlis and Schneider 2010; "Eyeball" (open pool at the substellar point) and airless "Super-Europa" states [S, abstract] Pierrehumbert 2011.

[A] **Cheap rule set for a generic body.** Let R be the body's rotation parameter relative to Earth: rotation rate times radius, over the square root of (gravity x fractional pole-equator contrast x tropopause height). Then:

- Hadley edge latitude: about 30 degrees x R^(-1/2), clamped to 90. At 1/8 Earth rotation this gives 85 degrees, which matches the near-global cell above [calc]. The 1/Ω law would already be global at 1/4 (120 degrees), which the same simulations contradict [calc].
- Cells per hemisphere: 1 at or below about 1/8 Earth rotation, 3 near Earth, more above (jets multiply with rotation [V]; no counts per rate are published in what was read).
- Surface winds by cell: trades (easterly) in the Hadley cell, westerlies in the Ferrel cell, polar easterlies; signs flip for retrograde rotation.
- Slow rotator: one overturning cell, superrotating winds aloft. Locked: surface flow converges on the substellar point.

This is a table, not a solver, and cannot reproduce regime changes. Validate against the idealised-GCM trends, not Earth only.

## 4. Precipitation

Physical skeleton [M, standard meteorology]: rain peaks at the convergence of the trades (ITCZ, near the thermal equator), is low under the sinking branch near 15 to 35 degrees (subtropical deserts [S] https://en.wikipedia.org/wiki/Hadley_cell), has a secondary peak in the mid-latitude storm tracks, and is low at the poles. Windward slopes get orographic rain, leeward slopes a rain shadow. Land far from the sea is drier and swings more. Monsoons follow the ITCZ over large land masses.

Generators that skip wind get rain wrong (Red Blob Games, WorldEngine: sources file, section 3).

[A] **Wind-advected moisture with uplift** is the standard cheap model: sweep cells in wind order; sea cells add vapour up to saturation (a function of temperature); uplift over rising terrain rains out a fraction; descending air dries. It needs the section 3 wind first; one direction per band ignores monsoons; and results depend on sweep order, so on a cube-sphere the order and face-edge handling must be fixed and tested. Cost is linear in cells per season.

## 5. Seasons: function of time, not baked maps

[A] Per cell, temperature is `annual mean + amplitude x cos(season phase - lag)`, with a second harmonic only for high eccentricity or tilt. Ocean cells lag by months, land almost none. Bake per cell: annual mean, first-harmonic amplitude and lag, annual rain, wet-season phase: about 5 values (10 bytes). Calendar supplies the phase. Twelve monthly maps cost 12 times the storage and cannot follow a Recipe change of orbit. Above about 54 degrees of tilt the poles are not the cold end [S], so the amplitude must come from section 1, not a latitude cosine. Ice cover and snow line are thresholds on `T(t)`.

## 6. Biome classification

Whittaker (temperature, rain), Holdridge (adds a PET ratio) and Koeppen-Geiger (monthly thresholds) are compared in the sources file. Beck et al. 2018 publish Koeppen maps at 1 km with 80.0% accuracy against 22,078 stations, CC BY 4.0 [V by the author].

[A] For an Earth-like body, a Whittaker table plus a coldest-month and warmest-month check is cheap, and Koeppen's rules are exact thresholds that can be validated against the Beck maps. Holdridge's PET axis adds fake precision.

**Alien bodies: a Surface Class, not a biome.** Decide the class from temperature range, pressure, solvent, liquid presence and energy. Titan shows why: equatorial dunes [V] https://science.nasa.gov/saturn/moons/titan/facts/, lakes and seas on about 1.1% of the surface, mostly in the north [S] Hayes 2016, seasons of more than seven years [V]. The table is keyed by temperature and precipitation of whatever liquid, with a solvent row (water, methane, none); vegetation classes exist only when the Recipe says life exists. Each class sets `MaterialId` and Scatter rules, so it is Gameplay Output and uses `DetMath`.

## 7. Cost and determinism

**Measured since** by W0a ([results](../plans/worlds-results-bake.md#time-per-stage)): on one thread without load at 256² the energy balance takes 10 ms, not 1, and the moisture sweep 0.47 s, not under 0.1.

[calc] 6 x 1024² = 6.29 M cells; 6 x 256² = 393 k; 6 x 128² = 98 k. A cube face edge spans a quarter of a great circle, so at 256² a cell is about 0.006 body radii (39 km on Earth).

| Stage | Work | Cost [calc, unmeasured] |
| --- | --- | --- |
| Insolation harmonics | a few `DetMath` sin/cos per latitude ring | trivial |
| Zonal seasonal EBM, about 180 bands, implicit tridiagonal step, 360 steps a year for 10 years | about 10^7 flops | about 1 ms |
| 2D explicit diffusion relaxation | The diffusion length is sqrt(D/B), about 0.56 radii; at 256² that is about 90 cells, so explicit sweeps need of order 90² = 8,000 per e-fold of the slowest mode. 500 sweeps spread heat only about 22 cells | not viable; use the zonal EBM or multigrid |
| Moisture sweep, 4 seasons, about 50 ops per cell | 1.3 x 10^9 ops at 1024², 8 x 10^7 at 256² | about 1 s at 1024², under 0.1 s at 256² |
| Biome lookup | table | ms |

- **Solve temperature zonally.** The 1D seasonal EBM is cheap (10 ms measured) and has no cube-sphere seams. Add longitude only through land-sea heat capacity, elevation lapse and the moisture sweep [A].
- **Solve rain at 128² to 256² per face** from a downsampled height, upsample, and apply the lapse correction at full resolution so biomes keep sharp mountain lines [A]. Measure whether 10 km rain-shadow features survive.
- **Determinism:** fixed sweep order; no parallel reductions; `DetMath` for sin, exp and pow (`docs/research/deterministic-maths.md`); a fixed iteration count, never "until converged". Parallelise by face or ring with no shared accumulation.

## 8. Validation targets

Earth zonal annual-mean surface temperature peaks near 27 °C just north of the equator, is below 0 °C poleward of about 60 degrees, with an equator-to-pole contrast near 59 °C and Antarctica far colder than the Arctic [S]. Koeppen fractions from Beck 2018. Mars-like: 50 to 100 K diurnal range [S]. Locked thick air: night side above about 240 K [V, abstract]. Properties: more flux never lowers global temperature; the Hadley edge grows as rotation slows and saturates at 90 degrees.

## 9. Gotchas

- **Seeding a bistable solver** from noise flips bodies between frozen and warm.
- **Annual-mean EBMs** hide the seasons of high-tilt and eccentric orbits.
- **Explicit 2D diffusion** does not converge in a few hundred sweeps (section 7).
- **Earth-tuned A, B and D** do not transfer to other air masses or rotation rates.
- **Independent humidity and temperature** floods the globe (WorldEngine).
- **Sweep order on a cube-sphere** changes results at face seams.
- **Latitude cosines** fail above about 54 degrees of tilt and for locked bodies.
- **The two Hadley laws differ by a square root**; pole-equator contrast kinks at Earth's rotation.

## 10. What this means for CaelithasEngine [A]

**Pushback on the four layers.**

1. Climate is two things: a smooth per-body field (annual mean, amplitude, rain, Surface Class) computed once, the **Climate Bake**, and a closed-form seasonal evaluation. The bake is Gameplay Output when it sets `MaterialId`, Scatter or placements: `DetMath` and golden hashes. The seasonal evaluation reads Gameplay inputs only.
2. Bake and Climate are interleaved. Rain needs mountains, and `terrain.md`'s stream-power erosion and flow accumulation need rain-weighted discharge. So the order is plates and height, then climate from un-eroded height, then erosion and drainage, then biomes (optionally a second climate pass on eroded height). `terrain.md` currently lists erosion before any climate and derives biome temperature from latitude; both need the design doc's decision.
3. Visual-only climate (cloud cover, sky colour) reads the bake in float and carries a Look Revision (ADR 0029).
4. Prevailing wind gets its own small table in the bake, read by `IAtmosphere.Wind`, wave parameters (`water.md`), foliage and Weather. Weather only perturbs it.

**Seams.** `ISurface.Liquid` supplies sea level and the ocean mask. Calendar supplies the phase. Rails supplies the sun vector. `AtmosphereDesc` should gain column mass, greenhouse tau and composition class. N10 cloud coverage reads seasonal rain and humidity from this field.

**Budgets.** Measured by W0a: zonal EBM 10 ms, moisture sweep 0.19 s at 256² per face on 4 threads. [calc]: Storage at 5 values x 2 bytes: 3.9 MB per body at 256², 63 MB at 1024². Runtime evaluation: a few multiply-adds per sample.

## 11. Open questions for the maintainer

1. **Is Climate Gameplay Output?** Recommend Gameplay where it sets `MaterialId` or Scatter; Visual for cloud and sky.
2. **Rain resolution.** 128², 256² or 1024² per face? Recommend 256² plus a full-resolution lapse correction, measured.
3. **Model depth.** (a) rule table, (b) zonal seasonal EBM plus rule table, (c) a small 3D solver. Recommend (b); (c) is neither cheap nor easily deterministic.
4. **Bistability.** Recipe names the branch, or the solver picks? Recommend the Recipe, default derived from flux.
5. **Seasons.** First harmonic baked, or seasonal maps? Recommend the harmonic, plus a second for high eccentricity or tilt.
6. **Alien bodies.** Surface Class table with a solvent row now? Recommend the shape now, water rows first.
7. **Tidally locked bodies.** Support in v1 or reject locked Recipes? Recommend support via the same table.
8. **Pass order.** Height, climate, erosion and drainage, biomes: confirm, because it changes `terrain.md`.
9. **Validation reference.** Beck 2018 maps (CC BY 4.0, attribution needed) as the target table?
10. **Ocean heat transport and monsoons.** Recommend skip first (continentality only).
11. **Who owns Wind.** One table read by `IAtmosphere.Wind`, `water.md` and `foliage.md`? Recommend yes.
12. **Hadley law.** Eddy-limited Ω^(-1/2) as default with an override? Recommend yes; 1/Ω over-widens slow rotators.
