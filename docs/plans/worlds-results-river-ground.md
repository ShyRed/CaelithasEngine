# Worlds results: rivers carve the ground

What W5e of the [Worlds phase](worlds.md) built and measured. The design is in [river-network.md](../design/river-network.md#riverfield), the brief in [worlds-slices-later.md](worlds-slices-later.md). Rivers themselves are W5d's ([results](worlds-results-rivers.md)).

## First part: large rivers

**The maintainer chose the shape** on three sheets of maps, 2026-12-27: hills, valleys and gullies all come from the rivers, high relief stays.

The ground, collision and `SampleLiquid` read one function. The terrain already drew whatever level that gives, so there is water in rivers near the player from now on, with the sea's look. Rivers of 10 m and more that only a region knows are the [second part](#second-part-small-rivers).

### Against real land

Eight tiles of Copernicus heights, 46,000 profiles across rivers. Two bodies, 48 rugged places each:

| | Hills of noise | Now | Real |
| --- | --- | --- | --- |
| Giant Mountains: relief in 5 km, median; places over 1,000 m | 438 m; 15% | 434 m; 17% | – |
| One Continent | 370 m; 2% | 398 m; 6% | – |
| Mean slope over 40 m, both bodies | 12.5% on Giant Mountains | 19.7 and 22.1% | 27.4% |
| Ground over 30° | practically none | 2.0 and 3.3% | 10.2% |
| Valley floors; walls | none | 1.35 times real; 1.06 times | 1 |
| Hollows over 20 m deep in 100 km² | 2.4 | 2.7 | 0.7 |

Trees count as ground in these heights, and the tiles were partly picked for their relief. The rest of the steep ground is [W5h](worlds-slices-later.md)'s.

### Cost

In the engine, one thread of the main machine, old and new in turns, nothing laid out before, Seeds 47 and 338112. How many times as long as with hills of noise a Surface Chunk takes, mean of 24 Nodes:

| Node | With a large river in it | Anywhere |
| --- | --- | --- |
| 80 km | 2.31 | 1.83 |
| 39 km | 1.73 | 1.23 |
| 20 km to 40 m | 1.47 to 1.76 | 1.06 to 1.10 |

- **80 km Nodes and larger** take noise for [their light](#seen-from-orbit) as well.
- **The few largest cost by far the most,** as each of their samples lies by other rivers: 5 ms for 160 km, 6 to 8 for 310 km, 9 to 11 for 630 km, 16 to 17 for 1,250 km and 20 to 40 above, where noise takes 2. A picture from orbit holds some dozens of them, built once and again when rivers come in. For the smaller rivers to come this has to get cheaper.
- **Nodes drawn:** 68 to 100% of before, from 2 m to 400 km up, Low at 720p to High at 2160p, three bodies.
- **A new body without a cache,** six launches each way outside the game: its first exact ground after 2.06 s, before 2.08. Coarse ground is there as early as before, with hills of noise. All of it goes over to the rivers' 0.4 to 0.5 s later.
- **That took threads.** The large rivers' ends need 0.2 to 0.45 s on one thread, and with them after one another the first exact ground came 22% later. Now four threads find them at once, rivers of equal depth in the tree together.
- **In the game** (RTX 5090, High, 1080p) a player who goes to a new planet sees it after 6.1 s, before 5.8; the difference is in the Bake's rain and heights, before any river is made. After the way down of 20 s they stand on exact ground 0.03 s after landing, as before. The longest Frame from arrival to three seconds after landing took 19 ms, before 19 to 27.
- **Landing at once,** which the game offers in runs only, shows a cost: ground with nothing still to come 3 to over 7 s after landing, before 0 to 5 s. The rivers' hills come in as a change of their own, which has to end before the exact ground's begins.
- **Memory:** with nine regions around a player, all drawn, 47 MB in place of 35 (`BodyGround.Bytes`): 3 MB for the rivers, and 0.4 MB more for each of the some 25 solves, which keep the rivers' ways for the smaller ones to come.
- **Frames on an AMD integrated GPU (RDNA 2),** Low, 1280 × 720, Seed 47 in the morning, two launches each way by turns, of 8 s; the goal is 33.3 ms:

  | GPU Frame, p50 / p95, ms | Hills of noise | With rivers |
  | --- | --- | --- |
  | On the bank of a large river; running along it | 16.6 / 16.9; 17.4 / 18.0 | 17.7 / 18.1; 18.3 / 19.0 |
  | On the floor of a mountain valley, looking down it; running | 17.1 / 17.4; 17.7 / 18.2 | 20.4 / 20.7; 21.3 / 22.3 |
  | 300 m over it | 20.8 / 21.1 | 21.7 / 21.9 |

- **One place** with its normal takes 2.4 µs in place of 0.5.
- **A body without rain** keeps hills of noise, to the bit, at no cost.

**The budget** in [worlds.md](worlds.md#budgets) allowed 25% with a river and 5% without, before anything was measured. Proposed in its place: twice, 2.5 times at 80 km, and 1.25 times without a river below that. `BodyGround.Chunk` and `BodyGround.ChunkNoise` in the Bench hold it.

### Limits that are searched for

**`Bounds` hold for every point; the Level Error for all but a few.** Hills that follow rivers have no useful analytic bound, so `ValleyLimits` holds what a search over 220 million places found, times 1.5. The Level Error is what all but one of 10,000 points keep to: the worst ever found asked for five to six times the Nodes, and a rare crest that is drawn somewhat late costs less. Without rivers it still holds for every point.

| On Seeds that had no part in the search | Up to Earth's radius | 1.4 to 9.4 times Earth's |
| --- | --- | --- |
| Nodes outside their `Bounds` | 0 of 823,000 | 0 of 330,000 |
| Points farther off than the Level Error | 1 in 44,000 | 1 in 83,000 |

- **Larger planets have a table of their own,** as their rivers lie farther apart and coarse grids miss up to seven times as much of the hills. With Earth's table 1 in 1,000 points at twice its radius lay over the error. Planets up to Earth's size keep their Nodes.
- **No leap of over 2 cm** in 92 million ways of 3 m, on four Seeds, and none in the ground or the water of rivers in 9 million more, from a quarter of Earth's radius to 9.4 times. Bends grow with a planet and a valley's reach doesn't, but that far it shows nowhere. The engine lies at most 0.08 mm off the tool the shape was found with, at 111,000 places.
- **The test** takes 20,000 points of a region from the engine's own stages, on maps as fine as a game's, on Earth and at twice its radius, and lets 5 lie over the error. None does.

### Seen from orbit

A Node takes its normals from its own points, as nothing else says how such ground slopes. Kilometres apart they miss most hills, and land looked smooth from orbit. So from 620 m between points on the slopes of some noise are added to the light: half of them at 1.2 km (80 km Nodes), nearly all from 5 km. The hills in that light are as steep as the real ones, but not the real ones.

A finer Node also holds the normals of the coarser one it morphs into, equal to the bit, so nothing jumps where Nodes meet or change. During the two seconds in which ground changes, the normals of how it was have no coarser ones, so light may not meet at a level's edge. Half of all normals turn by under 0.8° in a morph, 95% by under 8° at 39 km and under 2.1° from 10 km down.

### What else moved

- **Land lies some 80 m higher:** hills stand on the smooth ground now and no longer around it. So coasts lie somewhat farther out and have fewer islets and inlets, and snow reaches a little farther down.
- **Two limits of tests on rivers' courses changed, with reason:** where one stretch ends and the next begins they may lie 0.6 mm apart, before 6 µm, as places are kept less finely now; and the test for corners looks at two lengths, as it took a tight bend for one. Its 1% stays.

### Weak spots

- **From orbit rivers are dashes** where they are narrower than a Node's points lie apart (W6b).
- **Steep walls are bare rock in one colour, and its texture repeats** in a grid (W5h).
- **Side valleys are two to three times rarer than on real land.** On lines through squares of 14 km, valleys over 20, 40 and 80 m deep in 10 km:

  | Relief | Real, eight tiles | With rivers from 10 m, in the lab |
  | --- | --- | --- |
  | 150 to 400 m | 3.6, 2.0, 0.9 | 1.9, 0.9, 0.3 |
  | 400 to 1,000 m | 5.2, 3.3, 1.9 | 3.7, 2.1, 1.0 |

  Most real ones have a brook or none. The small rivers bring some; the rest is for rocky ground (W5h) and later erosion.
- **A river that lies high has a faint rim:** two pale bands beside one in flat land and a ring round a large river's source, seen from some kilometres up. Hills beside it stand on its level, away from it they stand lower. Mended in the [second part](#second-part-small-rivers).
- **Rivers look like the sea,** waves and foam included (W6a).
- **Coasts are smoother** than before.
- **A valley wall's shadow can end in a straight line:** where the farthest shadow cascade ends, some kilometres off, as anywhere; deep valleys show it.

## Second part: small rivers

A region's own rivers from 10 m width now carve the ground as the large ones do, with bed, banks and water, and rivers half as wide leave a dry valley. Both widths are numbers of the Recipe (`BodyRecipe.SmallestRiver`, `SmallestValley`): a body can have large rivers only, valleys without any water, or none. A region has some 3,000 to 9,000 pieces of such valleys, before 40 to 330.

**Shown to the maintainer** as maps and pictures from 28 to 29 December 2026: dry valleys, cuts and gorges, joints.

### What a landing costs

All Nodes that views from 100 km down to 2 m select in one region, each made once with its water, at three places a body: a large river's valley, high land, any land. One thread of the main machine, old and new in turns.

| Seed | Large rivers only | With small ones | Times |
| --- | --- | --- | --- |
| 47: river's valley, high land, any land | 1,558, 752, 2,658 ms | 1,814, 1,153, 4,121 ms | 1.16, 1.53, 1.55; together 1.43 |
| 338112 | 1,492, 840, 929 ms | 1,931, 1,112, 1,446 ms | 1.29, 1.32, 1.56; together 1.38 |

- **The limit was 1.5.** The dearest Nodes are 80 and 40 km wide (levels 7 and 8): 8.7 and 6.5 ms in place of 3.9 and 3.7, half of all that is added. Each river there is laid out for a handful of points. A cheaper layout for them is a piece of its own. Nodes from 20 km down take 1.3 to 1.6 times as long.

- **Small rivers are left out of the coarsest ground** (levels 5 and 6 of a body of Earth's size, points 5.3 and 2.7 km apart): their valleys fall between the points there. With them in, a landing took 1.84 and 1.80 times as long, and half of what they added went into these few Nodes.
- **It changes no Node's split:** the Level Error and `Bounds` are the same, and against the true ground 0 of 2.29 million points of these levels lie over it.
- **Stills from 300 to 30 km** with a low sun, with and without them in far ground: from 150 km down they can't be told apart. From 300 and 400 km slopes are less combed, and the forest's edge no longer reaches into the valleys like fingers, as before this part. A recorded way down onto land shows no jump: both draw together evenly from some 250 km up and are the same from 130 km.

### What a region costs

@@REGION@@

### In the game

@@GAME@@

### Limits, searched again

Four bodies, from 3,000 to 9,000 km radius: 0 of 163,923 Nodes outside their `Bounds`, and 376 of 17.26 million points over the Level Error, 1 in 45,900, where 1 in 10,000 is allowed. The farthest by eleven times, 9 cm. So the tables of the first part stay.

**Depth of cuts,** whole bodies at the game's size: Seed 47 has 3 cells of 1.5 million cut by over 10 m, the deepest 54 m; Seed 338112 has 5 of 1.3 million, the deepest 42 m. One small river cell in a thousand lies over 100 m under the hills around it, in a gorge.

### What it mended

- **Rims beside high rivers** and the ring around a large river's source: hills come down to the foot (`HillsFoot`), and beside a river that lies high they reach no higher than the land around.
- **The crease between two rivers:** two hills met in a sharp line where a place changed from one river's width to the other's.
- **Fans of small rivers in one point** at the lowest cell of a large river. They join along its last stretch now, one after the other.
- **A step in a river's width** where it loses water at a cell. It narrows evenly.

- **Steep volcanoes** (before it was in main): small rivers began on the cone, and their valleys cut it to half its height. None begins on one now, as rain sinks into it and comes out at its foot; one from beyond may cross.

### Weak spots

- **A river can lose water on its way,** as a region's solve can send it another way than the body's map did: one goes from 80 m to 56 m width, one brings 2.3 times the water of the large river it joins ([river-network.md](../design/river-network.md)). @@ISSUE@@
- **Dry valleys add little by count:** 3.4 in place of 3.5 deeper than 20 m on 10 km of rugged land, where real land has 5.2. They give the land between two rivers a way down. The rest is erosion's.
- **Where a small river meets a wider one,** its line of water ends some 2.4 samples before it, and a piece of a loop may stand alone there ([water.md](../design/water.md)).
- **At Low, with a low sun,** the bank of a near river has a row of dark dots: its shadow on a coarse grid.
- **A comb of valleys side by side** shows from orbit on long even slopes.
- **Walls of mountain valleys are lower** than in the first part, as part of their height was the rim.
