# Real land: method, boxes, sources and photographs

Companion to [real-land.md](real-land.md), 2026-12-24.

## Data

| Data | Version and file | Licence | Used for |
| --- | --- | --- | --- |
| [ETOPO 2022](https://doi.org/10.25921/fd45-gt74), NOAA NCEI | v1, 60 arc-seconds, ice surface, `ETOPO_2022_v1_60s_N90W180_surface.tif`, 466 MB | "Creative Commons Zero 1.0 Universal Public Domain Dedication", says its [metadata](https://data.noaa.gov/metaview/page?xml=NOAA/NESDIS/NGDC/MGG/DEM//iso/xml/etopo_2022.xml&view=getDataView&header=none) | Earth |
| [MOLA MEGDR](https://pds-geosciences.wustl.edu/mgs/mgs-m-mola-5-megdr-l3-v1/mgsl_300x/meg016/), NASA PDS | `megt90n000eb.img`, 16 pixels a degree, heights over the areoid, 33 MB | NASA archive, free to download; no licence named | Mars |
| [LOLA GDR](https://pds-geosciences.wustl.edu/lro/lro-l-lola-3-rdr-v1/lrolol_1xxx/data/lola_gdr/cylindrical/img/), NASA PDS | `ldem_16.img`, 16 pixels a degree, heights over 1,737.4 km, 33 MB | As above | Moon |

Only numbers worked out from them are in this repository. A repeat gave equal ones.

## Method

Plain C#, outside the repository. To repeat it:

1. **Cells.** 6 × N² cells with `CubeSphere`'s mapping. Every pixel falls into the cell its centre lies in and counts by its area, so high latitudes don't distort. A cell is land if half of it is; its height is the mean of its land pixels.
2. **Sea.** Pixels below 0 m joined to the Pacific or, as the straits are narrower than a pixel, to the Black Sea. The model holds the floors of the Caspian, the Great Lakes and Baikal, so these are filled to their level.
3. **Left out:** Antarctica and Greenland, which leaves 133 million km², and for slope and relief every cell with a filled lake in it or sea among its eight neighbours.
4. **Slope** as the spike W0b had it: the normal over the four edge neighbours, as a tangent. **Relief** is the span of heights within two cells, the sea counting as 0 m. All shares are by area.
5. **Smoothed coarse map:** W0b's quadratic B-spline over 3 × 3 cells of 39 km.
6. **Belts:** joined cells with 1,000 m of relief or more (1,500 m at 39 km), from 20,000 km². Width is four times the mean distance to the rim; length is area over width, branches included.
7. **Shelf:** from every coast cell straight to the nearest sea cell deeper than 200 m. Each cell counts once, so island groups weigh much.
8. **Coast:** cells holding both land and sea, counted for N of 128 to 1024. D is the slope through their logarithms.

**Checks.** The cells' areas sum to the sphere's. On h = A sin(latitude), whose slope is known, the worst error is 1.3% at N = 1024 and 5.3% at 256, at cube edges.

**Weak points.** The boxes were drawn by hand; five were redrawn, as they held other land. Many hold mixed ground, and four pairs overlap, such as Ethiopia and its rift.

## Boxes

Mean slope in % at 10 km cells after each.

- **Young mountains:** Himalaya, Nepal (27.3 to 29.5N, 82 to 88E) 4.28; Karakoram and Hindu Kush (34.5 to 37N, 71 to 77.5E) 5.14; Alps (45.7 to 47.4N, 6.5 to 13E) 3.92; Andes, Peru (14 to 8.5S, 77.5 to 72.5W) 3.29; Southern Alps, New Zealand (44.5 to 42.5S, 168.8 to 172E) 3.22; Caucasus (42 to 43.6N, 41.5 to 47E) 3.75; Alaska Range (61.8 to 63.6N, 153 to 146W) 2.19; New Guinea Highlands (6.6 to 4.8S, 141.5 to 145.5E) 3.70; Pyrenees (42.2 to 43N, 1W to 2.3E) 4.05; Tian Shan (41 to 43N, 75 to 84E) 3.45; Zagros (31 to 33.3N, 49.3 to 51.5E) 2.79; Coast Mountains, Canada (50 to 54N, 127 to 122W) 2.03.
- **Worn mountains:** Appalachians, south (35 to 37.5N, 84 to 80W) 0.97; Appalachians, north (39 to 42N, 80 to 75W) 0.61; Urals (52 to 65N, 57 to 61E) 0.53; Norway, south (60 to 63N, 6.5 to 11E) 1.76; Scandinavia, north (65 to 68.5N, 14 to 19E) 1.17; Scottish Highlands (56.3 to 58.3N, 5.8 to 3.3W) 1.18; Snowy Mountains, Australia (37.6 to 35.3S, 147 to 150E) 1.72; Serra da Mantiqueira, Brazil (23 to 20S, 46.5 to 42W) 1.29; Western Ghats, India (9 to 17N, 73.8 to 77E) 0.83.
- **Plateaus:** Tibet, inner (31 to 35N, 82 to 92E) 1.47; Altiplano (21.5 to 16.5S, 69 to 66.5W) 1.70; Colorado Plateau (35.5 to 39N, 112 to 108W) 1.79; Ethiopia (7 to 13.5N, 36.5 to 40E) 2.73; Deccan, India (15 to 21N, 74.8 to 79E) 0.38; Highveld, South Africa (30 to 26S, 25 to 29.5E) 0.70; Anatolia (37.7 to 40N, 31 to 37E) 1.62; Mongolia, south-east (44 to 48N, 104 to 114E) 0.64.
- **Plains:** Amazon (7 to 1S, 70 to 56W) 0.10; West Siberia (56 to 66N, 64 to 84E) 0.09; Great Plains (36 to 48N, 103 to 97W) 0.29; East Europe (50 to 58N, 32 to 48E) 0.17; Ganges (25.3 to 27.3N, 79 to 85E) 0.04; Pampas (38 to 31S, 64 to 59W) 0.10; Congo basin (3S to 2N, 17 to 25E) 0.13; Murray basin (35 to 29S, 142 to 147.5E) 0.13.
- **Flat deserts:** Libyan Desert (24 to 29N, 22 to 29E) 0.21; Western Sahara (19 to 27N, 11W to 0E) 0.10; Rub al Khali (18.5 to 22.5N, 46 to 54.5E) 0.11; Australia, inner (29 to 20S, 122 to 138E) 0.21; Kalahari (26 to 20S, 18 to 24E) 0.14; Taklamakan (38 to 40N, 80 to 86E) 0.13; Karakum (39 to 41.3N, 57.5 to 61.5E) 0.07.
- **Desert mountains:** Tibesti (19.3 to 22.5N, 15.5 to 19.5E) 1.33; Hoggar (21.8 to 25N, 4 to 8.3E) 0.72; Atacama Andes (26 to 19S, 70 to 67.5W) 2.62; Sinai (27.8 to 29.2N, 33.3 to 34.6E) 2.53; Red Sea Hills (22 to 27.5N, 33 to 35.5E) 0.74; Hajar, Oman (22.5 to 25.8N, 56 to 59E) 1.75; Basin and Range, Nevada (36 to 41N, 118 to 114W) 2.52; Kunlun, west (35.5 to 37.5N, 76.5 to 82E) 3.25; Gobi Altai (43 to 46N, 96 to 103E) 1.76; Hejaz and Asir (17.5 to 28N, 35.5 to 43.5E) 0.96; Central Iran (30 to 34N, 53 to 58E) 1.86.
- **Rifts:** Kenya Rift (3S to 2N, 35 to 37.5E) 2.14; Western Rift, Africa (8S to 2N, 28.5 to 31.5E) 1.40; Main Ethiopian Rift (6 to 10N, 37.5 to 41E) 2.49; Rio Grande Rift, US (32 to 38N, 107.5 to 105W) 1.67; Baikal (51.5 to 56N, 103.5 to 111E) 1.40.
- **Island arcs:** Japan, north Honshu (36 to 41.5N, 138.5 to 142E) 2.12; Java and Bali (9 to 6S, 105.5 to 116E) 2.24; Kuriles and Kamchatka (50.5 to 57N, 156 to 163E) 1.89; Philippines (6 to 18.7N, 120 to 126.6E) 2.13.

## Papers

| Source | Read | Used for |
| --- | --- | --- |
| [Bird 2003](http://peterbird.name/publications/2003_pb2002/2001GC000252.pdf), plate boundaries PB2002 | Paper: abstract, Tables 1 and 3, Figure 19 | Plate sizes, lengths of edges |
| [Mandelbrot 1967](https://doi.org/10.1126/science.156.3775.636), coast of Britain | Paper | D of coasts |
| [Ebinger 1989](https://seagrant.whoi.edu/wp-content/uploads/2015/01/WHOI-R-89-009-Ebinger-C..J.-Tectonic-Dev.pdf), Western rift | Paper: abstract, conclusions | Rift widths |
| [Gailleton et al. 2020](https://presentations.copernicus.org/EGU2020/EGU2020-503_presentation.pdf), concavity; also [2021](https://doi.org/10.1029/2020jf006060) | Slides; abstract | Slope against drained area |
| [Harris et al. 2014](https://doi.org/10.1016/j.margeo.2014.01.011), geomorphology of the oceans | Abstract, as quoted by a search | Shelf widths |
| [de Brémond d'Ars et al. 1995](https://doi.org/10.1029/95jb02153), volcanoes in active margins | Abstract | Island arcs |
| [Hovius 1996](https://doi.org/10.1111/j.1365-2117.1996.tb00113.x), drainage outlets | Abstract | Valley spacing |
| [Baldwin et al. 2003](https://doi.org/10.1029/2001jb000550), decay of old mountains | Abstract | Worn belts |
| [Matmon et al. 2003](https://doi.org/10.2475/ajs.303.9.817), Great Smoky Mountains | Abstract | Worn belts |
| [Zhang et al. 1999](https://doi.org/10.1002/%28sici%291096-9837%28199908%2924:9%3C763::aid-esp9%3E3.0.co;2-j), slope and grid size | Abstract | Slope and cell size |

**Looked for and not found in a source we could read:** a published mean slope of land at 10 km; a table of belt widths; trench-to-arc distance (100 to 300 km by second-hand accounts); the spacing of ranges in the Basin and Range.

## Photographs

36, in the reference library under `scenes/real-land/`; each file name starts with `realland_`. All are public domain (PD) or CC0 by their own file pages. NASA asks to be named as the source. Coasts from the ground: the older `scenes/coast/`. Missing: a natural plain from orbit.

| File | Shows | Author | Licence | Source |
| --- | --- | --- | --- | --- |
| `young_NASA` | From about 360 km, oblique: the Himalaya's white crest between the brown plateau of Tibet and the dark south side, Nepal and China | NASA | PD | [page](https://commons.wikimedia.org/wiki/File:Himalayas.jpg) |
| `young_NASAScottKelly` | From orbit, long lens: sharp branching ridges with snow on one side, Himalaya | NASA, S. Kelly | PD | [page](https://commons.wikimedia.org/wiki/File:ISS-44_Himalayas.jpg) |
| `young_JeffSchmaltzMODISLandRap` | Straight down, satellite: snowy ranges of the Hindu Kush, Pamir and Karakoram and the lowlands between them | NASA, J. Schmaltz | PD | [page](https://commons.wikimedia.org/wiki/File:Hindu_Kush_satellite_image.jpg) |
| `young_NASA-2` | Straight down, satellite: snow on ridges, dark branching valleys along the Yarlung Tsangpo, Tibet | NASA | PD | [page](https://commons.wikimedia.org/wiki/File:Yarlung_Tsangpo_river_tibet.jpg) |
| `young_JesseAllenNASAEarthObser` | Straight down, satellite, with place names: forested valleys and bare ridges of the western Alps, west of Turin, Italy | NASA, J. Allen | PD | [page](https://commons.wikimedia.org/wiki/File:TurinAlps_L7_20010730.jpg) |
| `young_USFishandWildlifeService` | From a plane: jagged snowy ridges in rows with one summit far above them, Alaska Range | US Fish and Wildlife Service | PD | [page](https://commons.wikimedia.org/wiki/File:Mountain_range.jpg) |
| `young_FMUSFishandWildlifeServi` | From a plane: many sharp snowy crests of about the same height, Alaska Range | US Fish and Wildlife Service | PD | [page](https://commons.wikimedia.org/wiki/File:Alaska_range_mountain_peaks_mountains.jpg) |
| `young_AustinPost` | From a plane, black and white: a high massif standing straight up from low flat land, Alaska Range | Austin Post | PD | [page](https://commons.wikimedia.org/wiki/File:Herron_Glacier,_valley_glacier,_August_8,_1957_%28GLACIERS_5144%29.jpg) |
| `worn_NASAEarthObservatoryimag` | Satellite picture laid over heights: long, even, folded ridges of the Appalachians, Pennsylvania | NASA Earth Observatory, J. Stevens; Landsat: USGS | PD | [page](https://commons.wikimedia.org/wiki/File:Painting_Pennsylvania_Hills.jpg) |
| `worn_MODISLandRapidResponseTe` | Straight down, satellite, wide: the whole band of the Appalachians beside Chesapeake Bay | NASA, MODIS team | PD | [page](https://commons.wikimedia.org/wiki/File:Fall_Colors_in_the_Appalachian_Mountains_%28MODIS%29.jpg) |
| `worn_MODISLandRapidResponseTe-2` | Straight down, satellite: green, low, wide ranges of the southern Appalachians | NASA, MODIS team | PD | [page](https://commons.wikimedia.org/wiki/File:Great_Smoky_Mountains_%28MODIS%29.jpg) |
| `worn_Thomson200` | From a summit: long rounded wooded ridges, one behind another, Great Smoky Mountains | Thomson200 | CC0 | [page](https://commons.wikimedia.org/wiki/File:Balsam_Mountains_viewed_from_Clingmans_Dome,_May_2017.jpg) |
| `worn_Thomson20192` | From a road: one low broad summit over rounded wooded ridges, Georgia, US | Thomson20192 | CC0 | [page](https://commons.wikimedia.org/wiki/File:Brasstown_Bald_%2823159715920%29.jpg) |
| `plateau_NASAimagecourtesyJeffSch` | Straight down, satellite, wide: the high plain of Tibet with lakes, ringed by ranges | NASA, J. Schmaltz | PD | [page](https://commons.wikimedia.org/wiki/File:Tibet_tmo_2008353_lrg.jpg) |
| `plateau_nasa` | Straight down, satellite, wide: the Altiplano with lakes and salt flats between two ranges of the Andes | NASA | PD | [page](https://commons.wikimedia.org/wiki/File:Altiplano_from_Terra_Satellite.jpg) |
| `plateau_JesseAllen` | Satellite picture laid over heights, oblique: a wide flat valley floor between gullied brown mountains, Lhasa | NASA, J. Allen | PD | [page](https://commons.wikimedia.org/wiki/File:Lhasa,_Tibet.jpg) |
| `plateau_NPSNaturalResources` | From the rim: flat-topped land cut by steep canyons to the horizon, Canyonlands, Utah | US National Park Service | PD | [page](https://commons.wikimedia.org/wiki/File:Canyonlands_National_Park,_Utah_%2835412254346%29.jpg) |
| `plain_EarthScienceandRemoteSen` | From orbit: flat farmland with thin branching rivers, Kansas | NASA Johnson | PD | [page](https://commons.wikimedia.org/wiki/File:ISS017-E-18938_-_View_of_Kansas.jpg) |
| `plain_NASA` | From orbit: flat farmland with square and round fields, Kansas | NASA | PD | [page](https://commons.wikimedia.org/wiki/File:STS107-E-5593_-_View_of_Kansas.jpg) |
| `plain_USFishandWildlifeService` | From the ground: a green, almost level horizon, Flint Hills, Kansas | US Fish and Wildlife Service | PD | [page](https://commons.wikimedia.org/wiki/File:Great_Plains_LCC_%2814285769265%29.jpg) |
| `desert_JacquesDescloitresMODISL` | Straight down, satellite, wide: sand seas and dark rock of the eastern Sahara with the Nile; thin border lines drawn in | NASA, J. Descloitres | PD | [page](https://commons.wikimedia.org/wiki/File:Ev10734_Sahara.A2001314.0910.2km.jpg) |
| `desert_NASA` | From orbit: dark volcanoes with radiating dry valleys beside pale sand, listed under Chad | NASA | PD | [page](https://commons.wikimedia.org/wiki/File:STS124-E-5154_-_View_of_Earth.jpg) |
| `desert_NASA-2` | From orbit: rock ridges carved by wind around an old crater, Chad | NASA | PD | [page](https://commons.wikimedia.org/wiki/File:STS107-E-5725_-_View_of_Chad.jpg) |
| `desert_NPSNaturalResources` | From the ground: dunes on a flat floor with a mountain range behind, Death Valley, California | US National Park Service | PD | [page](https://commons.wikimedia.org/wiki/File:Death_Valley_National_Park_%2830024522075%29.jpg) |
| `desert_NPS` | From a rim: a bare steep ridge above a flat white salt floor, Death Valley, California | US National Park Service | PD | [page](https://commons.wikimedia.org/wiki/File:Looking_south_from_Dante%27s_View_%28f3bd49f8-155d-4519-3e6e-503d768c1665%29.jpg) |
| `valleys_NASA` | From orbit, oblique with the horizon: dry valleys branching like trees into a flat brown plateau, Yemen | NASA | PD | [page](https://commons.wikimedia.org/wiki/File:STS107-E-5346_-_View_of_Yemen.jpg) |
| `valleys_NASAGoddardSpaceFlightCe` | Straight down, satellite: canyons branching into flat rock, Canyonlands, Utah | NASA Goddard | PD | [page](https://commons.wikimedia.org/wiki/File:Canyonlands_National_Park,_Utah_%2810423895104%29.jpg) |
| `rift_NationalAeronauticsandSp` | From orbit: a long narrow lake filling a rift valley, Lake Malawi | NASA | PD | [page](https://commons.wikimedia.org/wiki/File:Lake_Malawi_seen_from_orbit.jpg) |
| `rift_NASA` | From orbit, oblique with the horizon: a long narrow lake filling a rift valley, Lake Tanganyika | NASA | PD | [page](https://commons.wikimedia.org/wiki/File:Lake_tanganyika.jpg) |
| `rift_NASA-2` | From orbit: many parallel fault steps on the floor of the rift, Kenya | NASA | PD | [page](https://commons.wikimedia.org/wiki/File:ISS-30_East_African_Rift_Valley_in_Kenya.jpg) |
| `rift_Iwoelbern` | From a height: the flat, hazy rift floor far below, Semliki, Uganda and Congo | Iwoelbern | CC0 | [page](https://commons.wikimedia.org/wiki/File:Semliki_2011.jpg) |
| `arc_NationalAeronauticsandSp` | Straight down, satellite, wide: the Alaska Peninsula thinning out into a curved chain of islands | NASA | PD | [page](https://commons.wikimedia.org/wiki/File:150132main_image_feature_589_alaska.jpg) |
| `arc_NASA` | From orbit: snowy volcanic islands with ragged coasts, Aleutians | NASA | PD | [page](https://commons.wikimedia.org/wiki/File:Aleutians-space.jpg) |
| `arc_JeffSchmaltzMODISRapidRe` | Straight down, satellite, wide: the bent island arc of Japan with mountains down its middle | NASA, J. Schmaltz | PD | [page](https://commons.wikimedia.org/wiki/File:Satellite_image_of_Japan_in_May_2003.jpg) |
| `coast_JacquesDescloitresMODISR` | Straight down, satellite: a fjord branching deep into snowy high ground, Norway | NASA, J. Descloitres | PD | [page](https://commons.wikimedia.org/wiki/File:Satellite_image_of_Norway_in_February_2003_crop2.jpg) |
| `coast_JacquesDescloitresMODISL` | Straight down, satellite: folded ranges of the Zagros along a smooth coast, and the ragged tip of Oman | NASA, J. Descloitres | PD | [page](https://commons.wikimedia.org/wiki/File:Stra%C3%9Fe_von_Hormuz.jpg) |
