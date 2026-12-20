# Cumulus Reference Set

N10a's Reference Set for [nature-cumulus.md](nature-cumulus.md): fair-weather cumulus photographs, measured numbers and targets ([README](README.md#reference-sets)).

N10a's photographs are in the reference library under `scenes/cumulus/`, outside the repository. Each is CC0 or public domain as its own file page states. No photograph is committed. Caveat: Commons holds no CC0 fair-weather cumulus photograph with a confirmed 10-30° sun. These are mostly late-morning to afternoon light; the warm-tinted ones (`warm-light-haze`, `scattered-humilis`) come closest to low sun. Oktas in the table are the gatherer's visual estimates from the photograph.

## Photographs

| Subject | Shows | Source | Author | Licence |
| --- | --- | --- | --- | --- |
| cumulus_meadow-broken-cover_Lendskaip.jpg | Eye-height pasture with a lone tree; broken cumulus humilis/mediocris cover of about 4-5 oktas, bases flat and grey-blue, cloud cells shrink and merge toward the horizon | https://commons.wikimedia.org/wiki/File:Bemmel,_Breedlersestraat.jpg | Lendskaip | CC0 |
| cumulus_scattered-prairie_unknown.jpg | Prairie to a hazy horizon, 3-4 oktas of mediocris and humilis with bright tops and flat grey bases; clouds lower and flatter near the horizon, sky whitening with haze there | https://commons.wikimedia.org/wiki/File:Alberta_clouds_044.jpg | unknown | Public domain |
| cumulus_scattered-humilis_Bambizoe.jpg | About 2-3 oktas of small humilis and mediocris over a green meadow, warm-tinted tops and grey-blue bases, blue sky between, distant ridge at the horizon | https://commons.wikimedia.org/wiki/File:Neubauernweg_Heidenau_Gro%C3%9Fsedlitz_(27597343837).jpg | Bambizoe from Dresden, Germany | CC0 |
| cumulus_warm-light-haze_Bambizoe.jpg | Wheat field to a hazy ridge, 3 oktas of cumulus lit warm from the side, bases blue-grey, horizon sky pale and hazy | https://commons.wikimedia.org/wiki/File:Neubauernweg_Heidenau_Gro%C3%9Fsedlitz_(42467882931).jpg | Bambizoe from Dresden, Germany | CC0 |
| cumulus_broad-field_ReinhardKasulke.jpg | Open farmland, 5-6 oktas of mediocris with sunlit white tops and grey shaded sides, clouds flatten and pack toward the horizon | https://commons.wikimedia.org/wiki/File:Brandenburg_Uckermark_Landschaft_HimmelUndErde.jpeg | Reinhard Kasulke | Public domain |
| cumulus_sun-side_Bambizoe.jpg | Sun to the side: cumulus with bright rims and shaded, darker grey-pink bases above a low meadow horizon, 2 oktas, deep blue sky | https://commons.wikimedia.org/wiki/File:Kastanienallee_Heidenau_Gro%C3%9Fsedlitz_(41564669045).jpg | Bambizoe from Dresden, Germany | CC0 |
| cumulus_meadow-bright_Bambizoe.jpg | Meadow in the foreground, bright cumulus humilis and mediocris backlit with grey-blue bases, hazy tree line, cloud cover about 4 oktas | https://commons.wikimedia.org/wiki/File:Kastanienallee_Heidenau_Gro%C3%9Fsedlitz_(40658301090).jpg | Bambizoe from Dresden, Germany | CC0 |
| cumulus_plateau-flat-bases_Vassil.jpg | Cumulus over a plateau, 3-4 oktas, very flat bases at one level, sunlit white tops with shaded grey undersides, smaller clouds toward the hill horizon | https://commons.wikimedia.org/wiki/File:Causse_Mejean_Nuages_24_04_2014.jpg | Vassil | CC0 |

## Measured numbers

Tags: [V] read at the source, [S] secondary or snippet only, [M] memory, unverified, [calc] derived here.

