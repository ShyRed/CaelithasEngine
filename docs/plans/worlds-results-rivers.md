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

- **Beside a lake that stands higher than its banks** the river is raised to the lake's level: 15 to 216 of some 50,000 to 69,000 nodes a body, by up to 23 to 400 m. The water stands above the ground there, until W5g gives lakes their shores or W5e the river its banks.
- **Hairpins:** where a river turns back over the cell beside it, at most one or two places a body, its curve has a sharp tip.
- **Waterfalls** are 7 to 30 reaches a body, those that fall by 400 m and more.
- **No river has arms,** and over some 0.8 to 1.6 km of width bends of their own fade out.
- **A river can stand higher than the lake it leaves:** of 57 to 86 sources in lakes a body, 1 to 7 by over 10 m, at most by 127 m, where the ground below may not be cut deep enough.
- **Memory:** nothing raises the smallest river when a body has too many: with the most rain a Recipe allows, 15 m a year, they take 10.4 MB and 47 ms.
- **Under 90 m there are no numbers.** Such rivers wind as those of 90 to 150 m.

## For later slices

- **W5e:** the ground between two cells of a river is often higher than the river, as a cell's height is the mean of 10 km. The share of its way on which a river lies that deep, on a smooth curve through its cells:

| Ground above the river by more than | 50 m | 100 m | 200 m | 500 m |
| --- | --- | --- | --- | --- |
| Rivers from 100 m, four bodies | 13 to 21% | 5 to 8% | 1.0 to 2.1% | under 0.1% |
| Earth's ground, routed the same way | 17% | 10% | 4.2% | 0.6% |
| Rivers of 10 to 100 m, four bodies | 4 to 8% | 0.9 to 1.7% | 0.1 to 0.2% | 0.0% |
| Earth | 8.7% | 3.4% | 0.8% | 0.0% |

Straight lines from cell to cell give the same within 0.3 points, so it isn't the curve.
