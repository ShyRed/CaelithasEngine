# Procedural weather: per-game detail, scales and sources

Companion to [procedural-weather.md](procedural-weather.md). Legend as there: [V] read at the source this session, [S] secondary source, search summary or fan resource, [M] memory or unverified, [calc] computed here, [A] our analysis.

## 1. What shipped games publish

| Game | What is published | Tag and source |
| --- | --- | --- |
| Microsoft Flight Simulator | Weather is not computed on the client. meteoblue runs a model on 250 million cells with 60 vertical layers up to the stratosphere and delivers it in real time; update rate and offline fallback are not stated | [V] https://business.meteoblue.com/articles/microsoft-flight-simulator-partnership-meteoblue; https://developer.microsoft.com/en-us/games/articles/2021/07/microsoft-flight-simulator-the-future-of-game-development/ |
| Horizon Zero Dawn (Nubis) | A 2D weather map sampled by world XZ holds coverage, cloud type and precipitation. In 2017 a weather simulation writes it as an RGB texture, any texture can override it, and a scheduler picks states by chance among those allowed per time of day | [S] https://www.advances.realtimerendering.com/s2015/index.html; 2017 slides https://advances.realtimerendering.com/s2017/Nubis%20-%20Authoring%20Realtime%20Volumetric%20Cloudscapes%20with%20the%20Decima%20Engine%20-%20Final%20.pdf (too large to fetch) |
| Horizon Forbidden West | Clouds move by a wind offset that grows with time and is subtracted from the noise sample position; superstorms are authored VFX tied to story | [S] https://www.guerrilla-games.com/read/nubis-evolved; fan notes https://github.com/spiderlili/Game-Conference-Notes/blob/main/DevelopBrighton2022/The%20Real-Time%20Volumetric%20Superstorms%20of%20Horizon%20Forbidden%20West.md |
| Red Dead Redemption 2 | Bauer, SIGGRAPH 2019: one sky, cloud, fog and volumetric system sharing data. Slides (232 MB) not read. A mod page counts 22 weather states | [V] abstract https://advances.realtimerendering.com/s2019/index.htm; [S, mod page] https://www.nexusmods.com/reddeadredemption2/mods/10761 |
| Breath of the Wild | Fan wiki: 94 map areas map to 20 climates; each climate gives odds for clear, cloudy, rain, heavy rain, snow and thunderstorm, and temperature by height; weather changes every 4 in-game hours; some quest areas have fixed weather. Rain stops climbing and lightning is drawn to metal (widely documented play mechanics). No Nintendo source found | [S, fan wiki only] https://zeldawiki.wiki/wiki/Weather (403, search summary); designer blog https://gangles.ca/2018/02/28/intentionality-improvisation/ (not reachable this session) |
| Ghost of Tsushima | One authored wind vector (it can change with weather; a separate guiding wind points at the objective), magnitude varied over the map by time-varying Perlin noise, and "vorticles" (position, orientation, radius, direction) summed brute force per sample, up to hundreds. Particles look several heights ahead and are pushed upward over terrain. No global wind field; no rates or resolutions given | [V] https://www.gamedeveloper.com/design/using-vorticles-to-simulate-wind-in-i-ghost-of-tsushima-i- ; [S] https://blog.playstation.com/2021/01/12/how-stunning-visual-effects-bring-ghost-of-tsushima-to-life/ |
| Star Citizen | October 2024 report, R&D section: a compute pass animates the global cloudscape from planet temperature, humidity and wind; the same data builds a weather map "to allow weather to drive VFX, physics, and gameplay", holding precipitation and potential lightning positions; an API samples it on GPU and CPU; rain volumes are columns under heavy cloud. Stated as work in progress | [V, forum mirror of the RSI Comm-Link] https://www.rsiserver.com/thread/3495-star-citizen-monthly-report-october-2024/ (original https://robertsspaceindustries.com/comm-link/transmission/20282-Star-Citizen-Monthly-Report-October-2024) |
| No Man's Sky | Planets have storm tiers fixed per planet; update 5.0 reworked weather; 5.5 added gas-giant storms. Seeding is not published | [S, fan wiki and press] https://nomanssky.fandom.com/wiki/Weather, https://kotaku.com/no-man-sky-patch-5-0-free-helldivers-mechs-1851596276 |
| Valheim | Every 11 min 6 s the game picks a new weather for the biome the player is in, from per-biome odds (Meadows 86% clear, Swamp always rain), read from the 1.0.21 game files by a fan site. Claims that the generator is keyed by elapsed time and identical in every world come only from a fan wiki | [S, fan datamine] https://valheimdb.com/weather; [M, fan wiki, 402 on fetch] https://valheim.fandom.com/wiki/Environment |
| Minecraft | Two independent timers. Rain flag on 10 to 20 min, off 10 min to 2.5 h; thunder flag on 3 to 13 min, off 10 min to 2.5 h, and only acts while it rains. Sleeping clears the weather but not the timers. `/weather` forces a type and duration | [V] https://minecraft.wiki/w/Weather. Thunderstorm share about 1.4% of the time [calc: (15/95) x (8/88), uniform durations] |
| Death Stranding, Elite Dangerous | No technical write-up found. Timefall is a gameplay system that ages what it touches | [S] https://en.wikipedia.org/wiki/Death_Stranding |
| Hobby project | "Weather is a deterministic function of the world, the place and universal time"; a cheaper lookup path skipped fronts, so forecast, map and surface agreed only 66% of the time until all views used one computation | [V] https://github.com/Pirata385/Procedurality-3D/pull/7 (hobby code, weak evidence) |

