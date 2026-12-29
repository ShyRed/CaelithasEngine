# Volcanic ground

Research for W7c's first part (2026-12-29): how lava, old lava and cinder look from near and from some way off, in numbers, for [`GroundMaterials`](../../src/CaelithasEngine.Procedural/Textures/GroundMaterials.cs) and the Surface Classes `lava`, `old lava` and `ash`. Tags: [M] measured on the photographs, [S] read in a source's summary only, [A] our judgement.

## Reference Set

In the reference library under `worlds/lava/`, fetched 2026-12-28. Sizes of things in them are judged by eye.

| File | Shows | Author, licence | Source |
| --- | --- | --- | --- |
| lava_young-near | Ropy lava from standing height at sunset: humps of 1 to 3 m, wrinkled skin, lichen, bushes in the cracks | Craters of the Moon NM&P, public domain | [Commons](https://commons.wikimedia.org/wiki/File:North_Crater_Flow_(36929265721).jpg) |
| lava_young-wide | Red cinder in front, the same flow behind to some hundred metres | The same | [Commons](https://commons.wikimedia.org/wiki/File:North_Crater_Flow_(wide)_(37070833305).jpg) |
| lava_young-trees | A wall of broken lava, ropy slabs and cinder at noon | Mcbobgorge, CC0 | [Commons](https://commons.wikimedia.org/wiki/File:Lava_field_and_limber_pines,_Craters_of_the_Moon,_June_2021.jpg) |
| lava_old-grown | Broken lava some hundred years old under an overcast sky, blocks of 5 to 30 cm, pale lichen | Pseudopanax, public domain | [Commons](https://commons.wikimedia.org/wiki/File:Scoria_and_vegetation_on_Rangitoto_Island.jpg) |
| lava_cinder-near | Cinder from a metre up: grains of 1 to 5 cm, black and red-brown | NPS, public domain | [Commons](https://commons.wikimedia.org/wiki/File:A_surprising_number_of_flowers_bloom_on_the_cinder_slopes_of_the_park_each_spring._(969cd617-2192-4d4f-8d83-5c04c111c1cf).jpg) |
| lava_cinder-flank | The smooth flank of a cinder field, without a stone | Balon Greyjoy, CC0 | [Commons](https://commons.wikimedia.org/wiki/File:Cinder_Field_with_Valley_on_Llaima_Volcano.jpg) |
| lava_ash-grains | Four fresh grains on a grey sheet, without a scale | ScoriaPumice, CC0 | [Commons](https://commons.wikimedia.org/wiki/File:Lapilli_sized_scoria_from_the_January_12,_2020_eruption_of_Taal_volcano.jpg) |

## Measured

Boxes in the pictures brought to 2,000 pixels' width, in linear light [M]. **Variation** is the standard deviation of brightness over its mean, in squares of 4 pixels and, in brackets, of 16. Light and shadow are in it, so it compares with a lit picture of ours, not with a colour map. Brightness compares only within one photograph.

| Surface | Variation | Darkest and brightest 5 %, of the mean | Red and blue, of green | Light |
| --- | --- | --- | --- | --- |
| Ropy lava, 1.5 to 6 m | 75 to 81 % (55) | 0.11 and 2.9 | 1.03 and 1.10 | Low sun |
| Ropy slabs | 55 % (30) | 0.11 and 2.2 | 1.03 and 1.00 | Noon |
| The flow at 40 to 100 m | 62 % (41) | 0.18 and 2.5 | 1.26 and 0.92 | Low sun |
| The flow past 200 m | 45 % (25) | 0.32 and 2.1 | 1.24 and 0.96 | Low sun |
| Wall of broken lava | 77 % (52) | 0.17 and 3.1 | 1.13 and 0.97 | Noon |
| Old broken lava, 2 to 6 m | 78 to 103 % (44 to 65) | 0.06 and 3.6 | 1.17 and 0.68 | Overcast |
| Old broken lava, 10 to 15 m | 62 % (39) | 0.10 and 2.8 | 1.16 and 0.63 | Overcast |
| Cinder, 1 m | 105 to 110 % (70) | 0.03 and 3.4 | 1.49 and 0.70 | Sun |
| Cinder, some 5 to 15 m | 35 to 40 % (27) | 0.4 and 2.0 | 1.14 and 0.90 | Noon |
| Red cinder, 1 to 10 m | 58 to 65 % (28 to 42) | 0.3 and 2.5 | 1.6 to 2.15 and 0.9 | Low sun |
| Flank of cinder, 20 to 40 m | 22 % (21) | 0.72 and 1.44 | 1.26 and 0.63 | Sun |

- **Lava isn't smooth paint at any distance:** past 200 m its brightness still varies by 45 %. A flank of cinder is nearly even, so the two must not be alike.
- **Lava some hundred years old isn't black:** grey, or dark brown with pale lichen on top. Only fresh grains are black.
- **Black and red-brown cinder lie side by side,** grain by grain.
- **Plants begin at a sharp edge** or stand singly in cracks.
- **How dark, in absolute numbers, no photograph says.** Etna's flows under 50 years old reflect 5 to 10 %, those of 200 to 400 years 13 to 18 %, in the near infrared ([LPSC 2023, 2480](https://www.hou.usra.edu/meetings/lpsc2023/pdf/2480.pdf)) [S]. We found no numbers for visible light. In the noon photograph the broken wall is 0.4 times and the ropy slab 0.9 times as bright as the cinder [M].

## Targets

| What | Target | Checked by |
| --- | --- | --- |
| Mean colour, linear | Ropy lava 0.035 to 0.075, broken lava 0.025 to 0.060, cinder 0.030 to 0.070 [A] | `MaterialGeneratorTests` |
| Colour | Ropy lava grey, cinder with red-brown grains | `MaterialGeneratorTests` |
| Sizes | Humps about 1 m, wrinkles 4 to 11 cm; blocks 9 to 48 cm; grains 1 to 5 cm | The Recipes' own numbers |
| Variation near by | Lava 55 to 100 %, cinder 35 to 65 % | The slice's sheet |
| Variation at 50 m | Lava about 60 %, a flank of cinder about 20 % | The slice's sheet |

## Missing

Fresh lava in daylight, and clinkery lava from close by under a free licence.
