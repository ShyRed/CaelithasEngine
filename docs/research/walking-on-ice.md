# Walking on ice

Research for [slippery ground](../design/ground-friction.md) and [ice that carries](../design/walkable-ice.md) (#341), 2027-01-02. [S] seen only in a search engine's summary of the source, [M] from memory and still to be checked, [A] judgement, [calc] reckoned here. Untagged numbers were read on the page.

## Friction

A coefficient: of a body's weight, the share that the ground takes up along itself.

| Pair | Friction |
| --- | --- |
| Winter footwear on a bench, wet ice and dry ice | 0.08 and 0.20 [1][S] |
| Soles on dry ice of −10 to −12 °C | the best hold of all states of ice, up to 0.61 [2][S] |
| Ordinary footwear on wet ice | hardly any above 0.2 [3][S] |
| What level walking needs | 0.17 to 0.22 [4][S]; people walk with care below 0.41 [5][S] |
| Tyres on packed snow, black ice, wet black ice | 0.20 to 0.30, 0.15 to 0.30, 0.05 to 0.10 [6][S] |
| Hooves on concrete, asphalt and rubber | over 0.7 [7][S] |

- **Ice near its melting point is the most slippery for feet.** Crampons are the only aid that holds on smooth ice [8][S]; no number found.
- **Not found:** boots on trodden snow, soil, mud or wet rock, hooves on ice or grass, iron and wooden wheels on ice. An iron shoe resists a turn on ice with 6.5 Nm and on grass with 16.5 [9][S], so it has about 0.4 of its hold there.
- **What the engine takes:** 0.15 for ice, between wet and dry; 0.35 for a "mud flat" [A]; 0.9 for scree [A]: it comes to rest at some 35 degrees ([fine-ground.md](fine-ground.md)), a friction of 0.7, but a boot digs in.

**What that means for a stop:** the speed's square over twice friction times pull [calc].

| From | Firm ground (12 m/s²) | Mud, 0.35 | Ice, 0.15 |
| --- | --- | --- | --- |
| a walk, 1.4 m/s | 0.1 m | 0.3 m | 0.7 m |
| a run, 3.5 m/s | 0.5 m | 1.8 m | 4.2 m |

## How people and horses move on it

- **People** take steps of 64 cm on ice against 78 on asphalt, four more a minute [10][S].
- **Horses** race on the frozen lake of St. Moritz with spiked shoes, on 50 to 80 cm of ice under half a metre of pressed snow [11]. Icelandic horses tölt on bare lake ice with studs [12][S]. No speeds on ice found.

## How games do it

| Game | What changes |
| --- | --- |
| Source | A surface's friction scales braking and gaining speed alike [13] |
| Super Mario 64 | A slide keeps 0.98 of its speed a Frame on very slippery ground, 0.92 on ordinary [14] |
| Minecraft | Slipperiness 0.98 for ice against 0.6 [15][S] |
| Unreal, a tutorial | Ground friction 8 to 0.3, braking 2,048 to 150 [16][S] |

All leave the top speed as it is and take away from gaining, losing and turning it. Players complain of slides whose length they can't foresee [17][S]. So: one rule for start, stop and bend, the same each time, and spikes or a switch for who wants none.

## How thick it has to be

**Gold's formula:** the load in kilograms is `A · h²`, h in centimetres, A from 3.5 to 10, with advice to stay at the low end [18][S]. Ontario's guide starts at 4, and doesn't use it below 5 t [19][S]. For clear ice on fresh water.

| Load | Thickness |
| --- | --- |
| One person on foot | 5 cm [20]; 10 by Ontario [19][S] |
| People in single file, a snowmobile | 7.5 cm [20] |
| A car of 2 t; a truck of 2.5 t; of 3.5 t | 18; 20; 23 cm [20] |
| Cavalry and light guns, as written long ago | 10 to 15 cm [21][S] |

Sea ice has to be 1.6 to 1.8 times as thick by one table [22][S]. No number found for a loaded cart: by Gold's low end 30 cm carry 3.1 t [calc].

**How thick it gets** (Stefan): the root of the winter's degree-days below freezing, times 2.7 cm on a windy lake without snow, 1.7 to 2.4 under snow [23][S]. What a thaw takes, 6 mm a degree-day, is assumed [A]. Old sea ice in the Arctic is 2 to 4 m thick [24][S], lakes in Antarctica's dry valleys 3 to 6 m [25][S].

## What it looks like

Clear ice shows the dark water below; ice with air or snow in it is milky [26][S]. Cold opens white cracks, warmth pushes up ridges. Wind clears the snow off in places. How often lakes and seas are bare was not found.

**Reference Set** (`worlds/ice`), three photographs of NASA's, measured in linear light:

| | A lake in Greenland, slantwise from an aircraft [27] | Arctic sea ice, straight down from 457 m [28] | A glacier's bare ice in Antarctica, low sun [29] |
| --- | --- | --- | --- |
| Bare ice, snow beside it being 1 | 0.28 to 0.34 pale ice by the shore and on a lake beside it; 0.08 to 0.25 clear ice farther out | 0.34 to 0.40, young ice | 0.47 to 0.57 |
| Blue over red, bare ice | 4.3 to 8.3 pale, 3.4 to 10.6 clear | 1.7 | 2.3 to 2.4 |
| Blue over red, snow | 1.1 to 1.2 | 1.2 | 1.3 |
| Open water or the thinnest ice, snow being 1 | | 0.02 to 0.07 | |
| Snow on it | 6% of the lake, 3% on one side and 11% on the other, in small pieces all drawn out the same way | floes under snow, young ice without any | in patches, more than half of it |
| Cracks | a fine, uneven net of white lines, with single long ones that branch | | |

So a lake's ice is blue, pale where it holds air and dark where it is clear and the water deep, and young ice of the sea is grey. A camera and a renderer treat bright light differently, and two of the pictures were worked on: these numbers give a direction. With snow at a reflectance of 0.85 [A] pale lake ice comes to (0.07 to 0.11, 0.26 to 0.33, 0.40 to 0.48) and young sea ice to (0.26 to 0.31, 0.29 to 0.35, 0.36 to 0.41) [calc]. The sample has 0.15, 0.34, 0.46 and 0.27, 0.325, 0.385: a lake's hue a little less blue than the photograph's. No lengths come from the first and the third, as their height isn't known.

## Sources

1. [Testing footwear slip resistance](https://www.tandfonline.com/doi/full/10.1080/00140139.2015.1084051), Ergonomics 2016
2. [Slip resistance of soles on ice](https://www.researchgate.net/publication/223613551)
3. [Footwear on wet ice](https://www.sciencedirect.com/science/article/pii/S0301679X24006194), 2024
4. [Required friction in walking](https://pmc.ncbi.nlm.nih.gov/articles/PMC2895265/)
5. [Gait on slippery floors](https://www.sciencedirect.com/science/article/abs/pii/S0925753509000903), 2009
6. [Tyre friction on winter roads](https://www.diva-portal.org/smash/get/diva2:673366/FULLTEXT01.pdf), 2001
7. [Hoof and hard ground](https://www.researchgate.net/publication/229227068), 2004
8. [Aids against slipping on ice](https://www.sciencedirect.com/science/article/abs/pii/0376634986900180), 1986
9. [Rotational grip of horseshoes](https://phaidra.vetmeduni.ac.at/api/object/o:1483/download)
10. [Pedestrians on icy pavements](https://www.tandfonline.com/doi/full/10.1080/23249935.2022.2122760), 2022
11. [White Turf St. Moritz, safety](https://www.whiteturf.ch/en/animal-welfare-and-safety/)
12. [Icelandic horses on ice](https://hoofcare.blogspot.com/2008/01/speed-skater-vs-rough-shod-icelandic.html), 2008
13. [Source SDK 2013, gamemovement.cpp](https://raw.githubusercontent.com/ValveSoftware/source-sdk-2013/master/src/game/shared/gamemovement.cpp), read for the rule only
14. [SM64 decompilation, mario_actions_moving.c](https://raw.githubusercontent.com/n64decomp/sm64/master/src/game/mario_actions_moving.c), read for the numbers only
15. [Minecraft Wiki](https://minecraft.wiki/w/Boat)
16. [Ice in Unreal, a tutorial](https://www.gamedevcore.com/blog/unreal-engine-ice-patch)
17. [Players on ice levels](https://www.neogaf.com/threads/snow-levels-and-their-design-choices-continue-to-baffle-me.1377096/)
18. [Ice roads, Gold's formula](https://wiki.aaroads.com/wiki/Ice_road)
19. [IHSA, safety on ice](https://www.ihsa.ca/pdfs/products/id/ihsa029.pdf)
20. [US Army Corps of Engineers, ice load table](https://rivergages.mvr.usace.army.mil/WaterControl/Districts/MVP/reports/ice/ice_load.html)
21. [On the Battle on the Ice](https://military-review.com/12543036-ice-and-blood-on-the-role-of-ice-in-the-battle-of-the-ice)
22. [Sea ice thickness for loads](https://ffden-2.phys.uaf.edu/311_fall2004.web.dir/heike_merkel/Slide4.htm), 2004
23. [CRREL, ice growth](https://apps.dtic.mil/sti/tr/pdf/ADA402522.pdf)
24. [NSIDC, multiyear ice](https://nsidc.org/learn/cryosphere-glossary/multiyear-ice)
25. [McMurdo Dry Valleys, Lake Bonney](https://mcm.lternet.edu/content/lake-bonney)
26. [Nordic Skaters, black ice](https://www.nordicskaters.org/black-ice)
27. [Frozen Greenland meltpond](https://commons.wikimedia.org/wiki/File:Frozen_Greenland_Meltpond_(7166014680).jpg), NASA/Jim Yungel, Operation IceBridge 2012
28. [Flying over Arctic Sea Ice](https://science.nasa.gov/earth/earth-observatory/flying-over-arctic-sea-ice-49932), first photograph, NASA, Digital Mapping System, Operation IceBridge 2011
29. [Blue ice](https://commons.wikimedia.org/wiki/File:Blue_ice_(30724543322).jpg), NASA/John Sonntag, Operation IceBridge 2016
