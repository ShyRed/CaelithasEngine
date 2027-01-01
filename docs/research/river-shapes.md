# River shapes: how rivers wind, how wide, deep and steep they are

Researched 2026-12-26 for the River Network (W5d, [plan](../plans/worlds-slices-later.md#rivers-and-lakes)). It holds that slice's Reference Set. Older, second-hand numbers are in [erosion-and-hydrology.md](erosion-and-hydrology.md).

Tags: [E] measured here on the dataset below, [S] read in the source, [B] quoted by others or found by a search, original not read, [C] worked out from these, [A] our judgement.

## Findings

- **Rivers of 90 to 150 m wind 1.44 times over 10 km, those over 1 km only 1.04 times** (middle values) [E]. Width decides more than slope does.
- **One stretch differs a lot from the next, and still resembles its neighbours.** For one width and slope, the way a river goes beyond the straight line is under a third of the middle value on a tenth of all stretches, and over three times that on another tenth [E]. Over 50 km the spread is hardly smaller than over 10 km [E]. A river therefore has straight and winding parts tens of kilometres long.
- **A bend is some 12 widths long,** both halves together: 11.7 for clear bends of rivers of 150 to 300 m, 13.6 below that [E]. Leopold and Wolman's 11 fits. In rivers over 600 m bends are shorter in widths, and few.
- **`7.2 · √Q` metres is a good middle for the width** from 1,000 m³/s up, where the dataset has 7.2 to 8.2 [E]. Single rivers lie from under a third to three times that.
- **The published depth formula makes large rivers too shallow.** We use an exponent of 0.4 instead of 0.30 ([below](#depth)).

## Data

[Frasson and others 2019](https://doi.org/10.5281/zenodo.2582500), *Global database of river width, slope, catchment area, meander wavelength, sinuosity, and discharge*, CC BY 4.0, with their paper in [Geophysical Research Letters](https://doi.org/10.1029/2019GL082027), which refused us, so only the dataset and its page were read. Centre lines from Landsat between 60° N and 56° S, one record for each half bend, from one crossing of the river's mean line to the next; "wavelength" is twice that distance [E]. Only numbers worked out from it are in this repository.

**Method.** Rivers (`lakeFlag` 0) of 90 m and more: 591,376 half bends. For winding over a distance, lines that join in one segment were put together, their points smoothed over five (they follow 30 m pixels), and the way was measured from a start to the first point 10 or 50 km away in a straight line, every 10 or 50 km of river: 46,736 and 4,713 stretches. Width, slope and discharge of a stretch are the middle values of its half bends. A stretch counts if at least 80% of its half bends are rivers of 90 m and more.

**Weak points.** Nothing under 90 m. Where a river splits into arms, one arm is followed. Slopes come from heights that are good to some metres, and from a stretch longer than a bend. Discharge is modelled, not measured. Below 1,000 m³/s the limit of 90 m leaves only rivers that are wide for their water, so their widths over `√Q` say nothing.

## Winding

Length of the river over the straight distance [E]:

| Width | Over 10 km: 10 / 25 / **50** / 75 / 90% under | Over 50 km |
| --- | --- | --- |
| 90 to 150 m | 1.12 / 1.22 / **1.44** / 1.80 / 2.18 | 1.24 / 1.36 / **1.63** / 1.95 / 2.28 |
| 150 to 300 m | 1.08 / 1.14 / **1.29** / 1.58 / 1.99 | 1.18 / 1.27 / **1.44** / 1.71 / 2.05 |
| 300 to 600 m | 1.04 / 1.07 / **1.15** / 1.34 / 1.68 | 1.10 / 1.16 / **1.27** / 1.47 / 1.78 |
| 600 to 1,000 m | 1.02 / 1.04 / **1.08** / 1.18 / 1.42 | 1.08 / 1.11 / **1.21** / 1.38 / 1.64 |
| Over 1,000 m | 1.01 / 1.02 / **1.04** / 1.08 / 1.18 | 1.04 / 1.06 / **1.10** / 1.18 / 1.30 |

Rivers of 90 to 300 m by slope, over 10 km [E]:

| Slope | 10 / 25 / **50** / 75 / 90% under |
| --- | --- |
| Up to 10 cm/km | 1.10 / 1.22 / **1.51** / 1.91 / 2.33 |
| 10 to 50 | 1.09 / 1.18 / **1.36** / 1.68 / 2.05 |
| 50 to 200 | 1.08 / 1.13 / **1.24** / 1.43 / 1.70 |
| Over 200 | 1.07 / 1.11 / **1.18** / 1.34 / 1.62 |

## Bends

Wavelength over width [E]:

| Width | All half bends, 10 / **50** / 90% under | Those that wind 1.2 times and more | Their share of the length |
| --- | --- | --- | --- |
| 90 to 150 m | 5.0 / **11.8** / 25.4 | 6.5 / **13.6** / 27.8 | 43% |
| 150 to 300 m | 2.9 / **7.5** / 17.8 | 5.4 / **11.7** / 22.7 | 34% |
| 300 to 600 m | 1.7 / **4.1** / 11.5 | 3.4 / **9.2** / 17.7 | 21% |
| 600 to 1,000 m | 1.1 / **2.6** / 7.6 | 2.0 / **6.7** / 14.5 | 13% |
| Over 1,000 m | 0.4 / **1.6** / 5.2 | 0.9 / **3.3** / 10.2 | 5% |

Nearly straight half bends are mostly wobbles of the line and not bends, so the middle column is the one to build from. Clear bends reach 0.21 of their wavelength to the side (10 to 90%: 0.15 to 0.39), or 2.9 widths (1.3 to 6.0) [E].

## Slope

In cm per km, 10 / **50** / 90% under [E]: 100 to 300 m³/s 4.8 / **26** / 97; 300 to 1,000 3.4 / **17** / 76; 1,000 to 3,000 1.9 / **14** / 70; 3,000 to 10,000 1.7 / **8** / 27; over 10,000 1.7 / **6** / 18.

## Width

Width over `√Q`, in metres and m³/s, 10 / **50** / 90% under [E]: 1,000 to 3,000 m³/s 3.2 / **8.2** / 21; 3,000 to 10,000 2.0 / **7.8** / 21; over 10,000 2.1 / **7.2** / 21. The 7.2 and the root are Moody and Troutman's 2002 [B].

## Width along a river

**A river's width changes by a fifth of its mean over 30 km, whatever its size** [E]. From the same dataset, stretches of 30 km with six half bends and more, at least 90% of them rivers, each half bend's mean width taken every 500 m. How far the width strays from its mean, as a standard deviation over that mean:

| Width | Stretches | 10 / 25 / **50** / 75 / 90% under |
| --- | --- | --- |
| 90 to 150 m | 7,206 | 0.10 / 0.14 / **0.20** / 0.30 / 0.44 |
| 150 to 300 m | 5,290 | 0.10 / 0.13 / **0.20** / 0.30 / 0.47 |
| 300 to 600 m | 2,635 | 0.11 / 0.15 / **0.20** / 0.29 / 0.43 |
| 600 to 1,000 m | 956 | 0.12 / 0.15 / **0.20** / 0.28 / 0.42 |
| Over 1,000 m | 743 | 0.11 / 0.14 / **0.20** / 0.28 / 0.38 |

A half bend's mean hides what is shorter, and one arm is followed where a river splits.

**The Paraná, from two photographs from orbit** [E], every 100 m along the river, its water told by colour. The scale of the first is the file page's 29 km, of the second two towns' places, good to some 7%.

| | Near Goya, main arm | Its second arm | At Rosario |
| --- | --- | --- | --- |
| Way | 32 km | 35 km | 100 km |
| Width of the main arm, 10 / **50** / 90% | 880 / **1,770** / 2,450 m | 280 / **420** / 690 | 830 / **1,310** / 2,480 |
| Its spread | 0.42 | 0.46 | 0.46 |
| The same from means over 3 km | 0.30 | 0.27 | 0.32 |
| Islands on 10 km | 4.7 | 1.7 | 1.9 |
| Length to width of an island, 25 / **50** / 75% | 2.3 / **2.6** / 3.7 | 1.8 / **2.1** / 3.5 | 1.7 / **2.4** / 3.5 |
| More than one arm | on 81% of the way | 36% | 51% |
| Winding over 10 km | 1.04 | 1.07 | 1.03 |

**Where it has one arm alone,** nine stretches of 3 to 15 km: the width's spread is 0.13 to 0.51, 0.20 in the middle, and each bank strays by 0.04 to 0.11 widths from its own line smoothed over two. Bars could not be told from the sun's glint.

## When a river splits

Read for the side arms of large rivers, 2026-12-31.

- **Stream power against grain** [S]: `ω = ρ g √Q S / ε` W/m², with `ε` 4.7 for sand and 3.0 for gravel, against the median grain `D` in metres. From `90 · D^0.42` on a river has bars, from `285 ·` chutes and some arms, from `900 ·` it is braided. Kleinhans and van den Berg 2011 [B], as given and tested in [Candel and others 2021](https://edepot.wur.nl/532990), equations 6 to 8. They are lower limits; as plain dividing lines they put 76% of moderately and 91% of highly braided rivers right.
- **The Paraná fits** [C]: 17,000 m³/s, some 5 cm/km and 0.3 mm of sand [B] give 13.6 W/m², between 9.4 and 29.8: chutes and some arms, as on the photographs.
- **The largest rivers split nearly always:** above a mean of some 17,000 m³/s all but the lower Mississippi, [Latrubesse 2008](https://doi.org/10.1016/j.geomorph.2008.05.035) [B].
- **An arm is some `65 · Q^0.48` metres long,** whatever the slope, [Ragno and others 2022](https://doi.org/10.1029/2022GL099928) [B]: 9 widths with ours [C].
- **Islands shaped by water are 3 to 4 times as long as wide,** 1.2 to 8 over all [B]. The Paraná's have 1.7 to 3.7 [E].
- **Not used:** Crosato and Mosselman 2009 on how many bars lie side by side. In the same test it put 17% of rivers right [S].

## Depth

**The original could not be read:** [Moody and Troutman 2002](https://doi.org/10.1002/esp.403), *Characterization of the spatial variability of channel morphology*, is closed at the publisher, and the copy at the USGS refused us. Later papers quote it alike: `0.27 · Q^(0.30 ± 0.01)` metres for the mean discharge `Q`, for example [Bartos and Kerkez 2018](https://arxiv.org/abs/1809.03838), equation 12 [S], and Andreadis and others 2013 [B]. The 0.39 that also goes round has no source we found.

**It doesn't fit the width beside it.** Discharge is width times depth times speed, so the two formulas together say how fast the water runs [C]:

| Discharge | Width | Depth, speed with 0.30 | Depth, speed with 0.40 |
| --- | --- | --- | --- |
| 2 m³/s | 10 m | 0.33 m, 0.6 m/s | 0.36 m, 0.6 m/s |
| 200 | 102 m | 1.3 m, 1.5 m/s | 2.2 m, 0.9 m/s |
| 2,000 | 322 m | 2.6 m, 2.4 m/s | 5.6 m, 1.1 m/s |
| 20,000 | 1,020 m | 5.3 m, 3.7 m/s | 14 m, 1.4 m/s |
| 172,000 | 2,990 m | 10 m, 5.7 m/s | 34 m, 1.7 m/s |

The last row is the Amazon at Óbidos: it is typically 40 to 50 m deep there, in a narrows 2.3 km wide [B], which gives about 1.7 m/s [C]. Leopold and Maddock 1953 found exponents of 0.5 for width, 0.4 for depth and 0.1 for speed downstream, which add up to one as they must [B].

**So we take `0.27 · Q^0.4` metres** [A]: the coefficient of the one, the exponent of the other. For rivers of 10 m the two differ by 3 cm.

## Photographs

In the reference library under `worlds/rivers/`, one folder a source. Licences read on each file's page on 2026-12-26.

| Photograph | Author, licence | Shows |
| --- | --- | --- |
| [Red River, Arkansas](https://commons.wikimedia.org/wiki/File:RedRiverMeandersArkansas1.jpg) | USDA/FSA, public domain | Straight from above: one loop nearly closed, cut-off loops, bars inside the bends |
| [Red Rock River, Montana](https://commons.wikimedia.org/wiki/File:RedRockRiverMontana.jpg) | USDA/NRCS, public domain | Straight from above, with a scale: a small river in tight, uneven loops inside a green belt |
| [Rio Negro, Argentina](https://commons.wikimedia.org/wiki/File:Rio_Negro_meanders.JPG) | NASA, public domain | From orbit: many old courses beside the one of today |
| [Boteti River, Botswana](https://commons.wikimedia.org/wiki/File:Boteti_River,_Botswana.jpg) | Jesse Allen and Robert Simmon, NASA, public domain | From orbit: even bends in rows, then a straight stretch, then bends again |
| [Snake River](https://commons.wikimedia.org/wiki/File:Snake_River_(GeoDIL_number_-_2757).jpg) | Dexter Perkins, CC0 | From the air: many arms |
| [Colorado River, Texas](https://commons.wikimedia.org/wiki/File:Colorado_River_Texas_Nada.jpg) | Jstuby, CC0 | From the air: wide bends with bars |
| [Paraná near Goya](https://commons.wikimedia.org/wiki/File:Paran%C3%A1_River_Floodplain,_Northern_Argentina.jpg) | NASA, ISS Expedition 27, public domain | From orbit: a river up to 3 km wide, its islands, side arms and flood plain |
| [Paraná at Rosario](https://commons.wikimedia.org/wiki/File:ISD_highres_ISS001_ISS001-390-4.JPG) | NASA, ISS Expedition 1, public domain | From orbit: one firm bank, wetland and arms on the other side |
| [Slough Creek, Yellowstone](https://commons.wikimedia.org/wiki/File:SloughCreek.jpg) | Jim Peaco, US National Park Service, public domain | From the air: a small river winding over the whole floor of its valley |

**What they say beyond the numbers** [A]: bends come in rows of like size; they lean and close into loops, so a river can run back on itself; between rows it runs nearly straight; no two bends are equal.

**Bare ground beside small rivers,** read by eye at full size [A]: at Slough Creek gravel lies inside the bends, 0.5 to 1 times as wide as the water at its widest, none outside them and hardly any beside straight stretches. At Red Rock River grass goes to the water nearly everywhere, with a pale rim of about a tenth of its width.

## Targets for W5d

On rivers with Earth's settings, measured as the dataset was:

| | Target [A] |
| --- | --- |
| Winding over 10 km, by class of width from 90 m | The middle within 0.1 of Earth's; the outer tenths within 0.1 below and 0.3 above |
| The same over 50 km | The middle within 0.15 |
| Winding on slopes over 2 m a km | The middle under 1.3 |
| Bends of rivers of 90 to 300 m | Wavelength 10 to 14 widths in the middle |
| Width, depth | The two formulas |
| Rivers under 90 m | No data: they wind as those of 90 to 150 m on the same slope |
