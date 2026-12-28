# Ground from 5 km down to a grain

Researched 2026-12-27 for W5h (rocky ground). How steep and rough real land is at each scale, what generated bodies have, why theirs is soft, and what finer shapes cost.

Tags: [M] measured here, on elevation data or in our own lab, [S] read in the source, [B] read in an abstract, an excerpt or a quote, [C] worked out from these, [A] our judgement. Real land is the Copernicus DEM with cells of 30 m, produced using Copernicus WorldDEM-30 © DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018 provided under COPERNICUS by the European Union and ESA; all rights reserved. It is a surface model, so trees and houses count as ground.

## Findings

- **Generated land has no steep ground.** Of 600 random places on three of the sample's planets practically nothing leans over 30 degrees, on Giant Mountains one part in ten thousand. In the Alps and in Nepal 44 and 51% do [M].
- **The gap begins at 2 km, not at 150 m.** From 2,560 m down to 40 m real slopes grow three times, ours 1.7 to 1.8 times [M].
- **The noise's fall-off is the cause,** not erosion and not its strength. Each octave below 5 km has half of the one before, which adds the same slope at every scale. Real land adds most between 2.5 km and 300 m and little below 100 m [M].
- **W5e's river hills close most of it:** 21 to 22% mean slope against 27% on real land of the same relief, where today has 12.5%. Their steep share stays three to eight times too small [M].
- **Rock and soil need different shapes.** With each halving of the length rock keeps 0.6 of its roughness, down to a metre; hills under soil and forest keep 0.46 [M]. Bare rock shows above some 30 degrees ([DiBiase et al. 2012](https://authors.library.caltech.edu/records/xtr9y-at332) [S, abstract]).
- **Most walls are low, and most steep ground isn't upright.** Half of all faces over 60 degrees are some 4 m high, a tenth over 22 m. On slopes of 28 to 38 degrees 4% of the ground leans over 60 degrees and 2% over 70, on steeper ones 17 and 8% [M]. A height field can carry the first kind; the last needs meshes.

## How it was measured

One script for all ground: squares of 10.2 km with heights every 40 m, on generated bodies also 1.3 km every 5 m and 160 m every 0.6 m. **Slope over a length** is the rise to the points that far on in both directions. **Rough** is a point's distance from the mean of its four neighbours that far away, as a root mean square. Places are compared by relief, the 95th percentile of a square less its lowest point, since real tiles were picked and not drawn at random: shares hold within a class only.

## Real land by kind

Eight tiles of one degree, 120 squares each [M]:

| Land | Relief, half under | Mean slope at 2,560 / 640 / 160 / 40 m | Over 30° at 40 m | Over 45° |
| --- | --- | --- | --- | --- |
| Worn hills, Black Forest | 344 m | 5 / 11 / 17 / 21% | 4.8% | 0.04% |
| Worn hills, north Pennines | 355 m | 5 / 9 / 12 / 13% | 0.9% | 0.03% |
| Alpine, Nepal | 2,070 m | 30 / 48 / 59 / 63% | 50.9% | 12.3% |
| Alpine, Alps | 1,672 m | 25 / 42 / 52 / 56% | 43.6% | 8.1% |
| Desert cliffs, Grand Canyon | 582 m | 8 / 15 / 22 / 25% | 12.2% | 4.4% |
| Ranges, Snake River | 670 m | 10 / 18 / 24 / 27% | 9.6% | 0.5% |
| Plain, Red River | 44 m | 1 / 2 / 4 / 6% | 0 | 0 |
| Shield volcano, Hawaii | 929 m | 9 / 10 / 11 / 12% | 0.3% | 0.05% |

Cells of 30 m smooth walls: the paper above names details that grids of 10 and 30 m lose in steep land.

## Real ground from 64 m to 1 m

Bare ground from lidar, trees and houses taken out, on cells of 1 m, in windows of 256 m [M]: Black Forest (LGL, 4 km²), Eiger and Lauterbrunnen (swisstopo, 3 km²), Zion (USGS, 100 km²) and the sea cliffs of Orkney (2 km²). By how steep a window is over 64 m:

| Slope over 64 m | Windows | Over 45 / 60 / 70° at 1 m | Rough at 64 / 32 / 16 / 8 / 4 / 2 / 1 m |
| --- | --- | --- | --- |
| Black Forest, 0 to 8° | 48 | 0 | 1.7 / 0.6 / 0.24 / 0.11 / 0.06 / 0.04 / 0.02 m |
| Black Forest, 18 to 28° | 193 | 2.1 / 0.2 / 0.0% | 5.4 / 2.5 / 1.1 / 0.49 / 0.23 / 0.11 / 0.05 m |
| Black Forest, 28 to 38° | 57 | 5.1 / 0.5 / 0.1% | 5.1 / 2.6 / 1.3 / 0.60 / 0.31 / 0.16 / 0.08 m |
| Alps and Zion, 28 to 38° | 86 | 15 / 5.4 / 2.4% | 10 / 6.3 / 3.9 / 2.3 / 1.3 / 0.8 / 0.4 m |
| Alps, over 38° | 256 | 54 / 17 / 6.7% | 20 / 12 / 7.5 / 4.6 / 2.7 / 1.6 / 0.8 m |
| Zion, over 38° | 40 | 42 / 19 / 9.8% | 30 / 17 / 9.3 / 5.3 / 2.9 / 1.4 / 0.6 m |
| Orkney's cliffs, over 38° | 38 | 38 / 21 / 13% | 30 / 18 / 10 / 6.1 / 3.8 / 2.2 / 1.1 m |

**Single walls,** stretches over 60 degrees along rows and columns: half under 4.3 m high, a tenth over 22 m, the highest 300 m, in Zion. **Limits:** few places, a kind each; lidar from above sees no overhang, and a wall between two cells of a metre leans at most as they differ.

## Generated land beside it

Relief of 400 to 1,000 m, mean slope in % [M]:

| Ground | 2,560 m | 1,280 | 640 | 320 | 160 | 80 | 40 | Over 30° at 40 m | Rough at 640 / 160 / 40 m |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Today, Giant Mountains | 6.7 | 7.8 | 8.8 | 9.8 | 10.6 | 11.2 | 12.5 | 0 | 20 / 4.9 / 0.7 m |
| Today, High Desert | 7.4 | 8.9 | 10.2 | 11.3 | 12.3 | 13.0 | 13.0 | 0 | 23 / 5.5 / 0.8 m |
| W5e's third version, Giant Mountains | 6.7 | 10.3 | 13.9 | 16.5 | 18.2 | 19.6 | 21.4 | 1.2% | 45 / 9.7 / 1.7 m |
| W5e's third version, One Continent | 6.8 | 11.0 | 14.5 | 16.9 | 18.4 | 19.6 | 22.1 | 3.0% | 45 / 9.4 / 1.7 m |
| Real, four bare tiles | 9.0 | 12.8 | 16.8 | 20.6 | 23.9 | 26.2 | 27.4 | 10.2% | 57 / 15 / 2.5 m |

Below 40 m today's ground has nothing: at 10 m it is 5 cm rough, at 2.5 m 3 mm.

## One factor at a time

The same 48 rugged places on each of two planets, Giant Mountains and One Continent [M]:

| Changed | Slope at 40 m | Growth from 2,560 m | Over 30° |
| --- | --- | --- | --- |
| Nothing | 10.1, 9.0% | 1.7, 1.8 | 0 |
| Without the region's erosion | 10.2, 8.9% | 1.8, 1.9 | 0 |
| Noise 1.5 times as strong | 15.0, 13.4% | 1.8, 1.9 | 0.8, 0.4% |
| Fall-off 0.6 below 5 km | 16.2, 14.4% | 2.6, 2.8 | 1.3, 0.7% |
| Fall-off 0.7 | 28.1, 25.1% | 4.3, 4.5 | 10.8, 7.9% |
| **A curve:** the octaves from 2.4 km to 150 m 1.4, 1.9, 2.4, 2.4 and 1.9 times today's | 17.7, 15.8% | 2.8, 2.9 | 2.1, 1.3% |

**No single fall-off fits.** With 0.7 the slope is right at 40 m and too low at 1 km, so ground is bumpy where real land is steep on the large. The curve has the right growth, and still lacks a third of the height.

## What finer shapes cost

A trial in the game, never merged: the curve, then soil and rock from 96 m down with the falls above, and beds of 42 and 11 m with a wall and a bench each. With soil 10 m and rock 14 m strong at 96 m it lies within about a third of real roughness from 64 m down to 8 m, on slopes of 18 to 28 degrees. Finer down soil has half of the real and less, as nothing under 0.3 m is counted as shape [M].

**Nodes on hillsides,** 2 m up, over the whole body, Low at 720p and High at 1080p [M]:

| Ground | Low | High |
| --- | --- | --- |
| Today | 1,395 | 865 |
| Rock, each Node by its own error | 2,963 | 2,481 |
| Rock, asking for no Nodes | 1,675 | 1,049 |
| Rock, asking for none, but two levels finer close to the player | 2,386 | 1,373 |

- **Asking for none leaves feet in the air:** within 60 m of the player half of the drawn ground lies over 6 cm off and a tenth over 40 cm. Two levels finer it is 1 and 7 cm [M].
- **The curve costs little, by Node:** 3% more at High on any land and 13% in mountains, 18% fewer and 2% more at Low, on Giant Mountains. The 1,300 against 540 of [coarse-ground.md](coarse-ground.md#how-strong-and-how-it-falls-off) were for one error for the whole body. If Nodes of levels up to 10 keep that one error, it costs nothing from high up [M].
- **Time of a Surface Chunk:** 1.95 ms today, 2.3 to 2.6 with the curve, 2.9 to 3.2 with soil, 3.6 to 4.8 on hillsides with rock; one thread, medians, the machine not held for it [M].

**GPU,** one steep hillside on Giant Mountains, 8 s standing, two rounds [M]: an AMD integrated GPU (RDNA 2) at Low, 1280 x 720, takes 19.6 ms at p50 today, 22.9 and 23.7 with the curve and 23.0 with rock as in the last row. Nearly all of that is shading, as more pixels mix two layers. An RTX 5090 at High, 1080p: 1.8, 2.0 and 2.0 to 2.2 ms. With 131,000 stones around the player the AMD GPU needs 41 to 42 ms: 2.8 million triangles, as even small ones were drawn to the field's edge.

## How others do it

- **Slope and rock shape the noise:** each octave weakened by the slope so far ([Quilez](https://iquilezles.org/articles/morenoise/) [S]); finer octaves shifted by it and damped in valleys ([de Carpentier](https://www.decarpentier.nl/scape-procedural-extensions) [S]). Neither gives times.
- **Cliffs as meshes of their own:** Far Cry 5 generates them where the ground is steep, in layers of random thickness, and lays rubble below ([Moore, GDC 2018](https://gdcvault.com/play/1025480/Terrain-Rendering-in-Far-Cry), by [notes on it](https://christianjmills.com/posts/procedural-tools-far-cry-5-notes/) [B]). Ghost Recon Wildlands goes over to triplanar material by slope ([its author](https://666uille.wordpress.com/2017/03/08/ghost-recon-wildlands-terrain-tools-and-technology/) [S]). **No source found names the angle** at which a height field gives way.
- **Scree** lies at about its angle of repose, 34 to 37 degrees by measurements on alpine slopes and of mixed sizes ([IRD](https://horizon.documentation.ird.fr/exl-doc/pleins_textes/divers19-08/010048761.pdf), [TRB](https://onlinepubs.trb.org/Onlinepubs/sr/sr247/sr247-020.pdf) [B]), coarser further down. No method was found that works it out for one place alone.

## Reference Set

**Photographs,** CC0 or public domain, in the library under `worlds/rocky-ground/`, by way of Wikimedia Commons:

| Shows | Author, licence | File there |
| --- | --- | --- |
| Scree of platy blocks, 0.2 to 0.6 m, closed over the whole slope, a hiker | Yellowstone National Park, public domain | `Hiker descending north face talus slope on Electric Peak (36380083473).jpg` |
| Scree of angular blocks from near, no ground between them | Shenandoah National Park, public domain | `Talus Slopes (30890492578).jpg` |
| Blocks up to a metre below a ridge of rock | Bureau of Land Management, public domain | `Talus slopes on West Butte, Sweet Grass Hills (52344207359).jpg` |
| Upright red walls with cracks, on debris about as high as they are | National Park Service, public domain | `View of Fruita and Wingate Cliffs (68d53e63-155d-451f-6766-417501c32cd4).jpg` |
| Layered, overhanging rock beside a path | National Park Service, public domain | `View from Fremont River Trail (14c2d290-d6c4-4795-bce5-7914a099904c).JPG` |
| Chalk cliff with grass up to its edge | Balon Greyjoy, CC0 | `20200905 Seven Sisters-2.jpg` |
| Low sandstone cliffs and a sea stack | Z3lvs, CC0 | `Haystack Rock and the Cape Kiwanda sandstone cliffs from the beach, Pacific City, Oregon.jpg` |
| Rounded granite, cracks 1 to 2 m apart, two hikers | Joshua Tree National Park, public domain | `Tall boulder and hikers on Willow Hole trail (49794892786).jpg` |
| Limestone pavement from above | Northernhenge, CC0 | `Orton Scar Limestone Pavement.jpg` |

**Elevation at 0.5 and 1 m,** read once and kept outside the repository: Datenquelle: LGL, www.lgl-bw.de, [dl-de/by-2-0](https://www.govdata.de/dl-de/by-2-0) · ©swisstopo, [swissALTI3D](https://www.swisstopo.admin.ch/en/terms-of-use-free-geodata-and-geoservices) · Credit: U.S. Geological Survey, 3DEP, Zion, public domain · Crown copyright Orkney Islands Council © Crown copyright and database right (2023), under the Open Government Licence v3 by its [registry](https://registry.opendata.aws/scottish-lidar/).

## Targets for W5h

Ranges are [A], around the measured values.

| What | Real | Target | Checked by |
| --- | --- | --- | --- |
| Slope at 40 m over slope at 2,560 m, relief 150 to 1,200 m | 3.0 | 2.4 to 3.6 | Property over Seeds |
| Slope at 40 m, relief 400 to 1,000 m | 27% | 22 to 33% | the same |
| Land over 30 degrees there, at 40 m | 10% | 5 to 15% | the same |
| Rough at 64, 16 and 4 m on rock leaning 28 to 38 degrees | 10, 3.9, 1.3 m | within a third, at 4 m within a half | the same, on windows of 256 m |
| Rough at 64 and 16 m under soil, 18 to 28 degrees | 5.4, 1.1 m | within a third | the same |
| Share over 60 degrees at 1 m, slopes of 28 to 38 degrees | 4 to 5% | 2 to 8% | the same |
| Height of single walls | half under 4 m, a tenth over 22 m | half under 6 m, a tenth over 12 m | the same |
| Level land (0 to 8 degrees), rough at 16 m | 0.24 m | under 0.5 m | the same |
