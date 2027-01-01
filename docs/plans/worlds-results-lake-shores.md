# Worlds results: lakes' shores on finer ground

What `LakeReach` changed ([design](../design/lakes.md#how-far-a-lake-reaches)). First step of lakes on every planet (#697).

**The fault.** A lake's water was allowed only in the map's cells of 39 km that the map gave to it. So its shore ran along their borders where the ground went on lower.

**Four planets of the menu, all with lakes on.** Only Salt Lakes has them on today. Maps of 256², cells of 10 km counted at their mean size, so single lakes are off by up to some 15 %. Before and after are on the same map.

| | One Continent | River Country | Salt Lakes | Thousand Islands |
| --- | --- | --- | --- | --- |
| Lakes, thousand km² | 3,731 → 3,967 | 3,956 → 4,050 | 4,863 → 5,766 | 1,008 → 859 |
| New water | 456 | 638 | 1,107 | 195 |
| Shore on a border of the map's cells, 25 % by chance | 54 → 26 % | 51 → 26 % | 50 → 25 % | 57 → 25 % |
| Shore with lower ground behind | 38 → 0.5 % | 31 → 0.4 % | 30 → 1.2 % | 36 → 0.2 % |
| Lakes that are bays now | 3 | 15 | 12 | 22 |
| Lakes that stand at a gap to the sea | 3 | 15 | 6 | 8 |
| Lakes that run out into a lower lake or land | 79 | 71 | 120 | 18 |
| Lakes that ran over and don't any more | 1 | 3 | 4 | 1 |
| Pairs of waters one dry cell apart | 5 | 9 | 15 | 1 |
| Cells of large rivers | 31,009 → 30,871 | 84,018 → 83,640 | 70,307 → 69,576 | 13,683 → 13,566 |
| of these under new water | 300 | 720 | 745 | 141 |

What is left of shores with lower ground behind lies at the dry cell between two waters. Most lakes that run out into lower land are small ones on a slope.

- **Lakes without a way out keep their size.** On Salt Lakes those of the map have 1,159 and then 1,169 thousand km² (18 of the first are the sea's, as today). None of the four planets has water left that such a lake can't lose.
- **Growth is all in lakes that run over.** The map's balance had reckoned with more than was drawn: on Salt Lakes 4,381 thousand km² against 3,723. It is 4,597 now, and what they lose is added up over the cells they have.
- **Salt Lakes' ten largest.** Eight run over and grow, by 11 to 25 %, at the same level but for one that stands 0.5 to 3 m lower. The two without a way out change by -4 and -1 %.

| Place | Level, m | Thousand km² | |
| --- | --- | --- | --- |
| 41.90, -43.70 | 234.5 | 382 → 430 | +13 % |
| 78.26, -133.17 | 712.6 | 336 → 401 | +19 % |
| -49.70, -22.80 | 76.8 | 226 → 270 | +20 % |
| -42.22, 31.76 | 332.5 | 201 → 227 | +13 % |
| -31.70, 48.84 | 366.7 → 364.0 and 366.2 | 191 → 215 | +13 % |
| 72.50, -108.14 | 714.5 | 185 → 231 | +25 % |
| -21.43, -52.66 | 48.5 | 170 → 189 | +11 % |
| -27.12, 42.35, no way out | 362.0 → 360.1 | 152 → 146 | -4 % |
| 53.88, -69.65, no way out | 452.9 → 458.2 | 143 → 142 | -1 % |
| -33.13, 33.93 | 332.5 | 142 → 165 | +16 % |

- **Large lakes that are bays now,** as their gap lies under the sea's level: River Country's at 61.81, -27.02 (138,000 km²) and 47.11, -105.19 (136,000); Thousand Islands' at 0.26, -9.15 (164,000), 3.77, -12.58 (57,000) and -47.41, 150.32 (24,000). Their levels had stood 0.2 to 56 m over the sea.
- **Salt Lakes' bays** are smaller. Four lakes of over 5,000 km² are open to the sea now: 42.97, -121.88 (17,500 km² at 34 m), 16.55, 14.43 (10,100 at 51 m) and 43.51, 96.20 (8,600 at 14 m) as a whole or nearly so, and -37.19, 162.38 (39,600 at 4 m) with a part of 4,600, while 31,500 stay a lake.
- **No dam is left between a lake and the sea.** Strips of land one cell wide between the two: 282 before on the four planets, 103 of them with ground lower than the lake. Now 13, none lower than its lake. Before, 1,140 cells of lakes lay right beside the sea with no land between. Now none does.
- **One Continent's ocean** stays: 2,110 and then 2,128 thousand km², at 276 and 264 m.

**What it costs.** Two builds side by side, so only the ratio counts: a region's solve takes 0.96 to 1.00 times as long. A body's waters take 1.08 to 1.17 times as long, once a body, in more pieces. The longest piece is the last one, as before.

**What went wrong on the way**

- A basin's cells may drain out of it and into it again on the map. Each such place was taken for its end, and the basin was filled with a part of its water. Its end is where no water comes back.
- A lake kept clear of the cells that the map gave to a neighbour, and that one then needed fewer. So lakes are looked at again until none stops at a water that isn't there.
- When the sea takes a basin, the lakes around are worked out again. A river below such a basin had gone on carrying its water.

## The beds of dry basins

What `LakeReach.LayBeds` and `LakeField.FilledOf` changed ([design](../design/lakes.md#dry-beds)).

**The fault.** A lake without a way out lies in a bed of salt, and that one still took its cells within the map's of 39 km, so salt ended in right angles. Its floor was levelled by cells of 10 km, so the lake's shore in it had nothing left of the ground and ran in rounded steps.

| Salt Lakes | Before | Now |
| --- | --- | --- |
| Edge of the beds on a border of the map's cells, 25 % by chance | 54 % | 24 % |
| Beds, thousand km² | 2,130 | 2,065 |
| of these without water | 1,005 | 939 |
| Lakes, thousand km² | 5,559 | 5,559 |

- **On 30 small dry bodies** beds grow by 13 % and lakes keep their size.
- **The first view of Salt Lakes moves** along the same lake, from 33.56, -93.14 to 34.36, -90.35, onto the salt plain in its north. No other planet of the menu has beds, and ground without them keeps every bit.
- **Regions give up more of a bed** to rivers of their own, 8 to 17 % of its cells on six bodies after 6 to 13 %, as it is longer beside the land.

**What it costs,** two builds by turns, processor only: Salt Lakes' first view takes 1.02 to 1.04 times as long, part of it because the new place has 5 % more Nodes. At one and the same place it is 0.94 to 1.02, a flight 0.98 to 0.99.

**What went wrong on the way**

- A bed under the sea's level rose to 60 m over its lake like all others, up to land right beside the sea. As a floor that would have lain under the sea, so the basin was taken for a part of it, and a lake was gone. Such a bed ends at 0 m.
- Without the 60 m the flood ran over high saddles into other hollows and spent its area there: the salt shrank to a third. It starts from all of the lake's water now and stays under them.
- Small beds gave cells up to rivers that their own lakes kept. The lake then had land in its middle.
