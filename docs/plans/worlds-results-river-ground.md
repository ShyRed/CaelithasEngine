# Worlds results: rivers carve the ground

What W5e of the [Worlds phase](worlds.md) built and measured. The design is in [river-network.md](../design/river-network.md#riverfield), the brief in [worlds-slices-later.md](worlds-slices-later.md). Rivers themselves are W5d's ([results](worlds-results-rivers.md)).

## First part: large rivers

**The maintainer chose the shape** on three sheets of maps, 2026-12-27: hills, valleys and gullies all come from the rivers, high relief stays.

The ground, collision and `SampleLiquid` read one function. The terrain already drew whatever level that gives, so there is water in rivers near the player from now on, with the sea's look. Rivers of 10 m and more that only a region knows are the second part.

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
| 80 km | 2.37 | 1.86 |
| 39 km | 1.76 | 1.25 |
| 20 km to 40 m | 1.51 to 1.80 | 1.08 to 1.12 |

- **80 km Nodes cost most** as [their light](#seen-from-orbit) takes noise as well. A Node of that size is made once on the way down.
- **Nodes drawn:** 68 to 100% of before, from 2 m to 400 km up, Low at 720p to High at 2160p, three bodies.
- **A new body without a cache,** six launches each way: its first exact ground after 2.06 s, before 2.08. Coarse ground is drawn as early as before, with hills of noise. All of it goes over to the rivers' 0.4 to 0.5 s later.
- **That took threads.** The large rivers' ends need 0.2 to 0.45 s on one thread, and with them after one another the first exact ground came 22% later. Now four threads find them at once, rivers of equal depth in the tree together.
- **Memory:** 3.2 MB more a body: with nine regions around a player, all drawn, 38 MB in place of 35 (`BodyGround.Bytes`).
- **One place** with its normal takes 2.4 µs in place of 0.5.
- **A body without rain** keeps hills of noise, to the bit, at no cost.

**The budget** in [worlds.md](worlds.md#budgets) allowed 25% with a river and 5% without, before anything was measured. Proposed in its place: twice, 2.5 times at 80 km, and 1.25 times without a river below that. `BodyGround.Chunk` and `BodyGround.ChunkNoise` in the Bench hold it.

### Limits that are searched for

Hills that follow rivers have no useful analytic bound, so `ValleyLimits` holds what a search over 100 million places found, times 1.5. Checked on Seeds 11 to 16, which had no part in it, with other radii, `Valleys` and `Relief`:

| | |
| --- | --- |
| Nodes outside their `Bounds` | 0 of 823,000 |
| Points farther off than the Level Error | 1 in 44,000 |
| Leaps of over 2 cm | 0 in 92 million ways of 3 m, four Seeds |
| Engine against the tool the shape was found with | at most 0.08 mm, at 111,000 places |

- **The Level Error is what all but one of 10,000 points keep to,** not the worst: that one asked for five to six times the Nodes.
- **A region's change counts once in it.** Near the sea's level hills grow with the ground, so it may count for more. Counted twice, Giant Mountains took up to 40% more Nodes.

### Seen from orbit

A Node takes its normals from its own points, as nothing else says how such ground slopes. Kilometres apart they miss most hills, and land looked smooth from orbit. So from 620 m between points on the slopes of some noise are added to the light: half of them at 1.2 km (80 km Nodes), nearly all from 5 km. The hills in that light are as steep as the real ones, but not the real ones.

A finer Node also holds the normals of the coarser one it morphs into, equal to the bit, so nothing jumps where Nodes meet or change. Half of all normals turn by under 0.8° in a morph, 95% by under 8° at 39 km and under 2.1° from 10 km down.

### What else moved

- **Land lies some 80 m higher:** hills stand on the smooth ground now and no longer around it. So coasts lie somewhat farther out and have fewer islets and inlets, and snow reaches a little farther down.
- **Two limits of tests on rivers' courses changed, with reason:** where one stretch ends and the next begins they may lie 0.6 mm apart, before 6 µm, as places are kept less finely now; and the test for corners looks at two lengths, as it took a tight bend for one. Its 1% stays.

### Weak spots

- **From orbit rivers are dashes** where they are narrower than a Node's points lie apart (W6b).
- **Steep walls are bare rock in one colour, and its texture repeats** in a grid (W5h).
- **Few side valleys:** most real ones have a brook or none, which the second part brings.
- **Rivers look like the sea,** waves and foam included (W6a).
- **Coasts are smoother** than before.
