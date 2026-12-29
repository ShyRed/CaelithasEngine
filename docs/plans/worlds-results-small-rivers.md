# Worlds results: small rivers and dry valleys

The second part of W5e of the [Worlds phase](worlds.md): what it built and measured. The first part, large rivers, is in [worlds-results-river-ground.md](worlds-results-river-ground.md), the design in [river-network.md](../design/river-network.md).

A region's own rivers from 10 m width now carve the ground as the large ones do, with bed, banks and water, and rivers half as wide leave a dry valley. Both widths are numbers of the Recipe (`BodyRecipe.SmallestRiver`, `SmallestValley`): a body can have large rivers only, valleys without any water, or none. A region has some 3,000 to 9,000 pieces of such valleys, before 40 to 330.

**Shown to the maintainer** as maps and pictures from 28 to 29 December 2026: dry valleys, cuts and gorges, joints.

## What a landing costs

All Nodes that views from 100 km down to 2 m select in one region, each made once with its water, at three places a body: a large river's valley, high land, any land. One thread of the main machine, old and new in turns.

| Seed | Large rivers only | With small ones | Times |
| --- | --- | --- | --- |
| 47: river's valley, high land, any land | 1,558, 752, 2,658 ms | 1,814, 1,153, 4,121 ms | 1.16, 1.53, 1.55; together 1.43 |
| 338112 | 1,492, 840, 929 ms | 1,931, 1,112, 1,446 ms | 1.29, 1.32, 1.56; together 1.38 |

- **The limit was 1.5.** The dearest Nodes are 80 and 40 km wide (levels 7 and 8): 8.7 and 6.5 ms in place of 3.9 and 3.7, half of all that is added. Each river there is laid out for a handful of points. A cheaper layout for them is a piece of its own. Nodes from 20 km down take 1.3 to 1.6 times as long.

