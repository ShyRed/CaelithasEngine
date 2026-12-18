# Planetary climate: detail tables and sources

Companion to [planet-climate.md](planet-climate.md). Legend as there: [V] read at the source, [S] secondary source, search summary or abstract only, [M] memory or unverified, [calc] computed here, [A] our analysis.

## 1. Circulation regimes in idealised models

| Regime | Behaviour | Source | Tag |
| --- | --- | --- | --- |
| Axisymmetric Hadley edge | Held and Hou: edge latitude about sqrt((5/3) g H Δ / (Ω² a²)) in the small-angle limit, with Δ the fractional radiative-equilibrium contrast. Scales as 1/Ω | Held and Hou 1980, J. Atmos. Sci. 37, 515-533, https://doi.org/10.1175/1520-0469(1980)037<0515:NASCIA>2.0.CO;2; restated on https://en.wikipedia.org/wiki/Hadley_cell | [S] |
| Eddy-limited Hadley edge | Held (2000): the cell ends where its shear becomes baroclinically unstable; edge scales as (g H Δ / (Ω² a²))^(1/4), so about Ω^(-1/2). Matches idealised dry simulations (Walker and Schneider 2006) better than the axisymmetric law | Frierson, Lu and Chen 2007, GRL, https://doi.org/10.1029/2007GL031115 (summary); Walker and Schneider 2006, J. Atmos. Sci. 63, 3333-3350, https://doi.org/10.1175/JAS3821.1 | [S] |
| Kaspi and Showman 2015 | Hadley width falls with rotation; Fig. 6a plots it with an Ω^-1 line "as a reference", no fitted exponent. Rotation range 1/24 to 12 times Earth's in Fig. 6 | ApJ 804, 60, https://doi.org/10.1088/0004-637X/804/1/60; text at https://ar5iv.labs.arxiv.org/html/1407.6349 | [V] |
| Global cell | Aquaplanet: Hadley cell nearly reaches the poles at 1/8 of Earth's rotation, and is global at or below it; one cell spans both hemispheres at 1/16 and 1/32 | Gnanaraj, Bao and Schmidt 2025, Weather Clim. Dynam. 6, 489-503, https://doi.org/10.5194/wcd-6-489-2025 | [V] |
| Pole-equator contrast | Nearly flat with rotation below Earth's rate and rising steeply above it: a kink at Earth's rotation, set by eddy transport | Kaspi and Showman 2015, as above | [V] |
| Jets | The number of jets grows with rotation rate; no counts per rotation rate given in the part read | same | [V] |
| Superrotation | Venus and Titan show about 100 m/s equatorial winds aloft; GCMs still under-reproduce it | Read and Lebonnois 2018, Annu. Rev. Earth Planet. Sci. 46, 175, https://web.lmd.jussieu.fr/~sllmd/pub/REF/2018AREPS..46..175R.pdf | [S] |
| Tidally locked aquaplanet | Night-side surface temperature does not fall below about 240 K at either 1-day or 1-year rotation; slow case has weak horizontal temperature gradients, fast case mostly zonal winds | Merlis and Schneider 2010, JAMES 2, 13, https://arxiv.org/abs/1001.5117 | [V, abstract] |
| Tidally locked states | "Eyeball Earth" (open water pool centred on the substellar point, rest frozen) and a nearly airless "Super-Europa" are the two most habitable states found for one hypothetical planet | Pierrehumbert 2011, ApJL 726, L8, https://doi.org/10.1088/2041-8205/726/1/L8 | [S, abstract] |
| High obliquity and eccentricity | 1D EBMs agree with a GCM on circular orbits and differ significantly on eccentric ones; high seasonal variability keeps ice-free areas much farther from the star | Linsenmeier, Pascale and Lucarini 2015, https://arxiv.org/abs/1401.5323 | [V, abstract] |
| Obliquity crossover | Annual-mean insolation is nearly flat at about 54 degrees obliquity and larger at the poles above it (Ward 1974) | Ferreira et al. 2014, Icarus, https://www.sciencedirect.com/science/article/abs/pii/S0019103514004771 | [S] |

## 2. Energy-balance constants

