# Worlds results: routing and lakes

What W5a of the [Worlds phase](worlds.md) built and measured. The design is in [planet-drainage.md](../design/planet-drainage.md), the brief in [worlds-sessions-bake.md](worlds-sessions-bake.md#w5a-routing-and-lakes).

## Against the brief

| Done when | Result |
| --- | --- |
| From every land cell the flow reaches an ocean cell or a lake's outlet, without loops, across face edges and corners | Holds cell by cell at 16² and 32², ocean 0 to 100%, also on ground in steps of 400 and 1,500 m, where sills are equal all over; at 256² by the sum of what arrives, on 41 bodies |
| The area arriving at the outlets equals the land area exactly | Equal in whole units, and every cell holds its own area and its donors' |
| One pass at 256² takes no longer than in W0a | Shorter, on the same ground and machine: [below](#time) |
| Equal sills give the same outlet for any order | One total order by height and cell number; the water's level equals a plain flood over all cells that visits them in random order |
| A basin over a cube corner drains like one inside a face | A bowl on a face, over an edge and over two corners: levels within 60 m of each other at 800 m of depth, drained area within 7% (128²) |

## Time

W0a's pass (its code from commit 3dda4ee) against this one, on W3a's ground of Seed 47, main machine, nothing else running, median of 25, milliseconds:

| Sea, threads | W0a: flood and route | Ours | W0a: accumulate, with its order | Ours, and with a prototype of the order | W0a: pass | Ours |
| --- | --- | --- | --- | --- | --- | --- |
| 70%, 4 | 7.6 | 5.6 | 0.9 | 0.6, 2.1 | 8.5 | **6.2** |
| 70%, 1 | 11.4 | 11.0 | 2.7 | 2.0, 6.1 | 14.0 | **12.9** |
| None, 4 | 32.6 | 23.2 | 6.8 | 1.8, 6.4 | 39.3 | **25.1** |
| None, 1 | 47.0 | 42.6 | 8.4 | 6.1, 20.1 | 55.0 | **49.6** |

- W0a's accumulation also makes the order that erosion needs. With a first prototype of that order added, ours is still faster on 4 threads, as play has, and slower on one: 17.0 against 14.0 ms, and 63.6 against 55.0 ms without a sea. W5b builds it for good.
- The tables are made once a run (10 ms on 4 threads), the outlets once a body (9 ms).
- **The whole stage** with its tables, outlets and lakes takes 2 ms at 64² and 29 ms at 256² on 4 threads (median of 10 Seeds, 70% sea). The laptop has not measured it yet ([what it owes](worlds-order.md#the-laptop)).
- Its serial parts take some 5 to 25 ms, far below the 0.5 s between pause points.

## Rivers against the grid

On even slopes in five directions over the whole sphere at 128², in patches of 16 × 16 cells, the mean direction of flow against the slope's:

| | Mean | Worst patch |
| --- | --- | --- |
| Steepest of eight neighbours | 10° | 26° |
| With the fixed factors | 1.2° | 5.8° |

Chance alone gives about 1.4° for the 256 cells of a patch. The first version took the mean of two factors for each diagonal and was off by up to 11° in the middle of a face's edges, where cells are rectangles; the plan's critique found it. The second was off by 5° along the cube's edges, where the grid's lines bend; the review found that. Now the row of cells along half an edge, taken by itself, is under 3.2° on average, about what chance gives for its 64 cells.

## What the maps hold

Nine Seeds with Earth's settings, before any erosion:

- 770 to 920 lakes a body, over 10 to 15% of the land; the largest has 680 to 3,100 cells (0.9 to 4 million km²). Earth's lakes cover about 2% [A]. **That is the ground, not the routing:** nothing has cut outlets yet. W5b counts them again.
- 58 to 92 pieces of sea. All but one to three are smaller than the Caspian, most of them single bays and holes; these are now hollows. Before, each took the rivers around it for good.

## The look

Rivers and lakes of the same eight Seeds and the home Seed as for W3a. Rivers branch and wander, run through chains of lakes and end at the coast; no cube edge shows, and no comb of parallel lines. Weak spots:

- Single stretches of up to some ten cells still follow a grid line: chance, and on smooth plains nothing else decides. Splines (W5d) and valleys (W5b) will hide it.
- Far too many and too large lakes, as above.
- Lake shores are as square as the cells.

## For W5b

- 100 steps were enough for W0a's plain steepest neighbour. With fixed factors, a model at 64² still changed 0.2 to 0.3% of the receivers a step after 100, against none. So W5b has to measure its number of steps again.
- What else it needs of the class is in [planet-drainage.md](../design/planet-drainage.md#for-erosion-w5b).