## 2. Weather scales

- Ordinary thunderstorm cell about 30 to 60 minutes; supercell hours; MCS several hours, sometimes over 12 [S] https://geo.libretexts.org/Bookshelves/Meteorology_and_Climate_Science/Practical_Meteorology_(Stull)/14:_Thunderstorm_Fundamentals/14.00:_Section_1-, https://www.faasafety.gov/files/events/SO/SO15/2024/SO15129441/FAA-H-8083-28-Chpt22.pdf
- Tropical cyclone core: Holland (1980) profile with peak wind, radius of maximum wind and shape factor B (1 to 2.5); one climatology gives mean radius 45 km and B 1.31. Willoughby and Rahn (2004) found it too broad between about 10 and 50 km [S] https://journals.ametsoc.org/view/journals/mwre/132/12/mwr2831.1.xml
- Mid-latitude lows about 1000 km across moving at 10 to 15 m/s; convective cells 5 to 20 km [M]. At about 10 km per body-map cell a low spans about 100 cells and a convective cell one or two [calc].
- Occurrence statistics: the WGEN family uses a two-state wet/dry Markov chain plus a gamma distribution for amounts, per month [S] https://rmets.onlinelibrary.wiley.com/doi/10.1002/joc.7175
- Advected textures that regenerate without smearing: Neyret 2003 [S] https://dl.acm.org/doi/10.5555/846276.846297

## 3. Wind detail

- **Log law and roughness.** Speed at height z scales with ln(z / z0). Davenport z0: sea 0.0002 m, smooth 0.005, open grass 0.03, low crops 0.1, high crops 0.25, scattered trees 0.5, forest or village 1.0, city 2 or more [S] https://atmos.uw.edu/~robwood/teaching/slides/29~chapter%209%20table%209_2.pdf, https://en.wikipedia.org/wiki/Roughness_length. From 10 m/s at 10 m, the 100 m speed is 12.1 m/s over sea, 14.0 over grass, 20 over forest (no displacement height) [calc]. Valid in the surface layer, of order 100 m; above it the wind turns with height (Ekman) [M].
- **IEC 61400-1 Kaimal model.** Scale parameter 0.7 z up to 60 m, 42 m above; integral scales 8.1, 2.7 and 0.66 times it for the along, across and vertical parts, with standard deviations 1, 0.8 and 0.5 times the along value; spectrum shape 4 fL/V over (1 + 6 fL/V)^(5/3). Normal turbulence model: along-wind standard deviation Iref (0.75 V + 5.6 m/s), the 90% quantile, with Iref 0.16, 0.14 and 0.12 for classes A, B and C [S] IEC 61400-1 ed. 3 copies and https://bladednextgen.dnv.com/documentation/theory/windAndTurbulence/TurbulenceModels/TheKaimalmodel.html (unreachable this session); IEA Wind Task 42 report https://iea-wind.org/wp-content/uploads/2023/06/Task-42-report-D37_RecommendationStandardsRegulatoryFrame-v3.pdf. At 10 m the along-wind scale is about 57 m; at 10 m/s, class B, about 1.8 m/s [calc].
- **Dryden vs von Karman** (MIL-HDBK-1797): Dryden falls off as frequency^-2, von Karman as ^-5/3; Dryden is a cheap stateful rational filter, von Karman closer to data [S] https://arxiv.org/abs/1908.00372

