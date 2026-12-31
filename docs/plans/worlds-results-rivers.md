# Worlds results: the River Network

What W5d of the [Worlds phase](worlds.md) built and measured, part by part. The design is in [river-network.md](../design/river-network.md), the brief in [worlds-slices-later.md](worlds-slices-later.md#rivers-and-lakes), the Reference Set in [river-shapes.md](../research/river-shapes.md).

## First part: large rivers that wind

**The maintainer on two sheets, 2026-12-26:** "Yes, approved".

[W5c](worlds-results-region-erosion.md) laid each large river the cheapest way from coarse cell to coarse cell. On even ground that is a straight line, and rivers ran dead straight for hundreds of kilometres. Now each fine cell costs a river 1 to 3.5 times its way, by a fixed number of its own. **Exact ground changes a little** on every body with large rivers (`region-erosion` version 2).

Rivers of 100 m and more on cells of 10 km, whole bodies, routed over the finished ground; Earth's ground routed the same way:

| | Length in straight runs of 5 cells and more | Stretches of 8 cells without a turn | Longest |
| --- | --- | --- | --- |
| Earth | 16.9% | 2.1% | 60 cells |
| Five Seeds, before | 34.6 to 35.4% | 3.6 to 4.0% | 21 to 35 |
| **Five Seeds, now** | **16.3 to 17.3%** | 1.0 to 1.2% | 18 to 24 |

Other factors on Seed 47: up to 2 times 25%, 2.5 times 21%, 3 times 18%, 4 times 16%, 9 times 12%.

**What else moved** (four bodies): slopes, peaks, heights and hollows are the same to the last digit but one, and [edges between regions](worlds-results-region-erosion.md#edges) still measure 0.0% for 90% of them. Cells over 300 m below all four sides are rarer, 400 to 700 a body instead of 490 to 870; on Earth 378. Rivers have 6% more cells.

**What all solves of a body share is made in pieces** now: first the coarse ground, some tens of milliseconds, then rivers and lakes, 5,000 ways at a time. A piece takes 30 to 142 ms on the main machine; before it was 0.3 s in one go, and 1.0 to 1.1 s on a body with 5 m of rain, which now has 14 to 16 pieces. So no Generation thread is held longer than the [plan](worlds.md#budgets) allows, and the coarse ground can be drawn some tenths of a second sooner.

**What stays straight:** a river keeps to the row of coarse cells the coarse map gives it, some 40 km wide. Where that row runs straight for hundreds of kilometres, so does the river on the whole, and single pieces of up to 24 cells still have no turn. The network's curves come next and round the corners.

## Second part: large rivers as curves

### Against the brief

| Done when | Result |
| --- | --- |
| Every river reaches a sea or a lake | All but 0 to 3 of some 3,000 to 4,700 a body, which end on dry ground where noise leaves the next cell none |
| Discharge adds up at each junction | In whole units, and where a river leaves a coarse cell it carries what the coarse map says, to the unit (test). The exception: 29 to 49 steps a body run into a river that isn't their own |
| Widths and bends lie in the Reference Set's range | Yes, [below](#winding) |
| Each tier stays within the sizes | 1.1 to 1.5 MB a body, of 5 MB. With 5 m of rain 5.2 MB, a little over |
| The level never rises | At any place of any reach (test) |

### Winding

Measured as the dataset was: Seeds 1, 7, 47 and 338112 with Earth's settings, large rivers from source to mouth, length over straight distance:

| Width | Over 10 km, 10 / **50** / 90% under | Earth | Over 50 km | Earth |
| --- | --- | --- | --- | --- |
| 90 to 150 m | 1.12 / **1.47** / 2.4 | 1.12 / **1.44** / 2.2 | 1.57 to 1.61 | 1.63 |
| 150 to 300 m | 1.09 / **1.34** / 2.1 | 1.08 / **1.29** / 2.0 | 1.46 | 1.44 |
| 300 to 600 m | 1.05 / **1.19** / 1.7 | 1.04 / **1.15** / 1.7 | 1.28 to 1.31 | 1.27 |
| 600 to 1,000 m | 1.04 / **1.10** / 1.4 | 1.02 / **1.08** / 1.4 | 1.17 to 1.20 | 1.21 |
| Over 1,000 m | 1.01 / **1.04** / 1.1 | 1.01 / **1.04** / 1.2 | 1.07 to 1.08 | 1.10 |

By slope, rivers of 90 to 300 m: up to 10 cm/km 1.59 (Earth 1.51), 10 to 50 1.38 (1.36), 50 to 200 1.25 (1.24), over 200 1.17 (1.18). Bends are 12.4 widths long in the middle, 7.7 to 20 for all but a fifth.

### Cost

| | |
| --- | --- |
| Once a body, after its waters are laid out | 6 to 22 ms on one thread, in the last of the pieces that lay the waters out |
| With 5 m of rain | 21 to 23 ms |
| A reach and one place on it | some 450 ns |

### What the first tries got wrong

| | |
| --- | --- |
| Bed plus depth as the level, as planned | Water would have stood over its banks: ground beside a held river is kept above the held level and no higher |
| Bends worked out for the winding of a plain sine | Bends that lean are longer, and rivers wound twice as far as on Earth |
| Rows of even bends, like a sine | Photographs show them uneven; each half now differs more in size and length |
| Each cell's winding by its own hash, as planned | On Earth a stretch resembles the next one |
| A river that finds only another's bed counted there as well | Then that river lets out less than it takes in. It now ends there, and the other has at least as much water from there on |

### Limits

- **Some rivers stand high above their ground:** [below](#rivers-above-their-ground).
- **Hairpins:** where a river turns back over the cell beside it, at most one or two places a body, its curve has a sharp tip.
- **Waterfalls** are 7 to 30 reaches a body, those that fall by 400 m and more.
- **No river has arms,** and over some 0.8 to 1.6 km of width bends of their own fade out.
- **A river can stand higher than the lake it leaves:** of 57 to 86 sources in lakes a body, 1 to 7 by over 10 m, at most by 127 m, where the ground below may not be cut deep enough.
- **Memory:** nothing raises the smallest river when a body has too many: with the most rain a Recipe allows, 15 m a year, they take 10.4 MB and 47 ms. On the heap all that belongs to large rivers is 3 to 4 times their network, and the memory budget counts it so.
- **Under 90 m there are no numbers.** Such rivers wind as those of 90 to 150 m.

## Third part: a region's rivers and small lakes

### Against the brief

All regions with land of Seeds 1 and 47 with Earth's settings, rivers of 10 m and more:

| Done when | Result |
| --- | --- |
| Every river reaches a sea or a lake | All but 4 and 1 a body, 7 to 77 m wide where they end: there two solves disagree, and the water goes on elsewhere |
| Discharge adds up at each junction | Inside a region to seven digits, as solves hold it. In the mixed rows it is a mean, and at 96 to 348 of 425,000 to 615,000 confluences less goes on than comes, on half of them by under 2% |
| Equal across a region's edge | 90,134 reaches within two rows of an edge, asked from both sides: all equal to the bit |
| The level never rises | It rises on 14 to 54 of 572,000 to 866,000 reaches a body, by up to 165 m: small lakes at an edge whose level two solves don't agree on |
| Sizes | Half of the regions under 0.05 to 0.09 MB, at most 0.81 MB, of 1.3 MB. A solve needs 0.4 MB more for it, once W5e reads the rivers. With lakes 0.12 MB on the heap in the mean over all 384 regions; nothing is held yet, and W5e adds it to `BodyGround.Bytes` |
| Time | Half of the regions 5 to 12 ms, nine in ten under 8 to 22 ms, single ones 44 ms, with eight at once |

- **653,000 to 1,002,000 cells of rivers a body,** in 228,000 to 387,000 rivers, most of them one or two cells long.
- **1,667 and 874 small lakes** of four cells and more, on 22,000 and 10,000 cells.
- **Winding** in the middle: 1.20 to 1.22 for rivers of 10 to 30 m, 1.24 for those of 30 to 90 m, which lie on steeper ground than large ones. For these there are no numbers of Earth's to hold them to.
- **With 5 m of rain** (Seed 1) a body has 2.1 million cells of rivers from 10 m width. A region then took at most 33 ms, and 100,628 reaches at edges are equal, none different.

### What the first tries got wrong

| | |
| --- | --- |
| Every branch from the middle of one cell to the middle of the next, as planned | Straight sticks in eight directions, five of them meeting in one point like a star. Branches now come in along the river's next stretch, bending downstream |
| A hollow's level read from the ground of its sill | Beside a held river the sill is that river, and its ground may lie far below its level: rivers rose by up to 1,400 m |
| A level held up by four cells ahead | A reach then looked past the rows a region knows, and 1.5% of the reaches within five rows of an edge differed. One cell is enough, and two rows are promised |

**The review changed three things.** A region's rivers were made with every new solve and could still change afterwards: now nothing makes them before W5e reads them, and they say themselves where they are final. A river too narrow to go on ended on land as if in water, and circles took all rivers above them out of the map: both end on dry ground now and are counted. A lake's level could depend on which cell came first.

### Rivers above their ground

On each of four bodies 23 to 161 of some 50,000 to 67,000 cells of large rivers stand over 100 m above coarse ground, up to 400 m and more. **On three of the four it is one river that crosses very rough mountains.** No ground is cut below half the noise's strength there, or finer noise would draw ponds. So the river can't get lower than some 500 to 960 m, and all of it above that place, 1,300 to 2,200 km, is lifted. On the fourth it is a lake.

Tried, not built: river cells that may be cut as deep as they need, up to the 2,000 m that hold for all ground.

| Seed | Over 50 / 100 m above the ground, today | With it | Cut over 300 m into the ground, today and with it |
| --- | --- | --- | --- |
| 1 | 281 / 161 cells | 37 / 2 | 2,955 and 3,376 |
| 7 | 272 / 160 | 17 / 1 | 2,062 and 2,422 |
| 47 | 235 / 117 | 20 / 0 | 2,468 and 2,873 |
| 338112 | 92 / 23 | 29 / 10 | 1,307 and 1,504 |

It moves the ground, and ponds could come up beside such rivers until the noise fades out near water. So W5e does both at once, as its first step.

**Lakes with low banks are another matter:** beside 20 to 44 of 134 to 173 large lakes a body dry ground lies over 100 m below the water, always in a coarse cell that stands higher than the lake. Smooth ground and noise dip there. W5g mends it: it holds the ground just outside a lake above its level.

### Weak spots of the maps

- **Small rivers in plains run side by side** like the teeth of a comb, on a grid's scale. It is the routing of W5c, and rarer than on Earth's own ground at 10 km, but one sees it.
- **Bends are smaller and more even than the Red River's** beside which one stretch was laid, and there are no cut-off loops, no bars and no old courses.
- **Small lakes are squares of 10 km** until W5g gives them shores.
- **Some rivers in rough mountains still lie above their ground** (above).

## For later slices

- **W5e:** the ground between two cells of a river is often higher than the river, as a cell's height is the mean of 10 km. The share of its way on which a river lies that deep, on a smooth curve through its cells:

| Ground above the river by more than | 50 m | 100 m | 200 m | 500 m |
| --- | --- | --- | --- | --- |
| Rivers from 100 m, four bodies | 13 to 21% | 5 to 8% | 1.0 to 2.1% | under 0.1% |
| Earth's ground, routed the same way | 17% | 10% | 4.2% | 0.6% |
| Rivers of 10 to 100 m, four bodies | 4 to 8% | 0.9 to 1.7% | 0.1 to 0.2% | 0.0% |
| Earth | 8.7% | 3.4% | 0.8% | 0.0% |

Straight lines from cell to cell give the same within 0.3 points, so it isn't the curve.

## Where side rivers end

W5e's second step. The curves of W5d let rivers run into each other: on three bodies, ten regions each, 13 to 16% of all reaches touched or crossed another river, over 99% of them side rivers just before their meeting point, at heights up to 440 m apart. Nothing drew them, and no test had asked.

Now each ends at first contact. Six regions of Seeds 47 and 338112, the large rivers in them and the small ones of three regions each:

| | Seed 47 | Seed 338112 |
| --- | --- | --- |
| Side rivers that end where they touch | 12,852 of 12,852 | 1,748 of 1,748 |
| Of them before four fifths of their way | 973 | 83 |
| Pairs of reaches that still cross | 14 of 30,849: 0.45 in 1,000 | 5 of 9,611: 0.52 |
| Of them true crossings, of rivers that don't meet | 13 | 1 |
| Side rivers that begin lower than the place they were going to join | None | None |

- **A side river may begin lower than the other river stands where they touch,** as that is farther up: 1 of 50 in the test, on cells four times as wide. It then comes in level, below the other's water.
- **What is left:** a large river and a small one that run into the same cell of the sea don't know of each other; and single glancing contacts.
- **It isn't free,** so ends are found once and kept (`RiverEnds`), at most 65 KB a region. On one thread of the main machine, eight places at a time:

  | | Seed 47 | Seed 338112 |
  | --- | --- | --- |
  | A region's ends, median and nine in ten, with twelve at once | 57 and 280 ms | 46 and 204 ms |
  | The dearest region, alone | 519 ms | 441 ms |
  | The large rivers' ends, once a body | 441 ms | 202 ms |
  | For comparison, one solve | 114 ms | 103 ms |

- **A new body's first exact ground comes 0 to 5% later,** on four Seeds, one region each: 3.7 to 4.1 s, of which the coarse ground is 3.2. The large rivers' ends run beside the solves, in pieces of 100 side rivers that take 14 ms at most, and only the region's own come after. With the dearest region it would be some 14%.
- **Brooks ran too straight.** With the bends evened out over 1 km, 92% of 5 km pieces of brooks were under 1.03 times as long as a straight line, against 44% of real ones in six hilly tiles of Copernicus heights. Space bent there only from 250 m of the ground's noise on in full; for brooks it is 60 m now, and 0.6 of it on even land. That leaves 77%. Rivers from 120 m on bend as before, or they would wind more than Earth's do. Some 0.5 to 0.6 in 1,000 pairs still cross.
- **Space must not fold,** or rivers cross again. Bent all at once it did, at some places a million, and squeezed one place in fifty to less than a fifth of its area. In four smaller steps none of 300 million places folded, on four Seeds. That is found, not proven; a test tries 40,000.

## Where rivers meet the sea

Nearly every large river ended in the tip of a tongue of its own land, kilometres out in the sea or short of it (#678): the ground beside a river is kept above it, out to its valley's end, and a mouth is a cell that is sea only by its mean height. [The rule now](../design/river-network.md#large-rivers), by the planets of the menu:

| Large rivers that end over 1 km from the sea | Before | Now | Of |
| --- | --- | --- | --- |
| River Country | 1,779 | 56 | 1,855 |
| Thousand Islands | 1,057 | 11 | 1,078 |
| Salt Lakes | 594 | 4 | 615 |
| One Continent | 474 | 16 | 504 |

- **By place alone it went wrong.** A first form took the river's say away wherever the ground lies under the sea. Then rivers beside lakes ran uphill, by up to 150 m. By the river's course, from its mouth back to the last land, none does.
- **Its water has the sea's level at the end,** to 1 cm. At 24 of the 4,052 mouths it stood up to 52 cm over it: those rivers came down to the level only at their last point, and water is a mean over some of its way. Now at least the last fortieth of a reach has it. Three are off by up to 1.2 cm, all of them rivers that still end on land.
- **Limits:** on these planets 175 of the 4,052 end on land or in water less than 4 m deep, 87 of them over 1 km from the sea. Large rivers that cross a bay, or join another one out in the sea, keep their strip of land there, 492 strips of 1 km and more, and small rivers do too. 391 of the 492 belong to rivers whose water ends in a lake of the map.
