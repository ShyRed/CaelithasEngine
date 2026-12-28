# Volcanoes, island chains and old ranges in numbers

Researched 2026-12-27 for W3b ([body-landforms.md](../design/body-landforms.md)). Volcano chains and old ranges are built from it, small cones come next. It adds numbers to [planet-landforms.md](planet-landforms.md) section 3 and to the worn mountains of [real-land.md](real-land.md).

Tags: [E] measured here on elevation data, [S] read in the source, [B] an abstract, or quoted by others, [W] Wikipedia, [C] worked out from these, [A] our judgement.

## Method

- **Data:** ETOPO 2022 at 60 arc-seconds for Earth and MOLA at 16 pixels a degree for Mars, the files and licences of [real-land-sources.md](real-land-sources.md#data).
- **One volcano:** the middle height of rings one pixel wide around its summit. Its foot is where the slope of that profile, going outwards, first stays under a fifth of its steepest. A pixel is 1.85 km on Earth, so the steepest places and small cones come out too flat.
- **A chain:** pixels within 90 km of its track, the highest first. What lies within 25 km of one taken is its flank. A summit stands 2,000 m over the floor and 300 m over the lowest ground on the straight way to each higher one within 150 km.
- **A range:** the ground on lines across it, every 2 km, smoothed over 40 km, each line moved so that its crest is in the middle. The foot is the mean of both sides' lowest tenth within 350 km.
- **Weak points:** summits, tracks and ends of ranges were set by hand. Where a volcano stands on another or on a range, the foot found is not its own.

## Large volcanoes

| Kind, how many | Height over foot | Radius | Height over width | Height left at a quarter, half and three quarters of the radius |
| --- | --- | --- | --- | --- |
| Ocean shields, 13, the foot often under the sea | 1.2 to 8.1 km, middle 3.9 | 8 to 92 km, 33 | 0.041 to 0.113, middle 0.056 | 0.7, 0.35, 0.12 |
| Shields on dry land, 7 | 0.9 to 4.1 km, 2.3 | 21 to 44 km, 31 | 0.016 to 0.077, 0.033 | 0.65, 0.3, 0.12 |
| Steep cones such as Fuji, 23 | 1.1 to 3.2 km, 2.4 | 6 to 21 km, 12 | 0.058 to 0.116, 0.086 | 0.55, 0.26, 0.1 |
| Mars, 10 | 2.6 to 20 km, 7.3 | 32 to 313 km, 142 | 0.018 to 0.043, 0.033 | 0.83, 0.55, 0.2 |

All [E].

- **Three shapes fit them,** with x for the distance over the radius: (1 − x)² for steep cones, (1 − x)^1.5 for shields, (1 − x²)² for the broad ones of Mars [C].
- **Mauna Loa** stands 8.1 km over its foot with a radius of 92 km, a mean slope of 5 degrees [E].
- **Calderas:** half of 220 listed ones are 7 km wide or less; on shields some 4 km, a tenth of the width [B, [Calderas, a planetary perspective](https://www.researchgate.net/publication/23814605_Calderas_-_A_planetary_perspective)]. Mauna Loa's has 4.5 by 2.7 km, Fernandina's 6.5 by 4.0 [B, [CCDB](http://gvb-csic.es/CCDB/caldera-list/)].

## Hotspot chains

| What | Value |
| --- | --- |
| Nearest other summit, middle value | Hawaii 40 km, Emperors 41, Canaries 30, Society 38 [E] |
| Summits by length of chain | One every 26 to 40 km [E] |
| Why not closer | The load bends the plate and closes the way up near it; a thicker plate gives wider gaps. It holds for 14 groups in East Africa and the oceans, not for island arcs [B, [ten Brink 1991](https://pubs.geoscienceworld.org/gsa/geology/article-abstract/19/4/397/198117/Volcano-spacing-and-plate-rigidity)] |
| Speed of the plate | 8.6 cm a year in the mean for Hawaii [B, Clague and Dalrymple 1987]; 5.7 from 57 to 25 million years ago [B, [newer dates](https://gfzpublic.gfz.de/rest/items/item_248084_4/component/file_373531/content)] |
| Sinking | Hawaii 2.6 mm a year now [B, [Ludwig et al. 1991](https://pubs.usgs.gov/publication/70016838)], about 0.01 mm a year along the old chain [B, [Clague, USGS PP 1801](https://pubs.usgs.gov/pp/1801/downloads/pp1801_Chap3_Clague.pdf)] |
| Rock above water | None from about 15 million years on; atolls until about 33 [B, same] |
| Swell | Beside Hawaii the floor lies 0.9 km higher, and as deep as elsewhere from 600 to 800 km away [E] |
| Hotspots on Earth | 44 (Steinberger 2000), 49 (Courtillot 2003), other lists 20 to over 100 [B, [Courtillot et al.](https://www.mantleplumes.org/WebDocuments/Courtillot2003.pdf), [King and Adam](https://www.mantleplumes.org/WebDocuments/King2014.pdf)] |

Height by age along Hawaii and the Emperors, summits [E], ages [W], most of them from dated rock:

| Million years | 0 to 1 | 2 | 5 | 7 to 12 | 20 to 28 | 40 to 60 | about 80 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Summit | 4,064 m | 2,895 (Haleakala) | 1,520 (Kauai) | 280 to 0 | 0 | 0 to −1.1 km | −1.5 to −2.7 km [W] |

## Old ranges

| Range | Crest over foot, middle | Width at half height | Whole width | Relief in 20 km, half and 90% under |
| --- | --- | --- | --- | --- |
| Urals, 1,395 km of them | 397 m | 100 km | 344 km | 319, 697 m |
| Appalachians, south | 720 m | 118 km | 484 km | 534, 820 m |
| Appalachians, north | 456 m | 254 km | 520 km | 324, 440 m |
| Scandinavia | 892 m | 200 km | 424 km | 762, 1,149 m |
| Scottish Highlands | 393 m | 134 km | 254 km | 693, 803 m |
| Great Divide, Australia | 851 m | 156 km | 464 km | 455, 808 m |

All [E]. Along one range the highest tenth of the crest is 1.6 to 2.5 times as high as the lowest.

## Small cones

| What | Value |
| --- | --- |
| Width of 910 cones | Mean 0.9 km, middle 0.8, 0.25 to 2.5 km [B, [Wood 1980](https://ui.adsabs.harvard.edu/abs/1980JVGR....7..387W/abstract)] |
| Fresh ones: height, and width of the crater, over width | 0.18 and 0.40 [B, same, 83 cones] |
| Fresh flanks | 30 to 35 degrees [S, [Inbar et al. 2011](https://people.wou.edu/~taylors/g407/inbar_etal_2011_cinder_cones.pdf)] |
| Ageing, San Francisco field | Height over width from 0.178 to 0.077 and mean slope from 26 to 9 degrees, from the youngest cones to those of the Pliocene [B, Hooper and Sheridan 1998] |
| How many | 2.5 on 100 km² in Michoacán, 1,040 on 40,000 km² [B, [Hasenaka and Carmichael 1985](https://www.paricutin.umich.mx/Documentos/Hasenaka1985_CVMG_JVGR.pdf)]; over 300 on Mauna Kea [B, Porter 1972] |

**Not found:** ten Brink's distances in kilometres, a mean over all calderas, and slopes of cones between the youngest and the Pliocene.

## Steep volcanoes: how many, and where

Read in abstracts and excerpts, not in the full papers. The counts by kind are others' tallies of the Smithsonian's list.

| What | Number | Source |
| --- | --- | --- |
| Volcanoes that erupted in the last 12,000 years | 1,206 | [Global Volcanism Program](https://volcano.si.edu/) |
| Stratovolcanoes among 1,214 of them | 660 | [Tally of its list, version 5.2](https://magmatribune.com/volcanoes/) |
| Stratovolcanoes where one plate goes under another | 564, so 85% | [The same](https://magmatribune.com/volcanoes/how-volcanoes-work/) |
| From the trench to the volcanoes | 166 ± 60 km | Gill 1981, in [Stern 2002](https://agupubs.onlinelibrary.wiley.com/doi/10.1029/2001RG000108) |
| Along island arcs of the open sea, once grown | About 200 km | [Stern 2010](https://personal.utdallas.edu/~rjstern/pdfs/Stern.%20ArcsGSL10%20.pdf) |
| Volcanoes along 33,000 km of arcs | 839, so one for each 39 km [calc] | [Syracuse and Abers 2006](https://agupubs.onlinelibrary.wiley.com/doi/10.1029/2005GC001045) |
| How they are spread | By chance in a band ten times as long as wide, with no even spacing (479 on 16 margins) | [De Bremond d'Ars and others 1995](https://agupubs.onlinelibrary.wiley.com/doi/10.1029/95JB02153) |
| Mean slope of some 750 | 17°, from 3 to 30° | [Grosse and others, 2013](https://kazan.or.jp/iavcei2013/iavcei_hp/PDF/4A2_4H-O14.pdf) |

**What follows:** most stand in a band 100 to 230 km behind the trench, at random places in it, and about one in seven elsewhere. **Open:** how many of them are as large as 6 to 21 km in radius. The most even ten of Grosse's are only 7.5 km wide, so it is a part of the 660.

## Targets for volcano chains

| What | Earth | Target | Checked by |
| --- | --- | --- | --- |
| A summit, read from the coarse map | – | Within 2% of the height asked for | Test |
| Highest young volcano in the sea | 4.1 km over it | 2 to 4.5 km | Maps |
| From 7 to 28 million years | At the sea's level | Large ones the same, small ones below | Maps |
| Nearest other summit | 30 to 41 km | 35 to 145 km along the chain: the map holds no closer ones | Maps |
| Radius | 33 km in the middle, 92 at most | 60 to 110 km for the first of a chain, for the same reason | Maps |

## Targets for old ranges

On the finished coarse map, measured as the real ones above.

| What | Earth | Target | Checked by |
| --- | --- | --- | --- |
| Crest over foot, in the middle | 393 to 892 m | 300 to 1,000 m for most | Test on one body, measured on twelve |
| Width at half height | 100 to 254 km | 120 to 260 km for most | Measured on twelve |
| Length | 1,400 km of the Urals measured; whole ranges some 2,400 | 700 to 2,500 km | Measured on twelve |
| Highest tenth of the crest over the lowest | 1.6 to 2.5 times | 1.5 to 3 times for most | Measured on twelve |

## Reference Set: photographs

In the reference library under `worlds/volcanoes/`, fetched 2026-12-27, all public domain by their pages on Wikimedia Commons. Worn mountains and island arcs are in [real-land-sources.md](real-land-sources.md).

| Shows | Author | Source |
| --- | --- | --- |
| From orbit: the island of Hawai'i, Mauna Kea reddish above, Mauna Loa with dark lava flows along its rifts below, green wet side to the right | Earth Sciences and Image Analysis, NASA-Johnson Space Center | [Hawai%27i.jpg](https://commons.wikimedia.org/wiki/File:Hawai%27i.jpg) |
| From orbit: Fernandina's caldera with a lake, bare flanks with fresh dark flows | unnamed NASA astronaut | [La_Cumbre_-_ISS.JPG](https://commons.wikimedia.org/wiki/File:La_Cumbre_-_ISS.JPG) |
| No photograph: radar picture laid over heights, Alcedo, a low shield with a wide flat caldera | NASA (Space Shuttle Endeavour) | [Volcan_Alcedo_(Galapagos).jpg](https://commons.wikimedia.org/wiki/File:Volcan_Alcedo_%28Galapagos%29.jpg) |
| From the air, 1949: cinder cones with gullies on Mauna Kea's snowy summit | Unknown, US National Archives | [Hawaii_-_Mauna_Kea_and_Mauna_Loa_-_NARA_](https://commons.wikimedia.org/wiki/File:Hawaii_-_Mauna_Kea_and_Mauna_Loa_-_NARA_-_23937777.jpg) |
| Straight down, infrared: Olympus Mons on Mars, nested calderas and a cliff around its foot | NASA / JPL-Caltech / Arizona State University | [Olympus_Mons_THEMIS_0.5.jpg](https://commons.wikimedia.org/wiki/File:Olympus_Mons_THEMIS_0.5.jpg) |
| Straight down, wide: the Hawaiian islands, the youngest the largest, in the sun's glint | Jacques Descloitres | [Hawaje.jpg](https://commons.wikimedia.org/wiki/File:Hawaje.jpg) |
| From the air: cinder cones on Mauna Kea's snowy summit, bare streaks on their flanks | USGS | [Mauna_Kea_Summit_in_Winter.jpg](https://commons.wikimedia.org/wiki/File:Mauna_Kea_Summit_in_Winter.jpg) |
| From the ground: Sunset Crater, a red cinder cone over pines | NPS photo | [SUCR2262.jpg](https://commons.wikimedia.org/wiki/File:SUCR2262.jpg) |
| From the ground: dark cones with flat tops at some kilometres, desert before them | NPS | [Scenic_view_of_Cinder_Cone_volcanic_fiel](https://commons.wikimedia.org/wiki/File:Scenic_view_of_Cinder_Cone_volcanic_field_%28295bce04-0351-4da5-b108-1672f483d551%29.JPG) |
| From a summit, wide: a field of wooded and bare cones around Sunset Crater | Coconino National Forest | [Panorama_of_Cinder_Hills_OHV_Area_%26_Su](https://commons.wikimedia.org/wiki/File:Panorama_of_Cinder_Hills_OHV_Area_%26_Sunset_Crater_%2814844543222%29.jpg) |
| Straight down: four steep volcanoes with straight gullies from crater to foot, El Salvador | NASA Expedition 23 crew | [Volcanoes_near_Usulut%C3%A1n,_El_Salvado](https://commons.wikimedia.org/wiki/File:Volcanoes_near_Usulut%C3%A1n,_El_Salvador.jpg) |

**What they show of shape:** a young shield is longer along its rifts than across and has lava flows, not valleys; the island of Hawai'i has five volcanoes grown together; steep cones have straight gullies from crater to foot. For small cones three tiles of the Copernicus DEM at 30 m are in `worlds/volcanoes-copernicus-dem/`, for measuring only.
