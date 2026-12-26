# Worlds results: the River Network

What W5d of the [Worlds phase](worlds.md) built and measured, part by part. The design is in [planet-drainage.md](../design/planet-drainage.md#river-network-and-riverfield), the brief in [worlds-slices-later.md](worlds-slices-later.md#rivers-and-lakes).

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

## For later slices

- **W5e:** the ground between two cells of a river is often higher than the river, as a cell's height is the mean of 10 km. The share of its way on which a river lies that deep, on a smooth curve through its cells:

| Ground above the river by more than | 50 m | 100 m | 200 m | 500 m |
| --- | --- | --- | --- | --- |
| Rivers from 100 m, four bodies | 13 to 21% | 5 to 8% | 1.0 to 2.1% | under 0.1% |
| Earth's ground, routed the same way | 17% | 10% | 4.2% | 0.6% |
| Rivers of 10 to 100 m, four bodies | 4 to 8% | 0.9 to 1.7% | 0.1 to 0.2% | 0.0% |
| Earth | 8.7% | 3.4% | 0.8% | 0.0% |

Straight lines from cell to cell give the same within 0.3 points, so it isn't the curve.
