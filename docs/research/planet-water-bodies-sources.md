# Planet water bodies: sources and detail tables

Companion to [planet-water-bodies.md](planet-water-bodies.md). Same legend: [V] read at the source this session, [S] abstract, search summary or secondary source, [M] memory or unverified, [calc] computed here.

## Wave spectra and renderers

| Item | Fact | Tag | Source |
| --- | --- | --- | --- |
| Tessendorf 2001 | Fourier synthesis of a height field from a random-phase spectrum (Phillips in the course notes) with the deep-water dispersion relation; choppy horizontal displacement; tiles and loops in time. Sea of Thieves used this FFT approach, stylised | [S] | [Sea of Thieves, SIGGRAPH 2018](https://dl.acm.org/doi/10.1145/3214745.3214820) |
| Horvath 2015 | TMA for the non-directional part (JONSWAP with a finite-depth factor), several directional spreading functions, a "swell" parameter that stretches waves into parallel trains | [S] | [ACM](https://dl.acm.org/doi/10.1145/2791261.2791267) |
| Horvath reference code | Pierson-Moskowitz, JONSWAP or TMA; Cos2, Mitsuyasu, Hasselmann or Donelan-Banner spreading | [S] | [EncinoWaves](https://github.com/blackencino/EncinoWaves/blob/master/src/EncinoWaves/Tests/OceanTestMain.cpp) |
| JONSWAP | Peak angular frequency 22 (g²/(U₁₀·X))^(1/3) and energy constant 0.076 (U₁₀²/(X·g))^0.22, X the fetch; peak factor γ = 3.3, widths 0.07 below and 0.09 above the peak (Hasselmann et al. 1973) | [V] | [arXiv 2606.28165](https://arxiv.org/html/2606.28165v1) |
| JONSWAP γ range | 1 to 7 | [M] | |
| wavespectra defaults | γ 3.3, α 0.0081, σ 0.07 and 0.09; no fetch formulas on that page | [V] | [wavespectra docs](https://wavespectra.readthedocs.io/en/v4.4.1/generated/wavespectra.core.npstats.jonswap.html) |
| Pierson-Moskowitz | Fully developed: significant height about 0.0214 U₁₉.₅² on Earth, which is 0.21 U²/g, U at 19.5 m | [V] | arXiv 2606.28165 |
| Titan fully developed sea | Peak period 2πU/g and wavelength 2πU²/g: 4.6 s and 4.6 m at 1 m/s; minimum fetch about 17 km for full development at 1 m/s | [V] | [arXiv 1905.11251](https://arxiv.org/html/1905.11251) |
| Shallow water | TMA kills long waves in shallow water; long-wave speed √(g·h), about 200 m/s at 4 km depth | [M], [calc] | |

## Titan seas

| Item | Fact | Tag | Source |
| --- | --- | --- | --- |
| Lorenz and Hayes 2012 | Titan model: fully developed H_s ≈ 0.2 U² in SI units (Titan gravity already inside); in dimensionless form close to the Earth rule 0.2 U²/g; prefactors vary by about 2 across data sets. Threshold for wave generation 0.4 to 0.7 m/s, depending on liquid viscosity | [S] search summaries; Elsevier and ADS blocked | [ScienceDirect](https://www.sciencedirect.com/science/article/abs/pii/S0019103512000875) |
| Schneck et al. 2026 | 0.2 U² fits at low wind and overpredicts at higher wind | [S] | [JGR Planets](https://agupubs.onlinelibrary.wiley.com/doi/10.1029/2025JE009490) |
| Detelich 2026 | Threshold-wind waves under 15 mm, storm waves up to 48 cm on Ligeia Mare | [S] | [JGR Planets](https://agupubs.onlinelibrary.wiley.com/doi/10.1029/2026JE009693) |
| Ligeia Mare, T91 | About 1 mm rms (0.5 to 1.5 mm as later cited); no wave activity seen | [S] | [Zebker 2014](https://agupubs.onlinelibrary.wiley.com/doi/full/10.1002/2013GL058877) |
| Ontario Lacus, T49 | Under 3 mm rms over the 100 m Fresnel zone | [S] | [Wye et al. 2009](https://agupubs.onlinelibrary.wiley.com/doi/10.1029/2009GL039588) |
| Kraken Mare | Roughness 6 to 10 mm from altimetry (Grima 2017) | [S] | same search |
| Titan winds | About 0.5 m/s most of the year over Kraken Mare, rising to about 2 m/s in summer | [S] | arXiv 1905.11251 via search |

## Buoyancy and game ocean sources

| Item | Fact | Tag | Source |
| --- | --- | --- | --- |
| Godot water kit devlog | CPU height search: four fixed-point passes for the rest position, checked against a 30-pass search. The shader fades waves between 140 and 420 m from the camera; the CPU query does not. CPU and shader agreement rests on shared formulas and clock; no direct comparison test | [V] | [devlog](https://reeboolabs.itch.io/godot-water-kit/devlog/1824674/boats-on-gerstner-waves-in-godot-4-one-wave-function-in-the-shader-and-in-gdscript) |
| Crest queries | Asynchronous: positions go to a compute shader on the GPU, or CPU queries for platforms without a GPU and authoritative servers. Call each frame until results are ready; one query per id per frame; a minimum length drops waves shorter than half of it. No frame count and no cap stated | [V] | [queries](https://docs.crest.waveharmonic.com/Manual/Advanced/Queries.html), [older docs](https://crest.readthedocs.io/en/stable/user/collision-shape-and-buoyancy-physics.html) |
| Black Flag | FFT ocean on one mesh, built for every Beaufort level; boat-water contact faked (the plane cuts the hull) | [S] | [fxguide](https://www.fxguide.com/fxfeatured/5-things-you-need-to-know-about-the-tech-of-assassins-creed-iv-black-flag/), [Schreibt](https://simonschreibt.de/gat/black-flag-waterplane/) |
| UE5 Water | 10 floating bodies quoted at 0.1 to 0.3 ms CPU | [S] | [guide](https://www.strayspark.studio/blog/ocean-water-simulation-ue5-guide) |

## Tides, rivers, waterfalls, ice, lava

| Item | Fact | Tag | Source |
| --- | --- | --- | --- |
| Equilibrium tide | Rigid Earth, lunar: +0.358 m to −0.179 m, 0.538 m in total; solar potential 0.45 of the lunar | [V] | [Murphy notes](https://tmurphy.physics.ucsd.edu/apollo/doc/tides.pdf) |
| Open ocean | Range about 0.5 to 1 m | [S] | [Gjevik](https://farleia-forlag.no/tides_unis_2013.pdf) |
| Bay of Fundy | Minas Basin range can reach 16 m when factors are in phase; Bay of Fundy-Gulf of Maine natural period about 13 h, near the 12 h 25 min lunar tide; mean spring range 14.5 m | [V] JPL; [S] FORCE | [JPL](https://www.jpl.nasa.gov/images/pia01912-bay-of-fundy/), [FORCE](https://fundyforce.ca/learning-portal/tides) |
| Manning n | Base values: gravel 0.028 to 0.035, cobble 0.030 to 0.050, boulder 0.040 to 0.070; dense floodplain vegetation adds up to about 0.1 to 0.2 | [S] | [USGS WSP 2339](https://pubs.usgs.gov/wsp/2339/report.pdf) (403; [FHWA copy](https://www.fhwa.dot.gov/bridge/wsp2339.pdf)), [WSP 2441](https://pubs.usgs.gov/wsp/2441/report.pdf) |
| Flow maps | Artist-authored 2D flow vectors distort a tiled normal map in the pixel shader; noise hides repetition | [S] | [Vlachos, Valve 2010](https://alex.vlachos.com/graphics/Vlachos-SIGGRAPH10-WaterFlow.pdf) |
| Uncharted 4 rapids | Offline fluid simulations give river surface and flow data; motion split into cheap procedural geometry and visual elements | [V] listing | [Gonzalez-Ochoa, SIGGRAPH 2016](https://advances.realtimerendering.com/s2016/index.html) |
| Waterfall origins | Knickpoints: hard over soft rock, hanging valleys, faults, base-level drops; retreat by undercutting | [S] | [Waterfall](https://en.wikipedia.org/wiki/Waterfall) |
| Niagara | Falls 51 m (Horseshoe about 57 m); mean flow 2,400 m³/s; retreat 1 to 1.5 m a year historically, about 0.3 m now | [V] | [Niagara Falls](https://en.wikipedia.org/wiki/Niagara_Falls) |
| Other falls | Kaieteur about 663 m³/s; Angel Falls 979 m total, 807 m plunge; Yosemite Falls about 740 m over a hanging valley | [S] | [Kaieteur](https://en.wikipedia.org/wiki/Kaieteur_Falls) |
| Lake ice | Thickness grows with the square root of freezing degree-days (Stefan); about 1 inch per 15 °F degree-days; snow slows growth. 10 cm clear ice for a person, 13 to 18 cm for a snowmobile, 20 to 30 cm for a car; river ice about 15 % weaker, white ice half as strong | [S] | [Grit](https://www.grit.com/community/weather/nice-ice-zb0z1902/), [ice safety](https://publications.aqua.wisc.edu/download/dangerthinice-pdf/) |
| Sea ice | Seawater freezes near −1.8 °C; brine weakens it | [M] | |
| Io lava | Loki Patera: basaltic lava lake, liquidus about 1475 K, crust up to about 7 m over a 540-day cycle, a foundering front at about 1 km a day; Pillan above 1700 K, Pele at least 1600 K | [S] | [Matson 2006](https://agupubs.onlinelibrary.wiley.com/doi/10.1029/2006JE002703), [arXiv astro-ph/0605240](https://arxiv.org/pdf/astro-ph/0605240) |
| Io lava viscosity | Sources disagree (pahoehoe-like vs komatiite-like) | [S] | [VolcanoCafe](https://www.volcanocafe.org/a-tour-of-ios-prometheus-lava-flow-when-galileo-spacecraft-captured-hot-flowing-pahoehoe-breakouts/) |

## Other links cited in earlier drafts

[Nature Communications 2024, Titan seas](https://www.nature.com/articles/s41467-024-49837-2) (roughness context, [S]); [arXiv 2009.00204](https://arxiv.org/pdf/2009.00204) (tides, not readable on fetch); [ChasingFalls](https://www.chasingfalls.org/blog/how-waterfalls-form) and [Nugget Falls](https://en.wikipedia.org/wiki/Nugget_Falls) (waterfall origins, [S]).

## Not verified

Tessendorf's paper (403), Horvath's PDF, the Sea of Thieves talk beyond the abstract, Black Flag slides, the Manning tables at USGS (403; values from search), breaker index and Green's law (memory), Lorenz and Hayes 2012 beyond search summaries (Elsevier and ADS blocked), the fetch for 75 % of full height on Titan (removed), the dispersion relation with surface tension (memory).