- **Small rivers are left out of the coarsest ground** (levels 5 and 6 of a body of Earth's size, points 5.3 and 2.7 km apart): their valleys fall between the points there. With them in, a landing took 1.84 and 1.80 times as long, and half of what they added went into these few Nodes.
- **It changes no Node's split:** the Level Error and `Bounds` are the same, and against the true ground 0 of 2.29 million points of these levels lie over it.
- **Stills from 300 to 30 km** with a low sun, with and without them in far ground: from 150 km down they can't be told apart. From 300 and 400 km slopes are less combed, and the forest's edge no longer reaches into the valleys like fingers, as before this part. A recorded way down onto land shows no jump: both draw together evenly from some 250 km up and are the same from 130 km.

## What a region costs

The first exact ground after the coarse map, nine regions a body, processor only: 3.0 s in place of 2.2 on Seed 47 and 2.7 in place of 1.8 on 338112; all nine after 7.3 in place of 5.2 and 6.7 in place of 4.7. They keep 41 and 39 MB in place of 27. That was with every region made anew up to 72 times while its neighbours came in. It is made anew only once all that a wanted Node needs is there now, which is faster and not measured yet.

## In the game

**Landing on a new planet,** Seed 47, no cache, RTX 5090, High, 1080p. Seconds after the picture opens until all ground around the player is there, both versions at both places, one launch each:

| Place | Large rivers only | With small ones |
| --- | --- | --- |
| A coast at 40 m | 0 | 0 |
| A mountain at 3,410 m, with far views | 0.33 | 0.62 |

- **The player stands on exact ground from the first moment.** The camera goes to its height while the picture is black, by up to 141 m, before 100. What still comes is finer ground farther off.
- **A landing place is found as fast as before,** after 1.2 s, and the planet's map is as early.
- **On the menu's planets,** at one hour, five of seven show the view they did. River Country lands elsewhere, by a bend of its large river below hills. One Continent asks for a green coast now (`LookoutWishes.Grounds`): with small rivers the search had found it a snowy one.
- **Where a region's exact ground takes the place of the first, coarse one,** it moves by 47 m in the median on Seed 47 and 24 m on 338112, before 50 and 26. Beside small rivers it is more, as their valleys come with the exact ground: nine in ten stay under 482 and 109 m. 6.0% of the places on Seed 47 sink by over 200 m then, before 2.3%, and 1.1 in place of 0.2% on 338112. **No player sees it** in a landing: in 34 s of landing at once or flying down over 15 s, all ground in sight changes once, before the picture opens in orbit, as before.

**Frames on an AMD integrated GPU (RDNA 2),** Low, 1280 × 720, Seed 338112 in the morning, two launches each way by turns, of 8 s; the goal is 33.3 ms:

| GPU Frame, p50 / p95, ms | Large rivers only | With small ones |
| --- | --- | --- |
| 150 m over a brook 17 m wide | 15.9 / 16.2 | 17.7 / 17.9 |
| Where six rivers join, from 500 m up | 18.0 / 18.3 | 19.9 / 20.2 |
| Along a gorge | 15.9 / 16.2 | 17.5 / 17.7 |
| A river 31 m wide and its side valleys, from 2.5 km up | 18.6 / 18.8 | 20.3 / 20.7 |

It draws 30 to 60% more triangles there. Without what draws joints whole, a second and a third river a point, which came later.

## Limits, searched again

Four bodies, from 3,000 to 9,000 km radius, on the final code: 0 of 546,862 Nodes outside their `Bounds`, and 373 of 17.26 million points over the Level Error, 1 in 46,300, where 1 in 10,000 is allowed. The farthest by 10.8 times. So the tables of the [first part](worlds-results-river-ground.md#limits-that-are-searched-for) stay.

**Depth of cuts,** whole bodies at the game's size: Seed 47 has 3 cells of 1.5 million cut by over 10 m, the deepest 54 m; Seed 338112 has 5 of 1.3 million, the deepest 42 m. One small river cell in a thousand lies over 100 m under the hills around it, in a gorge.

## How deep they cut, and how steep

Main's build against this one at the same 608,000 places on land. Small rivers and dry valleys alone lower one place in ten by over 118 m on Seed 47 and 57 m on 338112, one in 100 by 640 and 225 m, and the lowest by 1,673 and 1,075 m. A valley comes down to the foot of its hills, so it is as deep as those are high (`ValleyShape.Hills`, which levels off towards 2,600 m), whatever the river's width. Large rivers follow the same rule.

A first split was wrong: it set the Recipe's `SmallestRiver` to 100 km for ground without small rivers, and that takes away the large ones and their valleys too. So it has to be two builds.

**None is a slot.** The twenty deepest of each, all measured alike: across the valley where it is steepest for its depth, from its lowest point up to the lower of the two crests.

| The twenty deepest | Depth, median and most | Width at the top, median | Mean slope of both sides: median, nine in ten, most | Over 40° |
| --- | --- | --- | --- | --- |
| Small, Seed 47 | 924, 1,357 m | 3.3 km | 29, 37, 53° | 1 |
| Small, Seed 338112 | 638, 904 m | 3.5 km | 19, 31, 37° | 0 |
| Large ones before this part, Seed 47 | 1,077, 1,483 m | 3.3 km | 41, 56, 67° | 12 |
| Large ones before this part, Seed 338112 | 366, 726 m | 3.0 km | 21, 43, 52° | 3 |
| Real, Alps (46° N, 9° E), streams of 5 to 100 m | 1,486, 2,057 m | 5.7 km | 30, 34, 39° | 0 |
| Real, Himalaya (28° N, 84° E) | 1,972, 2,561 m | 5.8 km | 36, 41, 47° | 3 |
| Real, Grand Canyon (36° N, 113° W) | 823, 1,222 m | 4.5 km | 21, 46, 50° | 3 |

- **The one of 53°** lies where a small valley comes out into a large river's trough, and it is that one's wall.
- **Large rivers in high mountains** stand in troughs with a flat floor and steeper walls than real ones, since the first part ([#585](https://github.com/ShyRed/CaelithasEngine/issues/585)).
- The real ones are produced using Copernicus WorldDEM-30 © DLR e.V. 2010-2014 and © Airbus Defence and Space GmbH 2014-2018 provided under COPERNICUS by the European Union and ESA; all rights reserved.

## What it mended

- **Rims beside high rivers** and the ring around a large river's source: hills come down to the foot (`HillsFoot`), and beside a river that lies high they reach no higher than the land around.
- **The crease between two rivers:** two hills met in a sharp line where a place changed from one river's width to the other's.
- **Fans of small rivers in one point** at the lowest cell of a large river. They join along its last stretch now, one after the other.
- **Joints at Low:** the narrower river ended before the wider one, in a tongue of land with a loose bit of water. The maintainer saw it on the sheet. Each point of the grid holds two rivers now, and a third where two side rivers come near each other; side rivers join by where they come from and no longer at one place. Another river takes a joint's place for more than one step of the grid at 113 of 23,000 joints, before at 760. Of the 256 blocks for a third river at most some 180 were in use, over 29 joints and four landings.
- **Mud beside brooks:** all ground less than 3 m above a river was its bank, 110 m to both sides of a brook of 13 m, and looked like a road from the air. A bank goes by the river's width now and lies inside its bends ([body-surface-classes.md](../design/body-surface-classes.md)).
- **A step in a river's width** where it loses water at a cell. It narrows evenly.

- **Steep volcanoes** (before it was in main): small rivers began on the cone, and their valleys cut it to half its height. None begins on one now, as rain sinks into it and comes out at its foot; one from beyond may cross.

## How far joints moved

Large rivers take in side rivers by the new rule too. On three bodies, some 9,300 joints: by 2.1 to 2.4 km in the middle, nine in ten by up to 5.8, one by 17. The tables above of how deep rivers cut and what a landing costs are from before it.

## Weak spots

- **A river can lose water on its way,** as a region's solve can send it another way than the body's map did: one goes from 80 m to 56 m width, one brings 2.3 times the water of the large river it joins ([river-network.md](../design/river-network.md)). That is [#602](https://github.com/ShyRed/CaelithasEngine/issues/602).
- **Dry valleys add little by count:** 3.4 in place of 3.5 deeper than 20 m on 10 km of rugged land, where real land has 5.2. They give the land between two rivers a way down. The rest is erosion's.
- **Three side rivers at one place** of a large river, its mouth or source: one of them breaks off before it ([water.md](../design/water.md)). 3 of 23,000 joints have it.
- **A brook thinner than a pixel** falls into dashes where it runs across the view, at Low from some 2.5 km ([water.md](../design/water.md)).
- **Bends tighter than the grid** run together into a patch, at Low from 500 m up.
- **In low sun the water of brooks looks nearly black** from 500 m up. Real ones are dark too.
- **At Low, with a low sun,** the bank of a near river has a row of dark dots: its shadow on a coarse grid.
- **A comb of valleys side by side** shows from orbit on long even slopes.
- **Walls of mountain valleys are lower** than in the first part, as part of their height was the rim.
