# Worlds results: wind and rain

What W4b of the [Worlds phase](worlds.md) built and measured. The design is in [climate-and-weather.md](../design/climate-and-weather.md#wind-and-rain), the brief in [worlds-sessions-bake.md](worlds-sessions-bake.md#w4b-wind-and-rain).

## Against the brief

| Done when | Result |
| --- | --- |
| On `Temperate` rain by latitude has its peak near the equator, lows in the subtropics and a second peak beyond | On each of the nine Seeds: 2.0 to 2.4 m at the equator, 0.56 to 0.67 m in the driest band of 10°, between 20 and 40°, and 0.75 to 1.14 m between 40 and 60° |
| The lee of a test ridge gets less than its windward side | Hills of 600 m on islands at 13 and 47°, both hemispheres: 1.4 to 1.6 times the rain of the same island without hills on the side the wind comes from, about 0.4 times behind them |
| Mean land runoff within a factor of two of 0.27 m a year | 0.28 to 0.43 m on the nine Seeds |
| No cube edge shows | None seen on the nine Seeds or on thirteen odd bodies; on a body that is all sea the steps over faces' edges are as large as those beside them |

**Tests against the model turned wrong:** highs reversed or missing, winds reversed, no lift, no exchange over corners, no crest, too few corrections. Each makes at least one test fail.

## Against Earth

Earth's ground (ETOPO 2022) in our cells of 256 a face, with W4a's temperatures. Rain in mm a year; the measured numbers are rounded from climate literature [A], not from a data set.

| | Earth | Model | | Earth | Model |
| --- | --- | --- | --- | --- | --- |
| **Whole body** | 1,000 | 1,039 | South-east Asia | 2,700 | 2,520 |
| **Land** | 782 | 642 | Inner Asia | 180 | 256 |
| **Runoff from land** | 308 | 284 | Western Europe | 800 | 847 |
| Sahara | 20 | 179 | Eastern US | 1,150 | 1,102 |
| Amazon | 2,300 | 1,967 | Western US, inland | 250 | 300 |
| Congo | 1,700 | 1,708 | Southern Africa's west | 150 | 268 |
| Australia's inside | 270 | 242 | Southern Africa's east | 700 | 1,566 |
| Siberia | 450 | 269 | Arabia | 70 | 558 |
| Eastern Patagonia | 200 | 133 | East Antarctica | 60 | 66 |
| Chile's south coast | 2,500 | 1,443 | China's south | 1,300 | 877 |
| India | 1,100 | 402 | **Rise from the sea** | 1,245 | 1,320 |

The constants were fitted to these numbers and to rain by latitude, on cells of 64 a face, then rounded by hand. So this shows how well one set of rules can do, not a prediction.

## Other bodies

| Body, Seed 47 | Mean rain | Wettest cell |
| --- | --- | --- |
| `Temperate` | 1.04 m | 11 m |
| All sea | 1.18 m | 3 m |
| `Frozen` | 1 mm | – |
| 20% sea; 1%; 0.1% | 0.63; 0.12; 0.05 m | 23; 1.6; 0.6 m |
| Radius 3,390 km; 1,737; 560, half sea | 1.8; 2.2; 1.6 m | 10; 12; 14 m |
| 67 °C, 70% sea, 5,000 W/m², tilt 60°, contrast and seasons three times | 7.7 m | 48 m |

- **Days.** With 8 hours the belts are narrower and there are five; with 100 hours one belt is left, wet round the equator and dry at the poles.
- **A small sea** is limited by the light that falls on it: 1% of sea waters a body with 0.09 m a year.
- **A puddle for a sea** takes long: under 0.1% of sea a season can need all 40 corrections, up to some 7 s on one thread at 256². Only a Recipe that asks for it meets that, as a derived sea covers at least 2%. The map is as exact as any.
- **`Rainfall` on a very cold body** with thin air falls on few slopes: with 2 m asked at −109 °C the wettest cell had 91 m. It is what was asked for, and the report names it only without a sea or beyond the light.
- **Small bodies** have Earth's heights on shorter slopes. The air sees heights as means over 80 km, on any body; counted in cells instead, a moon of 560 km had 95 m of rain in its wettest cell.

## Cost

On the main machine, 4 threads: `body-rain` takes 41 ms at 64² and 440 ms at 256²; on one thread 1.4 s. W0a expected 0.2 to 0.35 s. A body like Earth needs 5 to 8 corrections a season, hot or very dry ones more. It uses about 140 MB while it runs. Two layers take 8 bytes a cell. **The laptop decides** and has not measured it yet ([what it owes](worlds-order.md#the-laptop)).

## The look

Rain with the year's mean wind for the nine Seeds: deserts on west coasts and inland near 30°, wet east coasts, wet slopes and dry lees that follow the arrows. Weak spots:

- **No monsoon:** India's coast gets a third of its rain, Arabia and the Sahara's south too much. West coasts beyond 40° are too dry, such as Chile's.
- **Very wet slopes:** 7 to 16 m a year in the wettest cell of a Seed, under the trades on high coasts. Earth's wettest places have about 12.
- Over wide seas the belts are as straight as parallels, and where the westerlies end, near 57°, rain has a faint shelf of 1% that a close look finds as a line.
