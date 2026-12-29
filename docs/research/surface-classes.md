# Surface Classes: what covers the ground where

For W7a: which rows the default Surface Class table has, where their borders come from, and how Earth and our own bodies come out. The design is in [body-surface-classes.md](../design/body-surface-classes.md). Tags: [V] seen in the source, [S] seen in a summary or search result only, [M] measured on our bodies, [calc] computed here, [A] our choice.

## 1. The borders and their sources

| Row | Border | Source |
| --- | --- | --- |
| Wetness, for all dry rows | Rain over 20 mm × (mean in °C + 7): Köppen's border of dry climates, in the form for rain without a season | [V] [Peel et al. 2007](https://hess.copernicus.org/articles/11/1633/2007/hess-11-1633-2007.pdf), Table 1. Our Climate gives rain a year, not by month |
| Desert | Wetness under 0.5; hot from a mean of 18 °C | [V] same: BW against BS, h against k |
| Tundra, polar desert | Warmest time under 10 °C; under 3 °C [A] | [V] same, class E. BIOME1's polar desert is what no plant type takes [V] |
| Tropical rows | Coldest time over 15.5 °C | [V] Prentice et al. 1992 (BIOME1), reprinted by [Szelepcsényi et al. 2022](https://ojs.mtak.hu/index.php/hungeobull/article/download/7650/6818/), Table 1. Köppen has 18 °C |
| Savanna, seasonal forest, rain forest | Wetness to 2; to 2.8; over | [calc] from Whittaker's drawing: rain forest from 2.4 m a year at 20 °C to 2.6 m at 25 °C would be 4. Lower here [A]: with that border Singapore (3.0) and Manaus (3.4) are no rain forest |
| Boreal forest | Mean under 3.5 °C | [V] Whittaker's diagram as [plotbiomes](https://github.com/valentinitnelav/plotbiomes) redraws Ricklefs (2008): −7 to 4 °C. Read off the drawing, ±0.5 °C |
| Steppe | Wetness to 1.3 | [calc] same diagram: grass ends in woodland at 32 cm at 5 °C and 48 cm at 15 °C, which is 1.3 to 1.1. Köppen has 1 |
| Woodland | Wetness to 1.7 | [A]. The diagram has forest only from 63 cm at 5 °C and 93 cm at 10 °C, which would be 2.6, and then most of Europe's lowland is no forest land |
| Temperate rain forest | Rain over 1.8 m | [V] same diagram: 1.9 m at 5 °C, 2.1 m at 10 °C |
| Ice | The year's rain and snow is more than melts: 645 + 296 T + 9 T² mm, T the mean of three summer months in °C | [V] [Ohmura et al. 1992](https://www.cambridge.org/core/journals/journal-of-glaciology/article/climate-at-the-equilibrium-line-of-glaciers/8DCF1C24E32A6781CC365853535CD16F), 70 glaciers, ±200 mm |
| Ice in the cold | Besides, up to 50 mm go straight into the air, falling to none at a summer of −20 °C | [A], so that the coldest places are ice with very little snow, as inland Antarctica is, and not polar desert |
| Lava, old lava | Growing volcanoes everywhere; younger ones only where wetness is under 0.5 | [V] Hawaii's dry side: the youngest flows are 94 to 96% bare, and plants cover at most 69% even of Pleistocene ones ([study](https://www.osti.gov/pages/servlets/purl/1259523)). [S] On its wet side trees close over a flow within 200 years |

A year's wave gives the mean of its three warmest months as mean + 0.9 × swing [calc].

**Not a class of the coarse map:** bare rock by slope. Rock shows from slopes of about 35° up on cells of metres (DiBiase 2011 [V]), and on cells of 39 km only 0.4% of our land is over 5° [M]. Ground asks for it at a point, and so for river banks, up to 3 m above the water [A].

- **35°:** in laser scans of soil and rock, 36° told them apart best and 33 to 40° nearly as well ([PNAS study](https://www.pnas.org/doi/full/10.1073/pnas.2519374123) [S]); others count soil under 30° and rock over 45° ([DiBiase and Lamb 2013](https://agupubs.onlinelibrary.wiley.com/doi/10.1002/grl.50277) [S]).
- **Before ice:** in the usual model of snow that slides, a slope of 45° holds about 1.1 m of it and one of 30° about 3 ([The Cryosphere 2021](https://tc.copernicus.org/articles/15/743/2021/) [S]), too little to become a glacier.

## Snow, and why not by the mean alone

Snow asks for a mean under 0 °C, 2 cm of water a year, and at least half as much as could melt. The mean alone would make five of the places below white that aren't: Yakutsk has −8.0 °C, but its summer could melt thirty times what falls, and it is a forest; so has Fairbanks, and Utqiagvik, Tasiilaq and Danmarkshavn get 0.08, 0.35 and 0.22 of it. On peaks of the Alps that thaw in summer more falls: the Weissfluhjoch, at 2,691 m, gets 0.58. From 1 on it is ice, as it lasts.

## Beaches

- **Plants begin** on average 1.95 m above NAVD88, about the sea's mean level, with a spread of 0.68 m, in 399 measurements at 68 places on the coast of Texas ([Texas GLO report 07-022](https://www.glo.texas.gov/sites/default/files/coastal-grants/_documents/grant-project/07-022-final-rpt.pdf), table 1 [V]). A shore open to the ocean's waves is higher: 4.6 m, in a search excerpt of [Scientific Reports srep38726](https://www.nature.com/articles/srep38726), whose page could not be read: **unchecked.** `beach` takes that.
- **A beach ends 80 m from the water** at most, or one on nearly level ground would be hundreds of metres wide [A].
- **`dry shore`,** where less rain falls than the border of steppe and woodland: up to 8 m above the sea and 150 m inland, as salt and sand keep plants away [A]. **Both numbers are assumed,** none was looked up.

## 2. Places on Earth

Means of 1991 to 2020 at weather stations, from the German weather service's worldwide [CLIMAT collection](https://opendata.dwd.de/climate_environment/CDC/observations_global/CLIMAT/multi_annual/) [V]: mean, coldest and warmest month in °C, rain in mm. Vostok's 22 mm are the station's own, [cited here](https://en.wikipedia.org/wiki/Vostok_Station) [S]. 24 of them are the test's rows (`SurfaceClassTests`).

| Class | Places that get it |
| --- | --- |
| Ice | Zugspitze (−3.9, 2,075 mm), Vostok (−54.8, 22) |
| Snow | Weissfluhjoch (mean −1.5, warmest 6.6, 1,439 mm: MeteoSwiss's and NOAA's normals, [read here](https://en.wikipedia.org/wiki/Weissfluhjoch)) |
| Polar desert | Danmarkshavn (warmest 4.4, 210); Kotelny (3.3, 155) |
| Tundra | Utqiagvik, Tasiilaq, Dikson |
| Hot desert | Cairo, Khartoum, Phoenix, Alice Springs (wetness 0.48) |
| Cold desert | Turpan, Minqin |
| Savanna | Niamey, Bamako |
| Tropical seasonal forest | Bangkok, Darwin (a savanna in fact), Brazzaville |
| Tropical rain forest | Singapore, Manaus, Hilo |
| Boreal forest | Yakutsk, Fairbanks, Sodankylä, Luleå, Turukhansk |
| Steppe | Denver, Odesa, Madrid, Cape Town |
| Woodland | Rome, Paris, Berlin, Dodge City, Semey, Punta Arenas |
| Temperate rain forest | Bergen, Hokitika |
| Temperate forest | Moscow, New York |

**What misses, and why it stays:** the borders are the books', not bent until every place fits.

- **Paris and Berlin** (wetness 1.6) are forest land but come out as woodland. **Dodge City and Semey** (1.3 to 1.4) are grassland and come out as woodland. The same wetness is forest in a mild climate and grass in one of hot summers: a yearly sum can't tell the two apart.
- **Madrid and Cape Town** have evergreen shrubs that live on winter rain, and get steppe. Our Climate has no rain by month, so there is no Mediterranean row.
- **Darwin** has five dry months, and gets seasonal forest for the same reason.
- **Ulaanbaatar** (0.2 °C, 273 mm) lies where the steppe meets the taiga, and gets boreal forest.

## 3. Our own bodies

Shares of the land without lakes, on 16 bodies made from a Seed alone (1 to 16), coarse map of 256² a face [M]. Earth's: biomes after [Dinerstein et al. 2017](https://www.ebi.ac.uk/europepmc/webservices/rest/PMC5451287/fullTextXML), Table 1 [V]; ice after the [FAO's land cover](https://www.fao.org/newsroom/detail/FAO-initiative-brings-global-land-cover-data-under-one-roof-for-the-first-time/en) [V]. The two don't add up to 100, and their biomes are drawn by hand and not by our borders.

| Class | Mean, % | Least and most of a body | Earth, % |
| --- | --- | --- | --- |
| Ice | 6.3 | 2.6 to 9.7 | 9.7 |
| Polar desert and tundra | 13.7 | 5 to 21 | 8.7 |
| Desert, hot and cold | 13.7 | 5 to 24 | 19.3 |
| Savanna | 18.7 | 12 to 28 | 16.7 |
| Tropical forests, seasonal and rain | 14.8 | 9 to 20 | 17.8 |
| Boreal forest | 6.0 | 1.8 to 11 | 11.4 |
| Steppe and woodland | 14.1 | 10 to 21 | 13.8 |
| Temperate forests | 12.7 | 8 to 18 | 12.1 |

- **Boreal forest is half of Earth's,** as our continents reach the far north less often. Kept: it is where the land lies, not where the border does.
- **Other worlds:** `Desert` is 97% hot and 3% cold desert, `Rocky` all regolith, `Frozen` 69% ice and 31% polar desert, where next to nothing falls. With volcanoes at three times Earth's, lava covers 0.3% of the land.
- **Single cells:** 1.3% of the land (1.0 to 1.7) has no neighbour of its class. Nearly all of them lie in mountains, where height changes the class from cell to cell.
- **Cube edges:** none shows. Classes change on 9.6% of the steps over an edge on land and on 10.3 to 11.2% of those up to nine cells beside it. The first count found 14.6% against 11.2 to 12.0%: the rain had a seam there, which is [mended](../plans/worlds-results-rain.md#the-cubes-edges). The shares in the table are from before that; the mend moves none by more than 0.7 points.
- **Time:** 2 ms for the coarse map on 4 threads. **Memory:** 0.4 MB a body.
