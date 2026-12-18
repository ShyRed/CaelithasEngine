# Solar System surface conditions, weather and liquids (body-preset reference numbers)

What this note is for: measured numbers for the bodies a Recipe might imitate (gravity, pressure, temperature, wind, clouds, rain, lightning, liquids), so body presets start from data and not from fiction. It tests the four-layer hypothesis (Bake, Climate, Weather, local visual) against what real bodies do. Airless and giant-planet tables, myths, licences, photo candidates and the source list are in [solar-system-weather-sources.md](solar-system-weather-sources.md). It does not repeat `atmosphere.md` (scattering, units) or `orbits-and-star-systems.md` (Rails, flux).

Legend: `[V]` verified at the source this session (page read), `[S]` secondary source, search summary or abstract only, `[M]` memory/unverified, `[calc]` computed here, `[A]` our analysis. Untagged cells are `[M]`: verify before a Reference Set is signed off.

## 1. The claims the brief asked to check

| Claim | Status (2026-12) | Source |
| --- | --- | --- |
| Electrical discharges on Mars | **Confirmed.** Chide et al., Nature 647, 865-869 (26 Nov 2025): 55 events over two Martian years in about 28 h of SuperCam microphone recordings, with an electrical and an acoustic signature, mostly with dust devils and dust-storm fronts; 16 in the only two close dust-devil encounters `[S]`. Arcs a few centimetres long, not Earth-style bolts `[V]` | [Nature](https://doi.org/10.1038/s41586-025-09736-y) (abstract via search), [CNRS](https://www.cnrs.fr/en/press/electric-discharges-detected-mars-first-time) |
| Lightning on Venus | **Disputed, weakening.** Venus Express whistlers (2007) were read as lightning. Akatsuki's lightning camera saw no flash in 16.8 h of nightside watching, implying a rate over 1000 times below Earth's for Earth-like clustering (Lorenz et al. 2019); one later candidate flash (2020). Parker Solar Probe whistlers point to a magnetospheric source: George et al. 2023, and Malaspina et al. 2026 from the 2024 flyby at about 400 km, with waves travelling toward Venus. Discharges near the surface are not ruled out. A 2025 NO study also constrains powerful lightning | `[S]` [Lorenz 2019](https://doi.org/10.1029/2019GL083311), [CU Boulder 2026](https://www.colorado.edu/today/2026/12/07/does-hellish-venus-have-lightning-scientists-zap-50-year-old-theory), [arXiv 2510.00973](https://arxiv.org/pdf/2510.00973) |
| Venus surface vs cloud-top wind | Surface about 0.25-1 m/s (Venera, Pioneer Venus; below 1 m/s in the lowest 100 m per Lorenz 2016). Cloud tops (65-70 km) about 100 m/s westward, nearly constant 50N-50S, period about 4 Earth days; zonal wind rises almost linearly with height | `[V]` [Sanchez-Lavega 2017](https://web.lmd.jussieu.fr/~slebonnois/pub/REF/2017SSRv..212.1541S.pdf), [Read and Lebonnois 2018](https://web.lmd.jussieu.fr/~sllmd/pub/REF/2018AREPS..46..175R.pdf) |
| Ligeia Mare depth | About 160 m at the deepest point of one 300 km radar track (Cassini T91, 23 May 2013; Mastrogiuseppe et al. 2014, GRL 41, 1432), nearly pure methane-ethane; the track was off-centre and a later paper uses 170 m. Vid Flumina canyons feeding it are up to about 570 m deep with walls steeper than 40 degrees (Poggiali et al. 2016) | `[V]` [ESA](https://www.esa.int/Science_Exploration/Space_Science/Cassini-Huygens/Profile_of_a_methane_sea_on_Titan); `[S]` [Mastrogiuseppe 2014](https://doi.org/10.1002/2013GL058618), [Poggiali 2016](https://doi.org/10.1002/2016GL069679) |
| Titan rain, wind, dunes | Huygens surface wind under 1 m/s (some papers under 0.5). Storm models give about 5 m/s near a storm centre; dune saltation threshold about 0.9 m/s at 35 m. Longitudinal dunes up to about 100 m high, about 1 km wide, tens to hundreds of km long. Cassini saw dust storms, needing winds about five times the mean | `[V]` [Stahler arXiv 1905.11251](https://arxiv.org/pdf/1905.11251), [ESA dust storms](https://www.esa.int/articles/about-us/directorates/science/cassini-huygens/dust-storms-on-titan-spotted-by-cassini-for-the-first-time), [Charnay arXiv 1504.03404](https://arxiv.org/pdf/1504.03404) |
| Mars global dust storms | Catalogues disagree. Shirley et al. 2020 count 14 planet-encircling storms in 13 of 30 Mars years with known status (about 43%); Shirley 2015 and others say about one year in three; including doubtful years gives 1/4 to 1/3. Spacecraft-era confirmed storms: 1956, 1971, 1973, 1977 (two), 2001, 2007, 2018, all starting between Ls 185 and 300 `[S]`. The 2018 storm was seen on 30-31 May at Ls 184.9, the first confirmed to start in the northern hemisphere `[V]` | `[S]` [Shirley 2020](https://doi.org/10.1029/2019JE006077); `[V]` [arXiv 1906.00963](https://arxiv.org/abs/1906.00963) |
| Mars dust devils | Few to tens of metres across, under 1 km tall. Jezero (MEDA): about 5 vortices and 1 dust devil per sol, peak at noon, 1.3-3.4 per km² per sol. InSight saw 2-7 vortex encounters per sol depending on threshold. During the 2018 storm devils dropped below pre-storm rates | `[V]` [Hueso 2023](https://agupubs.onlinelibrary.wiley.com/doi/10.1029/2022JE007516), [Toledo 2023](https://agupubs.onlinelibrary.wiley.com/doi/10.1029/2022JE007494), [arXiv 2107.12456](https://arxiv.org/pdf/2107.12456), [arXiv 1910.14135](https://arxiv.org/pdf/1910.14135) |
| Mars snow | Phoenix lidar saw water-ice snow falling from clouds at 3.5-4 km (2008), reaching the ground at night. CO2 snow falls in polar night; up to about 15% of cap mass may be snow (Alsaeed and Hayne 2022) | `[V]` [JPL PIA11200](https://www.jpl.nasa.gov/images/pia11200-lidar-measurements-of-snow-falling-from-martian-clouds/), [Hayne 2012](https://agupubs.onlinelibrary.wiley.com/doi/full/10.1029/2011JE004040) |
| Neptune, Saturn, Jupiter winds | Neptune more than 2,000 km/h (about 560 m/s), the windiest planet. Saturn about 500 m/s at the equator; the polar hexagon jet only about 90 m/s. Jupiter up to 539 km/h at the equator. All at cloud-top levels near 1 bar | `[V]` NASA [Neptune](https://science.nasa.gov/neptune/neptune-facts/), [Saturn](https://science.nasa.gov/saturn/facts/), [Jupiter](https://science.nasa.gov/jupiter/jupiter-facts/) |

## 2. Rocky bodies with air

Mars and Venus rows are `[V]` from the NASA NSSDC fact sheets ([Mars](https://nssdc.gsfc.nasa.gov/planetary/factsheet/marsfact.html), [Venus](https://nssdc.gsfc.nasa.gov/planetary/factsheet/venusfact.html)), read by the author; the sheets timed out during review. The Earth column is standard values, `[M]` until the Earth sheet is read.

| | Earth `[M]` | Mars | Venus | Titan |
| --- | --- | --- | --- | --- |
| Gravity m/s² | 9.80 | 3.73 [V] | 8.87 [V] | 1.35 |
| Surface pressure | 101.3 kPa | 0.636 kPa mean, 0.40-0.87 [V] | 9.2 MPa [V] | 146.7 kPa; NASA: about 60% above Earth's [V] |
| Air | N2 78, O2 21 | CO2 95.1, N2 2.6, Ar 1.9 [V] | CO2 96.5, N2 3.5 [V] | N2 about 95, CH4 about 5 [V] |
| Surface density kg/m³ | 1.2 | about 0.02 | about 65 [V] | about 5.4 |
| Mean surface T | 288 K | 214 K [V] | 737 K [V] | 94 K (-179 °C) [V] |
| Range | diurnal 5-15 K | Viking 1 diurnal 184-242 K [V]; poles about 150 K (CO2 frost) | night = day within a few K | diurnal under 2 K; pole-equator about 3 K |
| Rotation / day | 23.93 h | sol 24.66 h [V] | -5832.6 h, solar day 2802 h [V] | 15.95 d, locked |
| Obliquity | 23.4 deg | 25.2 deg [V] | 177.4 deg [V] | 26.7 deg (Saturn's) |
| Surface wind | 3-10 m/s typical; record gust 113 m/s (Barrow Island, 1996) [V] | few m/s, gusts 10-30 m/s, weak in force | 0.25-1 m/s [V] | under 1 m/s [V]; storms about 5 m/s |
| Winds aloft | jets 50-100 m/s near 10 km | 30-60 m/s, about 100 in dust storms | about 100 m/s at 65-70 km [V] | stratospheric superrotation about 100+ m/s |
| Clouds | water, to 15 km | thin water ice 10-60 km, CO2 ice above 60 km | sulphuric-acid deck 47-70 km | methane clouds 8-40 km, rare big storms |
| Precipitation | water, about 1 m/yr | water-ice snow, CO2 snow [V] | acid virga, never reaches ground | methane rain, rare and intense |
| Lightning | about 44 flashes/s globally [V] | small discharges confirmed 2025 [S] | disputed (section 1) | not detected |
| Dust or haze tau | 0.1-0.3 | about 0.6 before the 2018 storm, 8.5 peak at Gale [S] (Guzewich 2019) | cloud tau about 30 | haze 3-5 in the visible |
| Surface liquid | oceans 71%, mean depth 3.7 km | none stable; brines possible | none | methane-ethane seas and lakes on about 1.1% of the surface, mostly north [S] (Hayes 2016); Ligeia about 160 m [V] |
| Notable | monsoons, cyclones, fronts | global dust storms; CO2 cap cycle moves about a quarter of the air | superrotation, polar vortex | 100 m dunes [V], river channels, seasonal clouds |

`[A]` Pressure decides what wind does. On Mars, 20 m/s moves little because dynamic pressure is tiny; on Venus, 1 m/s in 65 kg/m³ air moves dust like slow water. Dynamic pressure is half density times speed squared [calc]: Mars at 20 m/s gives about 4 Pa, Venus at 1 m/s about 33 Pa, Earth at 10 m/s about 60 Pa.

## 3. Presets `[A]` and what to derive

ADR 0023: physics derives defaults, overrides win. Derive what follows from mass, radius, flux, rotation and composition; author the historical accidents.

| Preset | Based on | Derived | Authored in the Recipe |
| --- | --- | --- | --- |
| Earthlike | Earth | gravity, scale height, Hadley-cell count from rotation, equilibrium temperature, lapse rate, tidal-lock flag | ocean fraction, land layout, plate count, humidity, cloud cover, storm rate |
| Mars-like | Mars | gravity, CO2 frost line, dust-devil rate from insolation | dust tau baseline, global-storm odds per year (default 1/3, catalogues 1/4 to 0.43), cap size |
| Venus-like | Venus | greenhouse temperature, scale height, near-zero surface wind | cloud deck altitude, superrotation speed, volcanoes |
| Titan-like | Titan | temperature from flux and haze albedo, low rain rate, tidal lock | methane humidity, lake fraction (about 1%, one hemisphere favoured), dune belt, haze tau |
| Airless cratered | Moon, Mercury | day-night swing, polar cold traps from low obliquity | crater age and size distribution, regolith depth |
| Io-like volcanic | Io | heat flow from tidal forcing (needs eccentricity, resonance) | vent count, plume height, lava lake fraction |
| Icy-shell ocean moon | Europa, Enceladus | surface T from flux, plume height from gravity and vent speed | shell thickness, vents, fracture density |
| N2 ice world | Pluto, Triton | N2 vapour pressure from surface T (strongly nonlinear) | glacier basin, haze, plume flag |

Recipe parameter groups: mass, radius, rotation, obliquity, composition, surface pressure (or inventory), flux and albedo, liquid kind and fraction, dust or haze tau, cloud kind and base altitude, storm-rate scale, lightning flag, seed.

## 4. What this means for CaelithasEngine `[A]`

- **The four layers hold, but add a slot.** Weather kinds differ per body: Earth has fronts and cells, Mars dust devils plus rare planet-wide storms, Venus and Titan nearly constant weather, the Moon none. A body's **weather kind set** is a Recipe field and the Weather layer picks from it.
- **Mars needs a body-level stochastic state.** A global dust storm lasts months and comes in roughly one year in three. Make dust opacity over Universe Time a pure function of seed and Mars-year number (Climate layer, Gameplay-readable), feeding the atmosphere tables and N10 as visual input. Dust devils stay Weather, with visual-only particles on top.
- **Lightning is three cases.** Earth: Weather, drawn on the GPU, damage on the Authority. Mars: centimetre arcs in dust devils; no bolts, at most a faint flicker and a crackle. Venus: flag off by default.
- **Winds aloft and at the surface are separate.** `IAtmosphere.Wind` should take altitude: Venus has 1 m/s at the ground and 100 m/s at 65 km. Foliage and waves read the surface layer, clouds the layer aloft.
- **Liquid kind is data.** Water, methane-ethane (Titan; density about 450-650 kg/m³ `[M]`), lava (Io, emissive), nitrogen ice (a glacier, not a liquid). `ISurface.Liquid` should carry kind, density and viscosity. Titan's seas are calm because the winds are tiny, so wave parameters derive from `Wind`, not authoring.
- **Derive temperature and pressure, author the history.** Mars CO2 and Pluto N2 pressure follow the season: cheap functions of orbit phase.
- **Cloud budget.** Mars and Titan clouds fit N10's flat layer for Low; Venus is one opaque flat deck; only Earthlike needs the volumetric path.
- **Bake additions.** Dune fields, polar caps, lava lakes and hotspot maps are Gameplay Output. Plumes (Enceladus, Triton, Io) are Weather events at bake-fixed vents.

## 5. Gotchas

- **One speed, many meanings.** Neptune's 2,000 km/h is at 1 bar; Venus's 100 m/s is at 65 km. Quote altitude with every wind.
- **Mars pressure is seasonal.** About a quarter of the CO2 cycles through the caps; the fact sheet gives 0.40-0.87 kPa `[V]`, so a constant is wrong by tens of per cent.
- **Dust-devil rates depend on the threshold** (2-7 per sol at InSight) `[V]`.
- **Titan depth is local.** 160 m is one off-centre track; Kraken Mare is less constrained `[S]`.
- **Dust storm odds depend on the catalogue** (1/4 to 0.43); state which one a preset uses.
- **Venus lightning is a live dispute.** Do not hard-code it either way.
- **Tidal heat is not flux.** Io's heat comes from Jupiter's tides; a flux-only derivation gives cold ground.
- **Thin air carries sound poorly;** audio for Mars needs its own filter (out of scope).

## 6. Open questions for the maintainer

1. **Weather kinds per body.** (a) one generic storm model, (b) a short list of kinds picked by the preset. Recommend (b); Mars dust and Earth fronts do not share a model.
2. **Mars global dust storm.** Ignore, a seeded yearly draw, or physics-forced? Recommend a seeded draw per Mars year, default odds 1/3.
3. **Venus lightning.** Off, on, or preset flag? Recommend a flag, default off, documented as disputed.
4. **Altitude in `Wind`.** Now or later? Recommend now: it is a signature change.
5. **Liquid kinds.** Which ship first? Recommend water plus lava, then methane as parameters of the same shader.
6. **Hadley-cell count.** Derived from rotation or hand-set? Recommend derived, with overrides.
7. **Gas giants.** Sky objects only, or enterable? Recommend sky-only for now.
8. **Tidal heating.** Derive from Rails or author a heat-flow number? Recommend author now, derive later.
9. **Pluto and Triton pressure swing.** Model or fix per preset? Recommend fix per preset.
10. **Reference Set priority.** Recommend Earth, Mars, Moon, then Titan and Io.
11. **JPL images.** JPL's policy allows any use but does not say public domain. Accept them as PD for Reference Sets, or only NASA-hosted copies? (Sources file, section 4.)

## 7. Not verified this session

The Earth column and most Titan, Io and Enceladus cells are from memory; NSSDC timed out during review. Titan haze tau, Venus cloud heights, methane-ethane density, the Enceladus jet rate and the Mars wind and cloud rows need a fetch before a Reference Set is signed off. No photo was licence-checked individually.
