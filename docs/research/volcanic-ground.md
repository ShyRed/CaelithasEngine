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

Boxes in the photographs, in linear light [M]. **Variation** is the standard deviation of brightness over its mean, in squares of 0.13 degrees and, in brackets, of 0.5, by each photograph's focal length: about 4 and 16 pixels of a game picture 1,920 wide. So pictures of any size compare. Light and shadow are in it: it compares with a lit picture of ours, not with a colour map. Brightness compares only within one photograph.

| Surface | Variation | Darkest and brightest 5 %, of the mean | Red and blue, of green | Light |
| --- | --- | --- | --- | --- |
| Ropy lava, 1.5 to 6 m | 76 to 82 % (57 to 60) | 0.15 and 2.7 | 1.03 and 1.09 | Low sun |
| Ropy lava, 10 to 20 m | 71 % (56) | 0.21 and 2.5 | 1.30 and 0.93 | Low sun |
| Ropy slabs | 46 % (24) | 0.24 and 1.7 | 1.03 and 1.00 | Noon |
| The flow at 40 to 100 m | 63 % (43) | 0.24 and 2.2 | 1.25 and 0.91 | Low sun |
| The flow past 200 m | 47 % (30) | 0.39 and 1.9 | 1.24 and 0.96 | Low sun |
| Wall of broken lava | 67 % (46) | 0.21 and 2.2 | 1.13 and 0.97 | Noon |
| Old broken lava, 2 to 6 m | 63 to 88 % (33 to 52) | 0.10 to 0.19 and 2.5 | 1.17 and 0.70 | Overcast |
| Old broken lava, 10 to 15 m | 51 % (33) | 0.33 and 2.0 | 1.15 and 0.64 | Overcast |
| Cinder, 1 m | 92 to 99 % (58 to 61) | 0.04 and 2.8 | 1.49 and 0.70 | Sun |
| Cinder, some 5 to 15 m | 33 to 36 % (22 to 26) | 0.7 and 1.7 | 1.14 and 0.90 | Noon |
| Red cinder, 1 to 10 m | 62 to 69 % (30 to 44) | 0.4 and 2.2 | 1.6 to 2.15 and 0.9 | Low sun |
| Flank of cinder, 5 to 40 m | 13 to 23 % (10 to 21) | 0.8 and 1.3 | 1.3 and 0.5 | Sun |

- **Lava isn't smooth paint at any distance:** past 200 m its brightness still varies by 47 %. A flank of cinder is nearly even, so the two must not be alike.
- **Lava some hundred years old isn't black:** grey, or dark brown with pale lichen on top. Only fresh grains are black.
- **Black and red-brown cinder lie side by side,** grain by grain.
- **Plants begin at a sharp edge** or stand singly in cracks.
- **How dark, in absolute numbers, no photograph says.** Etna's flows under 50 years old reflect 5 to 10 %, those of 200 to 400 years 13 to 18 %, in the near infrared ([LPSC 2023, 2480](https://www.hou.usra.edu/meetings/lpsc2023/pdf/2480.pdf)) [S]. We found no numbers for visible light. In the noon photograph the broken wall is 0.4 times and the ropy slab 0.9 times as bright as the cinder [M].

## Targets

| What | Target | Checked by |
| --- | --- | --- |
| Mean colour, linear | Ropy lava as bright as cinder, broken lava 0.025 to 0.060, cinder 0.030 to 0.070 [A] | `MaterialGeneratorTests` |
| Colour | Ropy lava grey, cinder with red-brown grains | `MaterialGeneratorTests` for cinder |
| Sizes | Ropy lava: lobes of 0.2 to 3 m, ropes 4 to 13 cm apart; blocks 9 to 48 cm; grains 1 to 5 cm | The Recipes' own numbers |
| Variation near by | Lava 45 to 90 %, cinder 33 to 69 % | The slice's sheet |
| Variation at 50 m | Lava 50 to 65 %, a flank of cinder about 20 % | The slice's sheet |

Ropy lava has targets only: its material comes in a change of its own.

## Missing

Fresh lava in daylight, and clinkery lava from close by under a free licence.
