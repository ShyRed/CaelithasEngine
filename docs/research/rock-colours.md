# Colour of bare rock by climate

Research for the default rock and scree (2026-12-30): `SurfaceClasses.Default` and the sample's `WorldGrounds`. Part of the [Worlds research index](index-worlds.md). Tags: [M] measured by us, [S] read in a source's summary only, [A] our judgement.

## Findings

- **Rock goes by the climate, in brightness more than in hue:** deserts are two to three times as bright as mild land, warm wet land is darkest [M].
- **A desert's rock is brown in the cold too:** red is 1.23 to 1.28 times green in Ladakh and the Kunlun, 1.27 to 1.56 in hot deserts. Bare polar land is greyer, 1.11 to 1.17 [M]. So `dry rock` goes by rain alone, which is a little too brown at a pole; a limit by warmth drew a step across high walls.
- **The red-brown default was redder than all 18 places,** red 1.97 times green against 1.04 to 1.56 [M]. Single walls are as red: Waimea Canyon 1.90 [M].
- **Loose stone is a quarter brighter than its wall,** 1.24 times below Table Rock [M], as on the photographs of [the mountains](../plans/worlds-results-mountains.md#rock-beside-photographs).
- **Why:** where it is warm and wet, black films of cyanobacteria grow on rock; in dry savanna it is ochre ([Büdel 1999](https://doi.org/10.1080/09670269910001736422)) [S]. In deserts clay with iron and manganese covers it ([desert varnish](https://en.wikipedia.org/wiki/Desert_varnish)) [S]. What a rock is made of counts as much, and we have no map of that [A].

## From satellites

MODIS MOD09A1, 8-day surface reflectance at 645, 555 and 469 nm, medians of 25 pixels of 500 m, summer of 2020, for Roraima February, from the [ORNL DAAC web service](https://modis.ornl.gov/data/modis_webservice.html) [M]. One date a place, places chosen by us. Two places in Antarctica's Dry Valleys were left out: snow fills most of their pixels. A pixel holds shade, snow or plants too, most in warm wet land, where bare tops are 1 to 3 km wide.

| Climate | Place | Red | Green | Blue |
| --- | --- | --- | --- | --- |
| Cold | Arrigetch, granite | 0.102 | 0.089 | 0.059 |
| Cold | Dolomites, Sella, pale limestone | 0.229 | 0.215 | 0.152 |
| Cold | Torngat, gneiss | 0.090 | 0.082 | 0.072 |
| Mild | Tuolumne, granite | 0.071 | 0.068 | 0.046 |
| Mild | Cuillin, gabbro | 0.068 | 0.063 | 0.051 |
| Mild | Gredos, granite | 0.137 | 0.120 | 0.078 |
| Desert | Waterpocket Fold | 0.311 | 0.245 | 0.158 |
| Desert | Hoggar, Assekrem | 0.212 | 0.152 | 0.099 |
| Desert | Brandberg, granite | 0.180 | 0.116 | 0.069 |
| Desert | Sinai, granite | 0.246 | 0.157 | 0.104 |
| Desert | Tibesti | 0.207 | 0.156 | 0.105 |
| Cold desert | Ladakh, Zanskar | 0.199 | 0.162 | 0.114 |
| Cold desert | Western Kunlun | 0.209 | 0.164 | 0.109 |
| Polar desert | Nordaustlandet | 0.135 | 0.122 | 0.080 |
| Polar desert | Peary Land | 0.132 | 0.113 | 0.068 |
| Warm and wet | Roraima, sandstone | 0.061 | 0.050 | 0.040 |
| Warm and wet | Kinabalu, granite | 0.051 | 0.042 | 0.026 |
| Warm and wet | Itatiaia, syenite | 0.044 | 0.038 | 0.023 |

Nothing was measured in dry grass land.

## Reference Set

In the reference library under `worlds/green-land-walls/`, fetched 2026-12-30: walls in green land. For the rest, `worlds/mountains/`, `worlds/rocky-ground/` and `worlds/islands/`.

| File | Shows | Author, licence | Source |
| --- | --- | --- | --- |
| waimea | Red slopes in green land, Hawaii | Robert Linsdell, CC BY 2.0 | [Commons](https://commons.wikimedia.org/wiki/File:Waimea_Canyon,_Waimea_(502969)_(16778263628).jpg) |
| danxiashan | Sandstone walls with dark bands over warm wet forest, China | xiquinhosilva, CC BY 2.0 | [Commons](https://commons.wikimedia.org/wiki/File:39002-Danxiashan_(48989060302).jpg) |
| tepuis | Table mountains behind bright haze, Venezuela | Diego Delso, CC BY 3.0 | [Commons](https://commons.wikimedia.org/wiki/File:Tepuis_en_Canaima-Venezuela28.JPG) |
| drakensberg | A long wall over green hills, South Africa | Diriye Amey, CC BY 2.0 | [Commons](https://commons.wikimedia.org/wiki/File:South_Africa_-_Drakensberg_(16261357780).jpg) |
| table-rock | Loose stone below a wall, mild and green, Oregon | Bureau of Land Management, public domain | [Commons](https://commons.wikimedia.org/wiki/File:Below_Table_Rock_(11425331633).jpg) |

## Walls beside the green below them

Linear light, boxes on lit walls [M]. Variation is the standard deviation of brightness over its mean in cells of 1/480 of the picture's width: the photographs don't say their angle, so it compares roughly. The game's own at High, before this change and now.

| | Brightness, green is 1 | Variation |
| --- | --- | --- |
| Table Rock | 0.54 | 43% |
| Drakensberg | 0.66 | 54% |
| Danxiashan, over dark forest | 1.70 | 65% |
| Waimea, a red slope | 0.73 | 49% |
| Desert wall beside its debris, Capitol Reef | 1.41 | 40% |
| One Continent, before and now | 0.53 and 0.59 | 18 and 38% |
| River Country, before and now | 0.89 and 0.85 | 18 and 24% |
| A cold rolled planet's desert, beside its ground | 0.58 and 1.27 | 10 and 38% |

## Used

| Class | Rain, m a year | Red, green, blue | Against its source |
| --- | --- | --- | --- |
| `rock` | 0.6 to 1.5 | 0.082 0.076 0.067 | Hue of Table Rock brought to our meadow's; brightness by the table above |
| `wet rock` | from 1.5 | 0.080 0.064 0.047 | Warmer and more streaked; brighter than the satellites, whose pixels hold woods |
| `ochre rock` | 0.25 to 0.6 | 0.115 0.092 0.066 | Between its neighbours [A] |
| `dry rock` | up to 0.25 | 0.224 0.158 0.098 | The deserts' median is 0.212 0.156 0.104 |
| `cold rock` | below 0 °C from 0.6 m on, and what no other takes | 0.096 0.091 0.085 | Grey as the Arrigetch walls |

## Weak spots

- **River Country's wall is some 30% too bright** beside its grass and varies half as much as a real one. Darker, One Continent's would be too dark.
- **Real walls in wet land have bands and stronger streaks.**