## 4. Precipitation type and lightning

- **Bourgouin (2000)** sums a positive (melting) and a negative (refreezing) area of the temperature profile in J/kg. Training notes say an elevated warm layer over 2 J/kg melts the flake fully; the freezing-rain line is NA below 46 + 0.66 PA. The 2021 revision uses wet-bulb temperature and returns probabilities [S] https://journals.ametsoc.org/view/journals/wefo/15/5/1520-0434_2000_015_0583_amtdpt_2_0_co_2.xml, https://journals.ametsoc.org/view/journals/wefo/36/2/WAF-D-20-0118.1.xml, https://meteor.geol.iastate.edu/~ckarsten/bufkit/ic6_lesson2_part2.pdf
- **Lightning per storm** (flashes per minute, H = cloud-top height in km), as restated by Luhar et al. 2021, ACP 21, 7053, https://doi.org/10.5194/acp-21-7053-2021 [V]:

| Fit | Land | Ocean |
| --- | --- | --- |
| Price and Rind 1992 | 3.44e-5 H^4.9 | 6.4e-4 H^1.73 (Luhar et al. recompute the coefficient as 5.94e-4) |
| Luhar et al. 2021 refit | 2.40e-5 H^5.09 | 2.0e-5 H^4.38 |
| Boccippio 2002 | 2.13e-5 H^5.09 | 4.09e-5 H^4.38 |

Luhar et al. call the Price and Rind ocean form unrealistic: it gives a global ocean mean of 0.33 flashes/s against 9.16 observed. They apply a minimum convective cloud thickness of 5 km in their own model. [calc] Price and Rind land: H 6 km 0.22/min, 10 km 2.7/min, 15 km about 20/min.

- **Showers by the hour** (2026-12-31): land has most rain at 15 to 18 h, from satellites, Kikuchi and Wang 2008 and Nesbitt and Zipser 2003 [S]; its swing is often over 50% of the mean, https://doi.org/10.1029/2005JD005763 [S]. The sea has most at 4 to 8 h, usually by less than 25% [S].
- **Rain for each flash to the ground:** some 1e8 kg over the central United States, 4e8 over tropical continents, 1e10 over the western Pacific, Petersen and Rutledge 1998, https://doi.org/10.1029/97JD02064 [S]. Ours: 2e8 over land, 1e10 over sea [A].
- **Air that the sun moves:** slope winds 1 to 5 m/s up by day, 1 to 4 m/s down by night, Zardi and Whiteman 2013, https://home.chpc.utah.edu/~whiteman/homepage/articles/ZardiWhiteman_2012.pdf [S]. Sea breeze about 7 m/s at its height in the tropics, 690 m deep, land breeze 180 m, Wexler 1946, https://journals.ametsoc.org/view/journals/bams/27/6/1520-0477-27_6_272.pdf [S]. Thermals: velocity scale 2.56 m/s for 1,401 m, after Allen 2006, https://ntrs.nasa.gov/citations/20060024599 [S].

## 5. Accumulated state options [A]

| Option | How | Cost | Gotcha |
| --- | --- | --- | --- |
| Windowed integral | wetness(t) = rain weighted by exp(-(t - τ)/τd) over the last N hours, sampled at 8 to 16 log-spaced past times | 8 to 16 weather evaluations | Approximate; cache per Surface Chunk, refresh every 5 to 10 minutes; overrides must be in the sampled rain |
| Snow depth | snowfall minus degree-day melt | same, over days | Melt clamps at zero, so no closed form; window back to the last bare ground, or cap depth by season |
| River level | delayed catchment rain | needs body-map flow accumulation | One level per river segment at the coarse map |
| Visual only | per-frame GPU accumulation | cheap | Differs per player and resets on stream-in; fine for puddles, wrong for traction |
| Replicated grid | Authority keeps 64 x 64 wetness and snow | about 8 KB per full update at 2 bytes per cell [calc] | Needs history, so it must tick through time warp and be saved |

## 6. Checked again, 2026-12-31

Before M4's weather core was built. Read as abstracts, open texts and search summaries only: IMILAST, Lodise et al. 2022 and Catto et al. 2012 were behind a wall, so their numbers here are [S].

