# Worlds results: wind and rain

What W4b of the [Worlds phase](worlds.md) built and measured. The design is in [climate-and-weather.md](../design/climate-and-weather.md#wind-and-rain), the brief in [worlds-sessions-bake.md](worlds-sessions-bake.md#w4b-wind-and-rain).

**Revised on 2026-12-26,** between W5b and W5c, when our rain was set beside measured rain and the maintainer said yes to better rules. Numbers here are the revised rules'; "first" are those of W4b.

**The maintainer on the before and after pictures of the revised rules, 2026-12-26:** "Yes, approved."

## Against the brief

| Done when | Result |
| --- | --- |
| On `Temperate` rain by latitude has its peak near the equator, lows in the subtropics and a second peak beyond | On each of the nine Seeds, in bands of 10°: 1.7 to 2.1 m in the wettest, near the equator, 0.51 to 0.90 m in the driest, between 20 and 40°, and 0.88 to 1.25 m between 40 and 60° |
| The lee of a test ridge gets less than its windward side | Hills of 600 m on islands at 13 and 47°, both hemispheres: 1.4 to 1.5 times the rain of the same island without hills on the side the wind comes from, 0.7 times behind them |
| Mean land runoff within a factor of two of 0.27 m a year | 0.28 to 0.52 m on the nine Seeds; Seed 47, with much land at the equator, has the most |
| No cube edge shows | None seen. On a body that is all sea the steps over faces' edges are those of the rain's mean over latitude, within 20% (test). Over hills there was [a faint one](#the-cubes-edges), mended since |

**Faults planted in the new rules:** no lean, a lean to the north alone, coasts or an equator that don't cool, narrow seas and islands that do, islands that cool the equator, a table that forgets what lies over the date line, weak storms. Each makes a quick test fail.

## Against Earth

Earth's ground (ETOPO 2022) in our cells of 256 a face, with W4a's temperatures. Rain in mm a year in boxes of 2.5°, against measured rain, 1991 to 2020 (GPCP data provided by the NOAA PSL, Boulder, Colorado, USA, from their website at <https://psl.noaa.gov>).

| | Earth | First | Now | | Earth | First | Now |
| --- | --- | --- | --- | --- | --- | --- | --- |
| **Whole body** | 983 | 1,039 | 1,068 | Sahara | 40 | 173 | 196 |
| **Land** | 791 | 643 | 721 | Arabia | 99 | 862 | 855 |
| 3° S to 3° N | 1,463 | 2,713 | 2,071 | Australia's inside | 301 | 157 | 299 |
| Wettest belt | 2,218 at 6° N | 2,714 at 1° S | 2,328 at 6° N | Inner Asia | 172 | 148 | 210 |
| 35 to 45° N | 990 | 726 | 827 | Siberia | 526 | 283 | 471 |
| 45 to 55° N | 909 | 756 | 868 | Western Europe | 988 | 746 | 808 |
| 58 to 65° N | 780 | 542 | 768 | Eastern US | 1,345 | 1,350 | 1,172 |
| 45 to 55° S | 1,064 | 1,093 | 1,219 | Western US, inland | 344 | 282 | 446 |
| Driest, north and south | 24°, 21° | 29°, 31° | 29°, 24° | India | 1,184 | 429 | 937 |
| Eastern Pacific, 5 to 20° S | 121 | 1,319 | 307 | China's south | 1,535 | 1,025 | 929 |
| Eastern South Atlantic | 62 | 1,109 | 330 | Amazon | 2,440 | 1,861 | 1,460 |
| Indonesia | 2,294 | 2,497 | 2,348 | Congo | 1,752 | 1,648 | 1,287 |
| Indian Ocean | 2,177 | 2,671 | 1,809 | Chile's south coast | 1,375 | 1,231 | 1,794 |

| How many times as wet | Earth | First | Now | Nine bodies, first | Nine bodies, now |
| --- | --- | --- | --- | --- | --- |
| East over west coast, 15 to 35° | 2.7 | 4.5 | 2.3 | 2.9 to 13.4 | 1.7 to 4.7 |
| Windward side over lee, 0 to 25° | 1.7 | 2.3 | 2.8 | 3.1 (middle) | 3.0 (middle) |
| Windward side over lee, 35 to 60° | 2.3 | 3.7 | 3.9 | 2.2 (middle) | 1.9 (middle) |

Box by box the correlation is 0.71, first 0.66. Runoff from land is 350 mm, first 284, on Earth some 310 [A].

- **What the fit is worth.** The constants were searched for on cells of 64 a face, against most of these numbers and four of the nine bodies, then rounded. So this shows how well one set of rules can do, not a prediction. Boxes of 280 km don't show how wet slopes are: the first search left slopes with hardly any rain of their own, and only the test with hills told.
- **What it cost.** The Amazon and the Congo have less rain than first, as the belt that made them wet was too wet around the whole body. The Sahara has a little more. More rain for the forests would put more water in the rivers of bodies like Seed 47 than the brief allows.

## Other bodies

| Body, Seed 47, cells of 64 a face | Mean rain, first | Now | Wettest cell now |
| --- | --- | --- | --- |
| `Temperate` | 1.03 m | 1.07 m | 5 m |
| All sea | 1.18 m | 1.42 m | 3 m |
| `Frozen` | 1 mm | 1 mm | – |
| 20% sea; 1% | 0.62; 0.09 m | 0.53; 0.03 m | 6; 1 m |
| Radius 560 km; 20; 30,000 | 2.2; 2.2; 1.6 m | 2.2; 2.2; 1.7 m | 9; 6; 9 m |
| Day of 8 hours; 100 | 1.9; 1.0 m | 1.9; 1.1 m | 12; 4 m |
| Tilt 0; 60; 85° | 1.1; 0.81; 0.86 m | 1.2; 0.81; 0.84 m | 5; 5; 7 m |
| 67 °C, 5,000 W/m² | 7.9 m | 7.9 m | 30 m |

- **A small sea waters its body less:** 1% of sea gives a third of what it gave, as dry air no longer rains. `Rainfall` sets more.
- **Days.** With 8 hours the belts are narrower and there are five; with 100 hours one belt is left, wet round the equator and dry at the poles.
- **A puddle for a sea** takes long: under the first rules a season with less than 0.1% of sea could need all 40 corrections, up to some 7 s on one thread at 256². On 64² cells 0.1% now needs up to 22 and is as exact as any map. Only a Recipe that asks for it meets that, as a derived sea covers at least 2%.
- **`Rainfall` on a very cold body** falls on few slopes: with 2 m asked at −109 °C the wettest cell had 91 m (first rules). It now stops at [a ceiling](#a-ceiling).
- **Small bodies** have Earth's heights on shorter slopes. The air sees heights as means over 80 km, on any body.

## A ceiling

A long test in the night of 2026-12-26 to 27 baked 11,128 bodies: a third from a Seed and a radius alone, half of these with an orbit, the others with every value of the Recipe drawn from its whole range. The rain was looked at on 10,199 of them, 4,897 with rain. **48 had cells with over 200 m a year,** one 1,760 m, as the whole map was multiplied until its mean was what was asked. Most of them are cold: such air holds little water, and rains it out in few places.

| Wettest cell | From a Seed alone (1,905 with rain) | Drawn (2,992 with rain) |
| --- | --- | --- |
| Middle; 99 of 100 below; highest | 7.5; 17; 21.5 m | 9.3; 231; 1,760 m |
| Over 12 times the mean | 3% | 31% |

**Now no cell gets more than 12 times the mean, or 30 m where that is more** (`RainStage.CeilingAt`). 12 times is what Earth's wettest places have. The 30 m are for dry bodies, whose few wet coasts lie far above 12 times next to nothing, and to leave bodies from a Seed alone as they are. It is a guard against runaway cells, not a claim about real climates: with 15 m asked a cell may still get 180.

- **None of the 1,905 changed by a bit,** any layer, shape and coarse map. The closest is the rain that erosion works with, on ground not yet worn: 27.7 m.
- **397 drawn bodies go over it.** The mean stayed on each of them, and the highest is 180 m, for 15 m asked. What is taken off hardly shows elsewhere: with 25 m, which was tried first, the other cells got 1.0006 times their rain in the middle and 2.5 times at most.
- **`RainFactor` counts for the report.** It named only a `Rainfall` beyond the light. Of 353 bodies with rain and a factor over 1 but no `Rainfall`, 157 get more than their light can lift. `Check` now works out how much a body has by itself on 16 cells a face, and was right on all 353. That takes some 60 ms, 0.9 s at worst, and only with such a factor.

## The cube's edges

Counting Surface Classes showed a seam that no map shows (2026-12-28). On land rain stepped 1.41 times as far over a face's edge as one to three cells beside it, and 1.83 times in the outer sixths of an edge, near the cube's corners. An all-sea body has no hills and couldn't show it. Cells lean towards the corners, the other way beyond an edge, and two things hung on how they lie:

- **The climb was counted side by side.** Wind along a slope climbed over one side of a cell and fell over the next, so rain fell where the air doesn't rise, the more the cells lean. Now a cell has one slope, fitted to all its neighbours, and its air climbs or falls.
- **The ground under the air was evened out by means of the four neighbours,** which reach further along a leaning cell's longer diagonal. Now it takes the weights of the mixing, which are even in every direction.

The same hills turned by 45° about the poles, so that each lies on other cells, say how much hangs on the cells, and are the test:

| | Rain on land differs (4 grounds) | Step near the corners (16 bodies) |
| --- | --- | --- |
| Before | 18 to 22% | 1.83 |
| Climb mended alone | 10 to 11% | 1.10 |
| Smoothing mended alone | 15 to 19% | 1.19 |
| Both | 2.2 to 2.5% | 0.84 |

Without any climb and fall there was no seam, so carrying and mixing the air never had one.

16 bodies from a Seed alone, cells of 256 a face:

| | Before | Now |
| --- | --- | --- |
| Step over an edge against beside it, all; near corners | 1.41; 1.83 | 0.92; 0.84 |
| The same for heights | 0.96; 0.94 | 0.97; 0.95 |
| Mean rain, all; land | 1.020; 0.801 m | 1.019; 0.786 m |
| Land with under 0.25 m | 17.8% | 19.6% |
| Wettest cell, mean of the bodies | 6.1 m | 7.1 m |
| Runoff from land | 0.371 m | 0.366 m |
| Mean height of land | 463 m | 475 m |

No Surface Class covers over 0.7 points more or less of the land. Slopes that lie along the wind lose the rain they shouldn't have had, so there is a little more dry land.

**The ground changes with it, much in mountains,** as the rain is worked out again for the rivers that shape the ground. Slopes that lost their false rain are worn down less and stay higher. Heights on land, coarse maps:

| | Median | 95 of 100 | 99 of 100 | Most |
| --- | --- | --- | --- | --- |
| 8 bodies from a Seed alone, old rain against new | 1.6 m | 132 m | 502 m | 5,054 m |
| Giant Mountains of the sample, old against new | 5.4 m | 234 m | 688 m | 6,952 m |
| For scale: 7 bodies with 1% more rain or less | 0.2 to 0.4 m | 6 to 13 m | 30 to 107 m | 638 to 5,742 m |

- **Land and sea,** the same million places a body: 0.013% of the 8 bodies' land becomes sea, and sea as large as 0.036% of it becomes land. On Giant Mountains it is 0.024% and 0.031%. No cell of the coarse map changes sides; shores move within one.
- **Single peaks** hardly come or go: of 367 cells that stood over 500 m above all their neighbours 6 vanished, and 18 appeared.
- **The ground doesn't hang on very little,** but for a few cells: with 1% more rain or less 0 to 10 of a body's cells move by over 1 km. **Known limit:** a cell at the coast keeps its full height until a large river comes out there, and is cut down then, so a mountain at the shore stands or falls by a threshold (`Erosion`). The new rain switched 60 to 74 such cells of an ordinary body by over 200 m. They are 8% of the cells there that moved by over 1 km, and 11% on Giant Mountains; the rest got more or less water, or another way down.

**The maintainer, 2026-12-28,** asked with maps before and after "May coasts and rivers move as little as the rain map shows?": "Yes, that's fine". Then, with the heights above and pictures of six first views, "May the rain fix go in as it is, with view D for Giant Mountains?": "Yes, with D". D is Seed 8, before it was 4: with the new rain the old Seed's first landing looked up a bare slope. The numbers of Giant Mountains above are of Seed 4.

## Cost

On the main machine, 4 threads: `body-rain` takes 41 ms at 64² and 440 ms at 256²; on one thread 1.4 s. W0a expected 0.2 to 0.35 s. A body like Earth needs 5 to 8 corrections a season, hot or very dry ones more. It uses about 140 MB while it runs. Two layers take 8 bytes a cell. **The laptop decides** and has not measured it yet ([what it owes](worlds-order.md#the-laptop)).

**Slow bodies:** of the 11,128 bodies of [the long test](#a-ceiling), on 45 the rain took over 7 s of one thread beside 13 busy ones, 19 s at worst and 11 s alone; none of the 45 is from a Seed alone. 22 of them ask for 27 °C or more, or for less than 15% of sea. One was looked at closer, all sea with a tilt of 90° and 2.8 times the contrast: on 16² cells it runs into the limit of 40 corrections in each of its eight seasons. Whether the others do too isn't known.

The mend of [the cube's edges](#the-cubes-edges) adds 0.1 s on one thread at 256², and 0.2 s on a small body, whose ground is evened out over more cells.

The revised rules take 9% longer at 64² (101 instead of 93 ms on one thread, Seed 47), as the table of cool seas has one size for all maps, and as long as before at 256², within what repeated runs differ by.

## The look

Deserts reach out over the seas west of continents. The wet belt narrows and splits before them, and is one belt in the west of a sea. The far north and south are wetter. Weak spots:

- **No monsoon:** Arabia gets nearly nine times its rain, and coasts within 15° of the equator are wetter in the east, where Earth's are wetter in the west.
- **Rainforests inside continents** get some two thirds of their rain.
- **Lee sides** are drier than Earth's.
- **The wettest cell** of a Seed has 7 m a year, first 12 m; Earth's wettest places have about 12.
- Over wide seas the belts are still as straight as parallels.
