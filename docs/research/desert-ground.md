# Desert ground

Research for W7c's desert (2026-12-30): how a stony plain and rippled sand look from near and from some way off, in numbers, for [`GroundMaterials`](../../src/CaelithasEngine.Procedural/Textures/GroundMaterials.cs) and the Surface Classes `hot desert`, `cold desert` and `sand`. Tags: [M] measured on the photographs, [V] from a source in our docs, [A] our judgement.

## Reference Set

In the reference library under `worlds/desert/`, fetched 2026-12-30. Focal lengths are 35 mm equivalents from the files.

| File | Shows | Author, licence | Source |
| --- | --- | --- | --- |
| 1-pavement-mojave | Stones packed on fine ground from standing height, a shoe for scale; 66 mm, noon | Wilson44691, public domain | [Commons](https://commons.wikimedia.org/wiki/File:DesertPavementMojave2010.JPG) |
| 2-gibber-plain-boulia | A red stony plain from near by to the horizon, Queensland; 25 mm, noon | John Robert McPherson, CC BY-SA 4.0 | [Commons](https://commons.wikimedia.org/wiki/File:Gibber_plain_Selwyn_Road_Boulia_Central_Western_Queensland_P1080250.jpg) |
| 3-stones-on-sand-homeb | Stones on sand in low sun, sand in the low ground between, Namibia; 25 mm | Ji-Elle, CC BY-SA 4.0 | [Commons](https://commons.wikimedia.org/wiki/File:Paysage_pr%C3%A8s_de_Homeb_(Namibie)_(5).jpg) |
| 4-ripples-footprints-colorado | Dry ripples with footprints for scale, low sun; no focal length | Russ, CC BY 2.0 | [Commons](https://commons.wikimedia.org/wiki/File:Great_dunes_footprints_(16605761608).jpg) |
| 5-ripples-algodones | Dunes with ripples from near to far, California; 24 mm, morning. No scale: with ripples of 10 cm it was taken from about half a metre up | Krzysztof Ziarnek (Kenraiz), CC BY-SA 4.0 | [Commons](https://commons.wikimedia.org/wiki/File:Algodones_Dunes_kz02.jpg) |
| 6-wet-sand-carloway | Wet sand with water in the ripples' troughs, Scotland; for shores | Chmee2, CC BY-SA 3.0 | [Commons](https://commons.wikimedia.org/wiki/File:Beach_near_Carloway_in_summer_2012_(2).JPG) |

## Measured

Variation is the standard deviation of brightness over its mean in linear light, in squares of 0.13 degrees and, in brackets, of 0.5, as in [volcanic ground](volcanic-ground.md#measured). Light and shadow are in it.

| Surface | Variation | Darkest and brightest 5 %, of the mean | Light |
| --- | --- | --- | --- |
| Stony plain, about 2 to 7 m | 44 to 67 % (25 to 35) | 0.1 to 0.3 and 1.8 to 2.3 | Noon |
| The same, 8 to 14 m | 40 % (22) | 0.45 and 1.7 | Noon |
| The same, past 17 m | 20 to 25 % (9 to 10) | 0.7 and 1.4 | Noon |
| Stones on sand, about 2 m | 78 % (50) | 0.24 and 2.5 | Low sun |
| The same, about 4 to 15 m | 49 to 58 % (23 to 34) | 0.3 to 0.4 and 2.0 | Low sun |
| Ripples, nearest | 37 % (31) | 0.56 and 1.7 | Morning |
| Ripples, twice to three times as far | 27 % (14) | 0.66 and 1.5 | Morning |

- **Stones cover about two thirds of the plain** (60 to 68 %, by where the mask cuts). Half of the ground lies under stones wider than 8 mm, a third under wider ones than 12, 8 % than 24, 1 % than 48. The scale comes from the photograph's angle and the shoe, good to some 10 % [A]. In Queensland they are larger, some 3 to 7 cm by eye.
- **They lie side by side,** none on another, large and small mixed, with narrow gaps.
- **Fine ground is 2.7 times as bright as the stones,** their shade included.
- **Ripples lie 8 to 10 cm apart,** against a sole taken as 11 cm wide. In low sun a quarter of the ground is in the shade of their short sides.
- **Crests run on for metres,** wander, and fork or end one at a time.

**Colour** is from satellites, as photographs show none in absolute numbers ([orbit views](orbit-views.md)) [V]: rock desert 0.211, 0.146, 0.090, sand 0.470, 0.326, 0.182, about a fifth of Earth's deserts being sand. Four parts to one give 0.263, 0.182, 0.108: the colour deserts had here before.

## Targets

| What | Target | Checked by |
| --- | --- | --- |
| Mean brightness, linear | Stony plain 0.13 to 0.18, dune 0.32 to 0.37 | `MaterialGeneratorTests` |
| Dust between stones | As much as the Recipe asks for, within 0.08 | `MaterialGeneratorTests` |
| Sand's share of a hot desert | About a fifth | The slice's count |
| Variation at 2 to 7 m | Plain 44 to 67 %, sand 27 to 37 % | The slice's sheet |
| Variation at 17 to 50 m | Plain 20 to 25 % | The slice's sheet |

## Missing

Dry ripples with a known focal length and a scale in one picture, and a cold desert's plain under a free licence.