| Item | Value | Source | Tag |
| --- | --- | --- | --- |
| Linear outgoing longwave | A + B T, A = 203.3 W/m², B = 2.09 W/m²/°C, T in °C; fitted to northern-hemisphere data by North and Coakley 1979 | quoted in North, Cahalan and Coakley 1981, Rev. Geophys. 19, 91-121, https://doi.org/10.1029/RG019i001p00091 (PDF https://eisenman.ucsd.edu/courses/2024-sioc224/files/north-1981.pdf, scanned, read through search snippets) | [S] |
| Diffusion coefficient | D = 0.649 W/m²/°C, in the form where the operator acts on x = sin(latitude); D/B is about 0.31 | same, symbol list | [S] |
| Ice edge | Ice where the annual-mean temperature is below -10 °C | same | [S] |
| Ice-albedo bistability | Warm and frozen states can both be stable for the same forcing | Roe and Baker 2010, J. Climate 23, https://journals.ametsoc.org/view/journals/clim/23/17/2010jcli3545.1.xml | [S] |

## 3. Tools and how they model rain

| Tool | Method | Failure mode | Tag |
| --- | --- | --- | --- |
| Red Blob Games planet generator | Random moisture per plate, no wind | Wet and dry zones follow no physical pattern; the author lists poles not cooling as unfinished | [V] https://www.redblobgames.com/x/1843-planet-generation/ |
| WorldEngine | Holdridge-style lookup on temperature and humidity; temperature is gamma-curved onto humidity because independent humidity floods the globe | Wrong humidity statistics unless coupled to temperature | [S] https://worldengine.readthedocs.io/en/latest/biomes.html |
| Azgaar Fantasy Map Generator | Latitude sets temperature and wind; moisture carried by wind; biome matrix of 5 moisture rows by temperature columns | Per-cell wind from latitude only; propagation code not read | [S] https://github.com/Azgaar/Fantasy-Map-Generator/wiki/Quick-Start-Tutorial |
| living-world-engine derivative | Latitude and lapse temperature, wind-carried moisture picked up over sea, rain shadow, Whittaker table | As above | [S] https://github.com/BriScanlon/living-world-engine/pull/50 |

## 4. Biome systems

| System | Inputs | Notes | Tag |
| --- | --- | --- | --- |
| Whittaker (1975) | Mean annual temperature, annual precipitation | One 2D diagram | [S] https://en.wikipedia.org/wiki/Holdridge_life_zones |
| Holdridge | Biotemperature (below freezing counts as 0), precipitation, PET ratio = biotemperature x 58.93 / precipitation; 38 or 39 zones by source | Explicit water stress | [S] same |
| Koeppen-Geiger (Beck et al. 2018) | Monthly temperature and precipitation; 5 main classes, 30 types; 1 km maps, 80.0% accuracy against 22,078 stations; CC BY 4.0 | Thresholds on coldest month (18 °C, 0 °C), warmest month (10 °C), seasonal rain split, aridity | [V by the author; PMC blocked the re-check] https://pmc.ncbi.nlm.nih.gov/articles/PMC6207062/ |

## 5. Other sources

- Daily-mean insolation and the distance factor: https://en.wikipedia.org/wiki/Solar_irradiance (cites Berger 1978, J. Atmos. Sci. 35, 2362-2367, https://doi.org/10.1175/1520-0469(1978)035<2362:LTVODI>2.0.CO;2) [S]; https://climlab.readthedocs.io/en/latest/api/climlab.solar.insolation.html [V by the author].
- Titan: lakes and seas cover about 1.1% of the surface, 12% of 50-90°N but 0.3% of the same area in the south: Hayes 2016, Annu. Rev. Earth Planet. Sci., https://sseh.uchicago.edu/doc/Hayes_2016.pdf [S]. Southern summer at perihelion as a cause of the asymmetry: Aharonson et al. 2009, Nature Geoscience 2, 851-854, https://www.giss.nasa.gov/pubs/abs/ah01000b.html [S]. Dunes near the equator and seasons of more than seven years: https://science.nasa.gov/saturn/moons/titan/facts/ [V].
- Earth zonal means: annual-mean surface temperature peaks near 27 °C just north of the equator and is below 0 °C poleward of about 60 degrees (Marshall and Plumb, ch. 5, http://weatherclimatelab.mit.edu/wp-content/uploads/2017/07/chap5.pdf, certificate expired, via search) [S]; pre-industrial equator-to-pole contrast about 59 °C (https://www.nature.com/articles/s41467-025-66811-8) [S]; Antarctica much colder than the Arctic (Feulner et al., J. Climate) [S].
- Lapse rate: https://en.wikipedia.org/wiki/Lapse_rate [S]. Mars greenhouse and day-night swing: http://www.eecs.northwestern.edu/~pred/TNP/nineplanets/mars.html [S].
- Habitable-zone flux limits: Kopparapu et al. 2013, https://iopscience.iop.org/article/10.1088/0004-637X/770/1/82 [S].