| Statistic | cumulus | Generated today |
| --- | --- | --- |
| Cloud base height rule | z_LCL = 0.125 km per °C of (T − Td) [V] https://eoas.ubc.ca/courses/atsc113/flying/met_concepts/01-met_concepts/01d-ceilings/zlcl.html (Espy 1836 rule, 126 m/°C in Bowditch [S] https://www.vos.noaa.gov/MWL/apr_07/pmodesk.shtml) | n/a |
| Morning vs afternoon base | Early morning spread 4-8 °C gives 500-1,000 m; afternoon spread 10-15 °C gives 1,250-1,900 [calc from the rule; the spreads are [M]] | Base 1,200 m (`CloudRecipe.Base`), a late-morning base |
| Observed base, mid-latitude continental summer | About 1.2-1.5 km on five ARM SGP shallow-cumulus days [V] https://www.mdpi.com/2073-4433/9/7/258 (Kleiss et al. 2018, Table 1) | 1,200 m: the low end of the observed range |
| Depth, humilis vs mediocris | Humilis: tops at nearly the same level, wider than tall [V WMO https://cloudatlas.wmo.int/en/cumulus-humilis.html]; about 100-500 m deep [M]. Mediocris: "variable vertical development", ragged tops [V https://cloudatlas.wmo.int/en/cumulus-mediocris.html]; about 0.5-1.5 km [M]. WMO gives no depth figure | The type grows clouds to 0.3 to 1 of the 1.8 km layer: about 540 m to 1 km at the sample's Type 0.3 [calc] |
| Updraft | Humilis about 2-5 m/s; mediocris above 5 m/s [V] same two WMO pages | n/a |
| Horizontal size | Size distribution spans 0.01-10 km, smallest clouds most numerous [V] https://www.mdpi.com/2073-4433/9/7/258. Effective diameter about equal to the LCL height [S] https://www.romps.berkeley.edu/papers/pubdata/2020/climatology/20climatology.pdf (snippet only, page timed out) | Weather patches about 1.6 km, carved to cells of a few hundred metres to 2 km by the shape [calc] |
| Cloud fraction, fair-weather day | 0.04-0.33 on five SGP case days, about 0.5-2.6 oktas [V] https://www.mdpi.com/2073-4433/9/7/258; reporting classes FEW 1-2, SCT 3-4, BKN 5-7, OVC 8 oktas [S] https://training.weather.gov/nwstc/aviation/TAF/lesson3/clouds.html | Sample Coverage 0.3, 0.28 seen from below (Gpu coverage test): about 2.3 oktas |
| Optical thickness | 5-10 most frequent, long tail upward [S] https://acp.copernicus.org/preprints/acp-2020-754/acp-2020-754-manuscript-version5.pdf (snippet only) | Extinction 0.02 at full density: about 10 through 500 m of core [calc] |
| Liquid water | LWP commonly under 100 g/m²; LWC 50-80 % of adiabatic [S] https://ntrs.nasa.gov/api/citations/20140011365/downloads/20140011365.pdf (snippet only) | Not modelled: extinction stands for it |
| Albedo | Two-stream, conservative scattering, g = 0.85: tau 5 about 0.27, tau 10 about 0.43, tau 50 about 0.79 [calc] | Not computed: the octaves approximate the multiple scattering (Meadow sheet) |
| Colour | Sunlit parts "mostly brilliant white", base "relatively dark and nearly horizontal" [V] https://cloudatlas.wmo.int/en/cumulus-cu.html; mediocris base "a little darker than the base of Cumulus humilis" [V] https://cloudatlas.wmo.int/en/cumulus-mediocris.html. RGB values: none measured; take them from the photographs | Sunlit faces near white, bases grey-blue from the sky light (Meadow and Edge sheets) |

## Targets

| Target | Subject | Value | Tolerance | Checked by |
| --- | --- | --- | --- | --- |
| Cloud base height | cumulus | Recipe default 1,200 m, the low end of the observed 1.2-1.5 km | ±250 m | `CloudRecipe.FairWeather`, Meadow sheet |
| Base flatness | cumulus | All clouds of one field share one base altitude (flat, horizontal) | ±5 % of cloud depth | by construction: one base altitude per layer (`clouds.slang`) |
| Depth, humilis / mediocris | cumulus | 300 m / 1,000 m | ±50 % (the source numbers are [M]) | Meadow and Edge sheets (no Preview adapter: the volumes are a GPU bake) |
| Horizontal size | cumulus | Median width about 1x base height, smallest clouds most numerous (power-law-like) | factor 2 | Meadow sheet |
| Coverage, fair-weather | cumulus | 2-4 oktas (0.25-0.5) on the default day; range 1-5 oktas | ±0.5 okta | `Gpu` coverage test (`AtmosphereTests`): within 0.1 of the Recipe, seen from below |
| Optical thickness | cumulus | 5-10 typical, up to about 50 in the cores | factor 2 | `CloudRecipe.Extinction` |
| Base vs top colour | cumulus | Tops near white; bases visibly darker grey-blue, mediocris darker than humilis | luminance ratio base/top 0.4-0.7 (to be measured on the photographs) | Meadow sheet against the photographs |
| Aerial perspective | cumulus | Clouds flatten and thin toward the horizon and the sky whitens with haze, as in the prairie, broad-field and warm-light-haze photographs | by eye | Meadow sheet |
