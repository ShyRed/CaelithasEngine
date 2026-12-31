# Worlds results: lakes

What W5g of the [Worlds phase](worlds.md) built and measured. The design is in [lakes.md](../design/lakes.md), the brief in [worlds-slices-later.md](worlds-slices-later.md#rivers-and-lakes), sources in [the research](../research/lakes.md).

## First part: how full a lake is

`LakeStage` works out where water stands on the coarse map, for a body that asks for it (`Lakes.Natural`). **No body changes:** it isn't one of a Bake's stages yet, and unless asked for every hollow stays full.

**What nine bodies come to,** coarse maps of 256², worked out before the stage was made of it, with the same sums. Percent of land:

| Body | Every hollow full | Lakes that run over | Water in dry basins | Bed for 3 times the water | Land that drains inland | Dry basins: all, with less water than a cell |
| --- | --- | --- | --- | --- | --- | --- |
| Like Earth, Seed 1 | 3.0 | 0.9 | 0.24 | 0.7 | 18 | 177, 145 |
| Seed 47 | 1.7 | 1.4 | 0.12 | 0.3 | 2 | 42, 21 |
| Seed 338112 | 1.6 | 0.9 | 0.20 | 0.6 | 7 | 65, 37 |
| Seed 47, a quarter of the rain | 3.0 | 1.3 | 0.16 | 0.4 | 18 | 243, 204 |
| Seed 47, 20% sea, 27 °C | 4.1 | 1.8 | 0.35 | 1.1 | 27 | 656, 576 |
| Seed 47, no sea, 0.3 m of rain | 13.0 | 0.8 | 2.3 | 6.8 | 100 | 1,068, 659 |
| Seed 47, 3 m of rain | 1.5 | 1.5 | 0.01 | 0.03 | 0.1 | 2, 0 |
| `Frozen`, Seed 47 | 10.7 | 10.7 | 0 | 0 | 0 | 0 |

- **Near Earth without fitting:** 1.1 to 1.6% of land under water on the three like Earth, where Earth has 1.8, and 2 to 18% that drains inland, where Earth has about 20.
- **The ninth body has no rain.** There the trial left 34 full lakes in frozen country, where the air takes nothing. So a lake that gets no water is dry.
- **Routed one to seven times,** four on the bodies like Earth, and no basin was left out of balance.

**Not measured yet:** the stage's time.

## Second part: lakes in the ground

`LakeStage` is one of a Bake's stages, and the lakes every region holds shape the ground, its rivers, its liquid and its classes ([lakes.md](../design/lakes.md#lakes-in-the-ground)). **No body changes unless it asks:** its layers, its ground and its keys stay to the bit.

**What tests found that trials on paper hadn't:**

- **A shore 8.5 m under water:** a lake 300 m lower near by had a small say in the ground. Where one has water, no other has any now.
- **A wall 54 m high in a small moon's lake,** at one of 60,000 places: a dry basin's bed reached up to a full lake, and each had its own level. A bed's cells of 10 km beside another lake hold no water now.
- **Amounts out of whole numbers** past 40.7 m of water a year over a whole body. A cell gives or loses 40 m at most.
- **A steep volcano of the usual width in a lake is an island 30 km wide.** One 12 km wide stands in the water with all of its shape.

**Rivers and lakes:** on a full map (256², like Earth) over 100 large rivers come into a lake or leave one, and at most one in 50 has a step at the shore. On maps of 64² only 13 to 18 do, too few to go by.

**Drawing** has no new shader and no new pass, but a body with lakes has water in more Nodes. No planet of the sample's menu asks for lakes, so nothing a player sees costs more. That cost is measured when the first of them does, together with water by quarters ([#614](https://github.com/ShyRed/CaelithasEngine/issues/614)): water's two passes are the dear part on an AMD integrated GPU (RDNA 2).

### What it costs

Nothing else running, 2 Generation threads, without the Asset Cache, Seed 1 (2026-12-30, a desktop with an RTX 5090; no GPU in use). One launch each of the final code with the balance on, and one without:

| Body | Lakes | Whole Bake | `LakeStage`, both maps | Heap at its peak | Heap after |
| --- | --- | --- | --- | --- | --- |
| Home's size (6,915 km) | full, as today | 5.98 s | 1 ms | +244 MB | +91 MB |
| | balance on | 6.06 s | 0.16 s | +282 MB | +93 MB |
| Small moon (398 km) | full, as today | 6.18 s | 1 ms | +244 MB | +101 MB |
| | balance on | 6.36 s | 0.09 s | +264 MB | +102 MB |

- **Time:** the stage takes 2.6% of the Bake on the home's size and 1.5% on the moon. The whole Bake varied by more than that from launch to launch: 6.02 to 6.14 s and 6.25 to 6.36 s over three with the balance on. A body that doesn't ask pays 1 ms at most.
- **Memory:** 38 and 20 MB more at the peak. It was 67 and 24 MB until the balance borrowed its arrays from the run (`GenContext.Rent`) instead of making new ones each round.
- **Laying the lakes out** for exact ground takes 34 ms on one thread and 2.6 MB. The first way took 344 and 202 ms, as it went up all levels of Nodes from each cell.

**Not measured:** a Surface Chunk's time beside a lake.

### What it looks like

Two lakes in dry basins and one without water, on the body of Seed 5 (`--body 5:lakes`), at eye height, 300 m, 1 km and 1.7 km, at High and Low. Not yet held against photographs.

- **Shores have bays, spits and shallows where the land has hills,** and are one long curve where it is flat. The ground rises by 1 to 2 m in the first 200 m and 3 to 15 m in the first kilometre. High and Low have the same shore.
- **A dry basin hardly shows:** its bed is one coarse cell, 40 km, about 100 m deep, and has no salt flat yet.
- **A lake's dry rim doesn't show:** a `--body` run draws the home's ground everywhere, whatever the Climate.

## Third part: small lakes, and rivers that pass by

The hollows of each Bake Region have the same balance, water and shores ([lakes.md](../design/lakes.md#small-lakes)). **A body that doesn't ask keeps its solves to the bit.** Checked on four bodies of Seed 1, coarse maps of 64², all 24 regions: like Earth, dry (30% sea, 25 °C), with every hollow full, and with the strongest young mountains. The numbers below are of the first three.

- **Water, shores, edges:** in every cell of a lake water stands at its level, no ground leaps, `Bounds` and errors hold, and two regions have the same ground and water along their edge, to the bit.
- **Ground from the solves a Node waits for is final:** the same at 12,000 places once all solves are there.

### Rivers ran uphill beside lakes

This came with the second part and nobody saw it, as no planet of the menu has lakes and its tests looked only at rivers that end in a lake or leave one. Near a lake every river's level went over into the lake's, by how near that was. So one that only passed was drawn down and rose again behind. Now only a lake's own rivers take its level ([how](../design/lakes.md#lakes-in-the-ground)).

| Rise over 5 m, of all that | like Earth | every hollow full | dry |
| --- | --- | --- | --- |
| pass by, small rivers: before | 50 of 397 | 23 of 454 | 66 of 934 |
| after | 1 of 387 | 1 of 443 | 5 of 913 |
| run into a lake, small rivers: before | 2 of 764 | 2 of 895 | 13 of 1,828 |
| after | 0 of 700 | 0 of 825 | 0 of 1,758 |
| pass by, large rivers: before | 1 of 11 | 1 of 22 | 5 of 49 |
| after | 0 of 10 | 0 of 20 | 0 of 49 |

- **The worst were 388 m** (a small river) and 150 m (a large one). Of the seven left, five have their jump where a lake has next to no say.
- **What lakes pay:** 11% of the small ones' cells on two of the bodies and 4% on the third, right where a stranger's river comes to the shore over 5 m lower or higher.
- **How it was measured matters:** along a river's line some 15% of all small rivers seemed to have a dry spot, with a lake or without. The line cuts bends there and runs over the bank. Counted is only where it is in the middle half of the river.

**Memory:** a region's lake field takes 0 to about 120 KB, mostly under 50, beside 1.2 to 1.9 MB for its rivers (16 regions of two bodies at 256²). The first form took 51 to 236 KB: it kept a bit for each page of the whole body, and lakes 27 rows away.

**Time,** one launch each, nothing else running, one thread, Seed 1 at 256² (2026-12-30, a desktop with an RTX 5090; no GPU in use):

| | without lakes | with lakes |
| --- | --- | --- |
| A region's solve, mean of 30 | 163 ms | 177 ms |
| A region's rivers and lakes, mean of 4 | 114 ms | 282 ms |
| Laying out a body's waters, once | 0.63 s | 1.16 s |

- **That was too dear:** a region with lakes took 1.7 times as long as one without, solve and rivers together. The first form had taken 354 ms for a region's rivers and 1.54 s for the waters.
- **Mended by a profile** (2026-12-30, beside other jobs, so shares and no times): four fifths of what lakes cost there went into which cells lakes give up to rivers, as a rough look let some percent of all rivers of the body pass as near to a lake, and each was walked in 128 steps. Now that look is exact, a river is tried at 8 places and walked only where it comes near, and one that ends in the sea looks for no shore. A region's rivers take about 1.26 times as long as without lakes, by their shares, and with the solve about 1.15. Measured since (2026-12-31, the table of [dry beds](#dry-beds-and-their-salt)): 1.16 times on a body like Earth. On a body with lakes the ground differs a little for it: a river meets its lake up to some decimetres elsewhere, and on four regions lakes gave up 254 cells, not 249. So exact ground is version 8 (`BodyRegions.Version`).

### Dry beds and their salt

Built after [the design](../design/lakes.md#dry-beds), and seen on a trial planet of 65% land, a third of that hot desert, with 456 dry basins.

- **What the first tries got wrong:** floors stood up to 6 m uneven, as a river's valley rises to its sides on level ground too. In deep basins three times today's water would have reached up to 610 m over its level, and all that ground would have been cut away: now 60 m at most. A large river on its way to one basin crossed the bed of another, dropped to its floor and rose again by up to 37 m.
- **The shore in a bed** came out as a ruler's curve with teeth from 4 km up, with a floor level to 16 cm and a bank of half a metre in 30 m. With a floor level to 35 cm and a slope of half a metre over some hundred metres it runs in bays.
- **Beside a photograph** of Lake Abert (USGS, towards the sun), at equal angles, High, two lakes: hills have 0.36 and 0.54 of the salt's brightness, and 0.19 there. The salt near by varies by 24 and 20% at 0.13°, and by 37% there.
- **Rougher close up** (2026-12-30, with the planet): cracks are longer, broken and ragged (`CrustGround.Ragged`), with a raised lip. With the exposure for bright ground the salt near by has 0.28 and 0.24 of white, and 0.31 there; it varies by 30 and 28% at 0.13°, at Low by 25 and 22%.
- **Not good yet:** from 4 km up faint rows show in far salt. Where a lake's shore lies nearly level, a comb of short dashes runs along it, seen from 150 m up.

**What it costs** (2026-12-31, nothing else running; Seed 1 at 256², a desktop with an RTX 5090, no GPU in use). A region's solve on one thread, mean of 30, with its rivers and lakes, mean of 4:

| | without lakes | with lakes | with beds too |
| --- | --- | --- | --- |
| A body like Earth | 169 + 121 = 290 ms | 180 + 155 = 335 ms | 171 + 168 = 339 ms, 1.17 times |
| A dry one | 238 + 44 = 282 ms | 271 + 61 = 333 ms | 276 + 73 = 348 ms, 1.24 times |

- **Bodies without lakes pay nothing:** `BodyGround.Chunk` takes 4.46 ms, and 4.45 on main (five runs each in turn).
- **To draw,** at Low and 1,280 × 720 on an AMD integrated GPU (RDNA 2), the middle of a Frame: from eye height desert 24.3 ms and salt 23.1; from 150 m up desert 28.3, salt 29.2 and salt with a lake 27.0. The goal is 33.3. What a view from 150 m costs more is the height's, as the desert pays it too; why isn't looked into. The 0.9 ms by which salt is dearer there are the water's passes, probably since a dry bed has a level of its own just under its floor.

### The planet "Salt Lakes"

Warm, 25 °C, dry, a third sea: the first planet of the menu with lakes (`Lakes.Natural`). The player lands on salt, with water and hills in view where there are any.

- **From orbit and up close the salt is the same, give or take a map's cell** of 39 km. Of the area of all 1,119 cells of salt on the map 83% is a bed or a lake on the ground, where only the lowest of a cell's sixteen parts are. 33 cells have none of it, and no basin of the 75 is without. (A first count said 63 of 120 places. Those were the landing search's, which likes shores.)
- **Dry beds below the sea's level were called sea floor,** on the ground and on the map: flat and dry, but sand in place of salt. A landing at one hour found that. Now the liquid's own level decides, which there is lower than the sea's.
- **The player lands above the sea's level.** With the beds below it as salt too, all six hours tried landed on salt, but the game's own landing went into a basin 104 m below the sea. There the sea's water hung over the bank ([mended since](#the-sea-around-low-basins)). So this planet's wish gives such ground no points, and the landing is the one from before.
- **At one of six hours that is a dry shore** and no salt: water in view counts, and the best places by the map lie in one basin by the sea whose floor is at −20 m.
- **Tried and left out:** letting the search judge a place by the class of its own map cell. The hour stayed as it was, and four landings of two other planets moved.

### The sea around low basins

From inside a basin below the sea's level one saw the sea hang in the air (#671). [The rule](../design/lakes.md#dry-beds) mends it. On Salt Lakes, by the cells of 10 km:

- **The sea takes 13 basins,** twelve that it touches and one behind a gap of 1.2 km. Eleven pieces of low ground stay dry, the largest of 874 cells.
- **No wall is left** in 158 squares of 39 km of exact ground, 2.6 million places, 1.6 million of them below 0 m. Two tries before had some: dry ground ended at the borders of cells, where a hollow may lie. With a margin of 10 m one was left in 46 squares, with 40 m one in 158, up to 63 m deep. With 80 m the sea took three of the dry pieces. So at the edge the level now sinks over some hundred metres and doesn't jump.
- **Water lies on a slope** at 26 of the 2.6 million places, in six of the squares. The hollow of 63 m looks like any lake.
- **A river ends at the first sea of a taken basin.** At first it was laid on from one of the basin's map cells to the next, and pieces of river lay on the land between two arms of the sea.
- **Large rivers ended short of any sea,** by 2.25 km in the middle, also on this planet without lakes ([mended since](worlds-results-rivers-sea.md#a-river-ends-in-the-sea)). That wasn't from this.
- **The map still has salt in nine of the 13 basins,** in 17 of its cells. Only the search for a landing reads that; what is drawn, from orbit too, goes by the ground.

## Lakes that stood over their way out

With lakes on, One Continent had an inland ocean of 5,050,000 km² at 5,697 m, as high as the highest summit of the land its rivers come from. A basin that is judged closed may still get more water when the ground is routed again, and nothing stopped it at the lowest way out. On 12 of 36 small bodies some lake stood too high, by up to 197 m. Now such a basin runs over.

| With lakes on | Lakes and beds that differ | Water, km² | River cells of 10 km |
| --- | --- | --- | --- |
| Salt Lakes | 22 of 621 | 4,872,000 → 4,829,000 | 70,656 → 70,892 |
| River Country | 21 of 389 | 4,015,000 → 3,855,000 | 85,512 → 85,585 |
| Thousand Islands | 2 of 152 | 997,000 → 989,000 | 14,391, the same |
| One Continent | 32 of 502 | 6,711,000 → 3,702,000 | 30,011 → 31,394 |

- **The ocean** has 2,108,000 km² (1.9 million by true cell area) at 277 m now, a true balance: as much leaves as comes.
- **No water is lost:** 0.3% of what runs off One Continent was sent into a basin that couldn't lose it. Now all of it reaches the sea or goes into the air.
- **River Country lost its fourth largest lake,** 154,000 km² at 86 m over a floor under -3,300 m. It is open to the sea and is a bay now.
- **The ground isn't routed again** once a basin runs over. A river that falls into an empty hollow passes by a full one, which then dries up: judged again and again, the two took turns. The ways are turned round from the lake's floor to its way out, and a river on the way itself passes by.
- **A dry basin's bed** still reaches as far as before. Ended at the way out as well, it had too few cells of 10 km, and water stood up to 143 m higher on those.
