# Real land: how steep, how high, and how it lies

Researched 2026-12-24 for W3a (plates), W5b and W5c (erosion). Answers [#389](https://github.com/ShyRed/CaelithasEngine/issues/389) and gives [#386](https://github.com/ShyRed/CaelithasEngine/issues/386) its limit. Method, boxes, papers and photographs: [real-land-sources.md](real-land-sources.md).

Tags: [E] measured here on elevation data, [S] read in the source, [B] read in the paper's abstract or a quote of it, [C] worked out from these, [A] our judgement.

## Findings

- **W0b's 0.4 to 0.9% lies within Earth's range, on five of seven bodies below its mean.** Earth's land has a mean slope of 0.85% on the same cells by the same formula, a typical region 0.61% [E]. W0b's middle body has 0.66% [C].
- **The calmer variant with 40% of the slope is too flat for a whole body.** 43% is what Earth keeps when the cells grow from 10 to 39 km [C], so it had the slope of a coarse map. Single regions that flat are common: a quarter of Earth's have under 0.30%.
- **One mean says little.** Regions of Earth run from 0.13 to 3.5%, and one kind of land from another by a factor of 25. A world needs that spread more than the right mean.
- **Dryness alone doesn't make ground kilometres higher.** By box, desert mountains have mean slopes of 0.7 to 3.3%, between worn and young mountains elsewhere (0.5 to 5.1%) [E]. Growth of 3.1 to 7.7 km has no match on Earth, whose most is 2.7 km [E].
- **Most land is low and gentle.** Half lies under 374 m, and only 8% has 1,000 m of relief within 2 cells [E].

## Slope and cell size

ETOPO 2022, averaged into the engine's own cube-sphere cells. "10 km" is 1024² a face and "39 km" 256², as in W0b: their sides are 9.0 and 36.0 km by mean area. Slope is W0b's: the tilt of the ground through a cell's four neighbours, so over two cells. Land without Antarctica, Greenland, the largest lakes and the cells at the coast; with the coast cells the mean is 0.86%. All [E].

| Cells a face | Side | Mean | Half under | 90% under | 99% under | Relief within 2 cells: half / 90% / 99% under |
| --- | --- | --- | --- | --- | --- | --- |
| 2048² | 4.5 km | 1.32% | 0.46% | 3.6% | 10.8% | 111 / 741 / 1,789 m |
| **1024²** | **9.0 km** | **0.85%** | **0.33%** | **2.3%** | **6.6%** | **160 / 919 / 2,207 m** |
| 512² | 18.0 km | 0.55% | 0.24% | 1.4% | 4.2% | 238 / 1,126 / 2,811 m |
| **256²** | **36.0 km** | **0.36%** | **0.17%** | **0.9%** | **2.8%** | **353 / 1,400 / 3,506 m** |
| 128² | 72.0 km | 0.24% | 0.12% | 0.6% | 1.8% | 526 / 1,841 / 4,312 m |

- **The mean falls with the cell's side to the power −0.6**, the middle value to −0.47 [E]. That coarser grids give lower slopes is known (Zhang et al. 1999 [B]); no published mean at 10 km was found.
- **Steepest way down to one of eight neighbours**, what stream power works with: mean 0.92% at 10 km and 0.39% at 39 km, at most 28% and 8% [E].
- **One height per cell instead of its mean** gives 1.01% and 0.45% [E]. A generator that samples points should be about a fifth steeper than one that averages.

**Mars and the Moon** on cells of the same 9 and 36 km, whole body, no water today [E]:

| Body | Mean slope, 9 km | Half / 90% / 99% under | Mean slope, 36 km | Heights, 1 to 99% of the area |
| --- | --- | --- | --- | --- |
| Mars (MOLA) | 1.40% | 0.62 / 3.5 / 10.6% | 0.67% | −6.1 to 6.7 km; north of 30° N the middle is 4.8 km lower |
| Moon (LOLA) | 4.75% | 3.3 / 11.5 / 19.3% | 1.73% | −5.1 to 6.1 km |

## By kind of land

64 boxes on the map, named with their coordinates in the companion. Age and climate aren't kept apart: some young mountains are dry, and some desert mountains are old. First the lowest and highest box mean, then all cells of the kind together. Cells of 10 km, last column 39 km [E].

| Kind | Mean slope of a box | All: mean | Half / 90% / 99% under | Relief within 2 cells: half / 90% under | Highest cell | Mean at 39 km |
| --- | --- | --- | --- | --- | --- | --- |
| Young mountains (12) | 2.0 to 5.1% | 3.5% | 2.9 / 7.5 / 12.2% | 1,321 / 2,510 m | 6,572 m | 1.46% |
| Worn mountains (9) | 0.5 to 1.8% | 0.93% | 0.57 / 2.2 / 4.7% | 308 / 806 m | 2,180 m | 0.36% |
| Plateaus (8) | 0.4 to 2.7% | 1.31% | 0.80 / 3.1 / 6.6% | 379 / 1,110 m | 6,073 m | 0.46% |
| Plains (8) | 0.04 to 0.29% | 0.14% | 0.10 / 0.31 / 0.63% | 46 / 114 m | 1,510 m | 0.07% |
| Flat deserts (7) | 0.07 to 0.21% | 0.16% | 0.12 / 0.32 / 0.73% | 61 / 126 m | 1,680 m | 0.10% |
| Desert mountains (11) | 0.7 to 3.3% | 1.59% | 1.0 / 3.7 / 7.7% | 528 / 1,393 m | 6,204 m | 0.74% |
| Rifts (5) | 1.4 to 2.5% | 1.72% | 1.2 / 3.9 / 7.6% | 594 / 1,324 m | 4,196 m | 0.70% |
| Island arcs (4) | 1.9 to 2.2% | 2.08% | 1.7 / 4.4 / 7.6% | 823 / 1,467 m | 2,931 m | 0.76% |

**Coasts:** ground 15 to 30 km from the sea has a mean slope of 1.09% and half of it under 0.56%, a little steeper than inland; 90% of it lies under 562 m [E].

## The answer to #389

| | Mean slope at 10 km cells |
| --- | --- |
| W0b's regions, mean of a body, seven bodies | 0.43 to 0.93%, the middle one 0.66% |
| W0b's single places | 0.1 to 2.3% |
| Earth, all land | 0.85% |
| Earth, 88 squares of W0b's size, at least half inland land: least, a quarter under, half under, three quarters under, most | 0.13, 0.30, 0.61, 1.20, 3.47% |
| W0b with the coarse-slopes rule on | about 40% of the first row |

W0b lies inside Earth's range, and rather low in it. Its five places a body weren't drawn at random: one is the steepest edge, and without it the middle body has about 0.45% [C]. It recorded means only, so whether its slopes spread like Earth's is **open**. On Earth the steepest tenth starts at seven times the middle slope [C]. Hardness stays W5b's choice.

The straight valleys at 45 degrees that the issue also names can't be judged from averaged heights. They are W5a's research.

## Peaks above the coarse map (#386)

How far 10 km cells stand above the 39 km map, read through W0b's smoothing [E]:

| Land | 99% of cells under | Highest |
| --- | --- | --- |
| All | 575 m, up or down | 2,710 m, dry Andes (29.0° S, 67.8° W) |
| Young mountains | 1,013 m | 2,354 m, Himalaya |
| Desert mountains | 661 m | 1,777 m, western Kunlun |
| Island arcs | 903 m | 2,009 m |
| Plains and flat deserts | 47 and 55 m | 232 and 233 m |

218 of 1.58 million cells (0.014%) stand more than 1.4 km above it, 238 differ by more than that up or down, and the lowest lies 1,729 m below. So 1.4 km fits all but one cell in 7,000, but not as a cap: single volcanoes and range fronts pass it.

**Not quite W0b's measure.** W0b compared with the coarse map plus fine noise, before erosion, and its coarse map came from its own erosion instead of an average. So its 3.1 to 7.7 km don't compare to the metre, only to the kilometre. W5c should measure as here. After averaging, Earth's highest cell is 6,572 m at 10 km and 6,044 m at 39 km.

## Continents and ranges from above

- **Two levels.** Land is 29.3% of the surface, and about 5% is sea shallower than 200 m. Between 200 m and 3 km deep lies only 12.2%, from 3 to 6 km 52.8%. In steps of 100 m the peaks are at 0 to 100 m and at −4,400 to −4,300 m [E].
- **Heights of land** without ice sheets: 10% under 60 m, half under 374, 90% under 1,454, 99% under 4,701; mean 651 m [E].
- **Unequal continents.** Five land masses have over 1 million km²: 80, 39, 14, 7.6 and 2.2. The first holds 54% of the land. 21 have over 100,000 km² and 228 over 1,000. No place is more than 2,509 km from the sea [E].
- **Unequal plates.** 14 large and 38 small ones. The number above an area A, in steradians, is about 7 A^(−1/3) between 0.002 and 1 [S, Bird 2003]. With 24 plates the smallest would have about 0.025 sr, a hundredth of the Pacific's 2.58 [C].
- **Plate edges:** of 260,487 km, 35% close, 36% open and 28% slide past. Land closing on land is 9%, a sinking sea floor 20% [S, Bird 2003; sums C].
- **Mountain belts.** Rough ground, with 1,000 m of relief within 2 cells of 10 km, covers 8.4% of the land. Its 20 largest joined strips are 36 to 110 km wide (half under 55) and 1,100 to 26,000 km long with all branches (half under 2,200). On the 39 km map ground with 1,500 m covers 8.6%, in strips 90 to 300 km wide (half under 153) [E]. **These aren't the widths of whole mountain belts:** flat valleys and plateaus inside split a strip, and one step alone already marks up to 4 cells.
- **Where they lie.** 14 of the 20 lie within 300 km of the sea on average; the largest, around Tibet, 1,300 km inside [E].
- **High ground is not at the coast.** 16% of the land above 3,000 m lies within 300 km of the sea, against 39% of all land [E].
- **Worn belts** lose their height within 1 to 10 million years in the plain stream-power model, and last far longer in fuller ones (Baldwin et al. 2003 [B]). The Great Smoky Mountains wear down 25 to 30 m in a million years (Matmon et al. 2003 [B]).
- **Shelves.** Half of all coast cells have sea deeper than 200 m within 52 km, a quarter within 21 km, and a tenth only after 399 km. On the eight largest masses the middle is 24 km beside rough ground (600 m of relief) and 99 km elsewhere; on the 39 km map 68 and 168 km [E]. By margin: 31 km where plates close, 88 km where they don't (Harris et al. 2014 [B]).
- **Island arcs** are ribbons about ten times as long as wide. Their volcanoes have no regular spacing (de Brémond d'Ars et al. 1995 [B]).
- **Rifts.** East Africa's western branch: basins 40 to 70 km wide, border faults about 100 km long on alternating sides, shoulders raised 1 to 4 km (Ebinger 1989 [S]).
- **Coastlines.** The count of coast cells grows with fineness to the power D, from 72 to 9 km: southern Chile 1.42, Norway 1.39, Greece 1.32, Britain 1.16, Australia 1.08, Africa 1.04, South Africa 0.96, eastern Brazil 0.93 [E]. Under 1 means the error of the method, about 0.1. From 144 to 36 km it runs from 0.96 to 1.58. Mandelbrot (1967) gives 1.25 for Britain's west, 1.13 for Australia and 1.02 for South Africa [S].
- **Rivers.** Outlets along a straight range are spaced at its half-width divided by 1.9 to 2.2, but not in Nepal's Himalaya (Hovius 1996 [B]). The exponent by which slope falls with drained area has a middle value of 0.425, half of all between 0.225 and 0.575 (Gailleton et al. 2020 [S]). Our solver's 0.5 lies inside.

## What makes a map look real

[A], each resting on a number above or on the photographs.

| # | Real | Gives a generated one away | Checked by |
| --- | --- | --- | --- |
| 1 | Most land low and gentle, steepness gathered in few places | Everything equally hilly | Test: slope of 90% over slope of half, 5 to 9 at 10 km |
| 2 | Two levels, with a steep step between | One hill of heights around sea level | Test: 8 to 18% of the surface from 200 m to 3 km deep |
| 3 | Ranges are long, narrow and lead somewhere | Round blobs of mountains | Test: length over width |
| 4 | A range follows one side of a continent, or lies where two met | A rim round every continent, or a range in every middle | Look |
| 5 | A belt swells, thins and breaks | The same width and height all along the plate edge | Look; spread of width along a belt |
| 6 | Worn ranges far from today's plate edges | All mountains equally fresh | Look (W3b) |
| 7 | Plates and continents of very unequal size, with bent edges | Equal cells with straight edges and three-way corners | Test: largest over smallest plate; look |
| 8 | Ragged coasts in places, smooth ones elsewhere | One roughness everywhere | Test: spread of D |
| 9 | Shelves wide on quiet coasts, narrow beside young ranges | A rim of one width | Test: widths in both places |
| 10 | Valleys branch like trees, meet at sharp angles, and grow downstream | Parallel or 45 degree valleys, dents without a way out | Look; W5a's tests |

## Targets for W3a

For a body with Earth's settings, over many Seeds. A game sets other worlds, so the last column is what must be reachable. Ranges are [A], around the measured values. Shelves, coasts and relief are measured on the coarse map of 256² a face; the first three rows hardly depend on the grid.

| What | Earth | Target | A game can reach |
| --- | --- | --- | --- |
| Peaks of the heights | 0 to 100 m, −4.4 km | land peak −100 to 300 m, sea floor −3.5 to −5 km | one peak: no sea floor or no continents |
| Sea 200 m to 3 km deep, of the surface | 12.2% | 8 to 18% | any |
| Largest land mass, of all land | 54% | 25 to 80% | one continent, or islands only |
| Largest over smallest plate, by area | about 100, if it had 24 plates [C] | 20 or more | equal plates |
| Shelf, middle width | 88 km | 60 to 150 km | 0 to 400 km |
| Shelf on other coasts over that beside belts | 2.5 | 1.7 or more | equal shelves |
| D of coasts, N of 64 to 256 | 0.96 to 1.58 | spread of 0.3 or more between long stretches of one body | smooth or ragged throughout |
| Land with 1,500 m of relief within 2 cells, **after W5b's erosion** | 8.6% | 4 to 15% | 0 to 50% |
| Width of its strips, **after W5b's erosion** | 90 to 300 km | varies by 1.5 or more along each long belt | 0 to 600 km |

## Targets for W5b and W5c

On the same measures, inland. Whole-body means hold for Earth's settings only.

| What | Earth, 39 km (W5b) | Target | Earth, 10 km (W5c) | Target |
| --- | --- | --- | --- | --- |
| Mean slope, all land inland | 0.36% | 0.25 to 0.5% | 0.85% | 0.6 to 1.2% |
| Half of the land under | 0.17% | 0.1 to 0.25% | 0.33% | 0.2 to 0.5% |
| 90% over half | 5.2 | 4 to 8 | 6.9 | 5 to 9 |
| Young belts, mean | 0.6 to 2.2% | the same | 2.0 to 5.1% | the same |
| Worn belts, mean | 0.25 to 0.7% | the same | 0.5 to 1.8% | the same |
| Plains, mean | 0.04 to 0.19% | under 0.2% | 0.04 to 0.29% | under 0.3% |
| Highest cell | 6.0 km | under 7 km | 6.6 km | under 8 km |
| More than 1.4 km above the smoothed coarse map | – | – | 0.014%, at most 2.7 km | under 0.03%, none over 3 km, dry or wet |
| Fine mean slope over coarse | – | – | 2.3 | 1.8 to 3 |

**From orbit** ([#374](https://github.com/ShyRed/CaelithasEngine/issues/374)): at 39 km cells even young mountains lean by only 0.8 degrees on average, and by 2 degrees at 10 km [C]. A coarse map with the right slopes must look flat from orbit without finer ground or shadows. Don't raise its slopes to mend that.