- **Nothing newer replaces the closed form.** A search for planet-scale weather as a function of time found simulations only, such as Cyclogenesis (Amador Herrera et al., SIGGRAPH 2024) https://computationalsciences.org/publications/amador-herrera-2024-cyclogenesis.html [S]. The "moving analytic objects" row of its section 2 stands.
- **What the main note got wrong: fixed cells.** A low crosses some 4,000 km in its life [calc], so with cells that stand still a read has to look through dozens. Cells that travel with the steering wind, one constant rate for each ring of latitude, need only the neighbours, and the turn of a ring is exact at any age [A].
- **What it lacked: how the sum meets the Climate.** With one system a cell, placed evenly, the mean of the sum over time is the integral of one system over the area of a cell, exactly [A]. So rain is divided by it, and wind and warmth have it taken away.
- **A compressed clock is not needed** (open question 1): systems made smaller and shorter-lived by one share pass sooner while the wind stays real, which also avoids gotcha 11 [A].

| Measured on Earth | Value | Source |
| --- | --- | --- |
| Radius of a low half way through its life, to where pressure stops rising | 500 to 600 km; the deepest reach about 1,200 km | [S] Rudeva and Gulev 2007 https://journals.ametsoc.org/mwr/article/135/7/2568/67857/Climatology-of-Cyclone-Size-Characteristics-and |
| Life of a low | two days to over a week | [S] https://egusphere.copernicus.org/preprints/2024/egusphere-2024-1711/ |
| Share of rain at fronts | over 40% of all; up to 80 to 90% in the storm tracks over the sea | [S] Catto et al. 2012 https://agupubs.onlinelibrary.wiley.com/doi/full/10.1029/2012GL051736, restated in https://journals.ametsoc.org/view/journals/clim/37/4/JCLI-D-23-0293.1.xml |
| Rain ahead of a warm front, at a cold one | 200 to 300 km wide; 10 to 100 km | [S] https://clearatpl.com/blog/blog6-warm-fronts-vs-cold-fronts-atpl, https://www.eoas.ubc.ca/courses/atsc113/snow/met_concepts/05-met_concepts/05g-cold-fronts-relation-to-snow-sports/ |
| A cold front passes | wind veers from south-west to north-west at once, a quick fall of temperature | [S] the same |
| How often it rains at sea | 10.9% of the time; about 40% over the Southern Ocean, mostly drizzle | [S] Ellis et al. 2009 https://agupubs.onlinelibrary.wiley.com/doi/full/10.1029/2008GL036728 |
| How often it rains on land, 0.1 mm/h and more | 10.5% of the year in one regional model | [S] https://arxiv.org/pdf/2610.26145 |
| Waves in the trades | 7 to 9 m/s to the west, every 3 to 5 days, 2,000 to 6,000 km long | [S] https://headlines.ametsoc.org/2026/04/25/a-review-of-african-easterly-waves/ |
| Spread of the wind over all seas, 10 m | 6.7 m/s east and west, 5.6 m/s north and south, about the mean of the whole globe; most common speed 7 m/s; remembers itself for 1 to 2 days | [V] Monahan 2006 http://web.uvic.ca/~monahana/wind_speed_pdf_I.pdf |
| Mean wind at 10 m | 3.3 m/s at land stations, 6.6 at buoys. Stations among crops and trees (0.25 to 0.5 m) make that 3.9 to 4.3 over open grass, by the log law [calc] | [S] Archer & Jacobson 2005, doi:10.1029/2004JD005462 |

The speed of lows, 10 to 15 m/s, is still [M].

**Near the ground,** for B10c, from search summaries [S]: the spread along the wind is 1 / ln(z / z0) of it, across 0.75 and upwards 0.5 times that (https://www.dlubal.com/en/downloads-and-information/documents/online-manuals/cfd-analysis-application/005801); a gust of 3 s over open land is about 1.5 times the hour's mean (Simiu, *Wind Effects on Structures*); a crest speeds the wind up by about twice height over half-length for a ridge and 1.6 times for a round hill, far less where it is steep (https://ebrary.net/206583/engineering/modification_wind_flow_topography, https://windeng.t.u-tokyo.ac.jp/ishihara/paper/2020-6.pdf). What a slope blocks and a hollow shelters is judgement [A].

## 7. Not verified in the main note

BotW and Valheim mechanics come only from fan wikis and a fan datamine. Horizon and NMS facts are from search summaries. Nothing technical was found on Death Stranding or Elite Dangerous. Fog and dust thresholds, low sizes and the Taylor validity condition are from memory. The 2 J/kg Bourgouin value is from training notes.
