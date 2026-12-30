# Worlds, results: craters (W3c)

What W3c built and measured. Design: [body-craters.md](../design/body-craters.md). Research: [craters.md](../research/craters.md).

## First part: craters on the ground

A body like the Moon, radius 1,737 km, without plates, water or air, Seed 7.

**How many,** over a width, on a million km², made and by the formula they follow:

| Age of the ground | 100 m | 1 km | 5 km | 20 km |
| --- | --- | --- | --- | --- |
| 3.3 billion years | 5.16, 5.20 million | 3,269, 3,230 | 49, 45 | 8.5, 7.7 |
| 3.8 | 5.56, 5.60 million | 17,980, 18,050 | 245, 250 | 44, 43 |
| 4.0 | 5.60, 5.65 million | 50,160, 50,050 | 869, 870 | 150, 150 |

**Slopes,** half of the ground is flatter. The Moon has 2.0° on its plains and 7.5° in its highlands over 17 m ([Rosenburg 2011](https://agupubs.onlinelibrary.wiley.com/doi/full/10.1029/2010JE003716)), and a mean of 4.75% over 9 km and 1.73% over 36 km ([measured](../research/real-land.md)):

| Age | `Relief` | Over 17 m | Over 1 km | Mean over 9 km | Mean over 36 km |
| --- | --- | --- | --- | --- | --- |
| No craters | 1 | 9.8° | 6.9° | 6.1% | 2.3% |
| No craters | 0.3 | 3.0° | 2.1° | 1.8% | 0.7% |
| 3.3 billion years | 0.3 | 3.7° | 2.2° | 2.1% | 0.9% |
| 4.0 | 0 | 3.7° | 1.9° | 4.5% | 2.3% |
| 4.0 | 0.3 | 5.6° | 3.4° | 5.3% | 2.5% |
| 4.0 | 0.5 | 7.5° | 4.7° | 6.1% | 2.7% |

- **Small craters live by their own rate of wear.** With one rate for all and ages up to the ground's, nine in ten of 25 to 50 m were hollows some cm deep.
- **No jumps:** 500,000 pairs of places 3 m apart, each halved 12 times towards the larger difference. The steepest ground is a smooth 50°, where young craters overlap; 0.7% is steeper than 27°.
- **The oldest are half filled** by what later ones threw out. Without that the mean slope over 36 km was 2.8% from craters alone. How much is our judgement, by photographs of old highlands (AS16-M-3007, NASA) and by that slope.

**The stated error** held at every one of 540,000 points, 18,000 on each level from 3 to 17, on bodies of 1,737 and 300 km. Before the least error of 2 mm, 5 of 10,000 lay up to 1.4 mm off on a grid of 7 cm.

**Nodes** selected with craters of 4.0 billion years over the same hills without, `Relief` 0.3, mean of eight places:

| Height | High | Low |
| --- | --- | --- |
| 2 m | 456 to 624, 1.37 times | 734 to 1,381, 1.88 |
| 300 m | 415 to 469, 1.13 | 663 to 1,130, 1.71 |
| 6 km | 721 to 731, 1.01 | 761 to 915, 1.20 |
| 100 km | 391, 391 | 432 to 498, 1.15 |

At Low the grid is twice as coarse, and a crater missed grows with the grid, not with its square, as the selection takes it to. For comparison: at eye height at Low land with rivers takes 2,311 at coasts of the mainland ([stamps](worlds-results-stamps.md)).

**To make a Surface Chunk,** mean of 60 a level all over the body, each the best of seven, on one thread of a Ryzen 7 9800X3D with nothing else running, against the same Chunks without craters:

| Points apart | Without | 3.3 billion years | 4.0 | Dearest of the 60 at 4.0 |
| --- | --- | --- | --- | --- |
| 1.3 km | 1.83 ms | 1.17 times | 1.28 | 1.47 |
| 167 m | 1.82 | 1.25 | 1.43 | 1.56 |
| 21 m | 1.84 | 1.33 | **1.48** | 1.89 |
| 5 m | 1.84 | 1.22 | 1.37 | 1.28 |
| 1.3 m | 1.83 | 1.14 | 1.29 | 1.73 |
| 0.3 m | 1.83 | 1.11 | 1.19 | 1.52 |

These times and those to choose Nodes are from eight rows of lists a level; there are two now, not timed yet. The bar is 1.5 for the mean of each level. So terraces have 0.04 ms left at 21 m, 0.13 at 167 m and 0.2 to 0.6 elsewhere.

**To choose Nodes,** on the main thread, mean of twelve places: a first look takes 0.6 to 1.8 ms at High and 0.9 to 2.3 at Low (0.2 to 1.3 without craters; bar 3), a Frame in flight at most 0.09 ms more (bar 0.1).

**Memory of the lists:** 13.3 MiB on 15 threads, as many as the game has, and 0.6 on the main thread, after a landing and a flight over 80 km (4,386 Surface Chunks at High, 9,441 at Low). Each thread keeps its own, at most 0.9 MiB, also when the body is gone. With eight rows of blocks a level in place of two it was 48.8 and 1.7 to 2.0 MiB.

**Four savings changed no bit** of 1,800 Chunks with their bounds and 900,000 places on three bodies, against the code before them: a list of places apart from the craters, comparing only those that clear something, asking one block for all it covers, and two rows of blocks. The third also brought a first look at Low from 4.1 to 2.3 ms.

**GPU Frame** at one place, with craters of 4.0 billion years and with none, 6 s each, in turns: a bare body as large as Earth with the Moon's gravity, `Relief` 0.3, and the sample's own ground materials and air. p50, p95:

| | None | Craters |
| --- | --- | --- |
| Low, 1280 × 720, an AMD integrated GPU (RDNA 2), at eye height, two launches | 13.4, 13.9 and 13.5, 13.9 ms | 15.1, 15.9 and 15.2, 15.9 ms |
| The same from 300 m | 15.3, 15.7 and 15.4, 16.1 ms | 17.2, 17.5 and 17.2, 17.6 ms |

So craters cost 1.8 to 1.9 ms at Low, for half as many triangles again (413,000 to 611,000 at eye height), and the Frame stays far under 33.3 ms. A moon has no grass and no trees, so this is its whole Frame. A green world with old craters isn't measured.

At Ultra, 1920 × 1080, on the RTX 5090 with craters: 1.86, 1.89 ms at eye height and 1.90, 1.95 from 300 m, at its lowest memory clock (810 MHz). Only the times with craters are given: the launch without them at eye height was thrown out, as its view turned, by the mouse most likely, and in the other the memory clock jumped.

## Bounds that were far too large

Bounds are never too small, but no test asked whether they are far too large. Where they are, an eye counts as inside of Nodes it is above, these split as deep as they go, and the Tile Pool fills. Three causes, found with terraces:

- **All bodies with volcanoes, islands or craters** (the craters' part came with the first part above): Bounds took the hills' noise as possibly absent, so a small Node on a hill went down to the hill's foot. Now they take as much of it as volcanoes leave there, all of it on craters, and only among islands maybe none.
- **Steep volcanoes** took the crater's whole depth and a gully's for every small Node near. Now a Node reaches no farther from its height in the middle than the ground can climb to its edge. How steep that is follows from each volcano: its flank at the top, and 3 m a metre more for gullies and the crater's walls. The first number, 3 for all, came from five bodies whose steepest place had 2.1. The orchestrator's review asked for the limits instead: of 1,200 pins of other widths and heights the steepest reaches 4.1, which is 85% of what that one is allowed. With 3 for all, 668 heights of such pins lay outside, by up to 7.9 m; now none does.
- **Craters' peaks and rims** (these too came with the first part): every Node that touched a peak or a rounded rim took all of it, and an old rim is rounded over a third of the way to the middle. Now each takes what lies between its nearest and its farthest place.

How high they are on steep volcanoes, against the Node's side, mean and most of 160 Nodes, taken with 3 m a metre for all (by its own shape a natural one has some 3.4 to 3.7):

| Node | Before | Now |
| --- | --- | --- |
| 611 m, a body like Earth | 2.4, 5.7 | 1.7, 3.0 |
| 153 m | 7.0, 21.8 | 3.5, 5.5 |
| 76 m | 13.2, 43.4 | 4.0, 5.6 |
| 12 m, a body of 1,000 km | 40.8, 186.4 | 4.2, 6.4 |

Slots of the Tile Pool and millions of triangles in view, the eye at rest, on the coarse ground without rivers, both with the pixel error that no longer swings:

| | High before, now | Low before, now |
| --- | --- | --- |
| Eye height on a moon 4.05 billion years old | 1,578, 834; 3.2, 1.8 | 1,434 at 11.2 pixels, 1,614 at 8.0 |
| 300 m over it | 842, 666; 1.6, 1.3 | 1,738 at 8.8, 1,414 at 8.0 |
| At the foot of a steep volcano | 1,566, 1,410; 3.3, 3.0 | 1,586, 1,586, both at 11.7 |
| On its flank | 1,418, 1,330; 2.9, 2.8 | 1,842, 1,782, both at 10.7 |

At Low the pool was full, so what is saved goes into finer ground. **Where a body has rivers next to nothing changes:** small Nodes there take their Bounds from nine heights and always did. Fire Islands in the game draws the same picture, pixel for pixel, with 1 to 2 % fewer triangles, and Thousand Islands gains nothing. 300 m over the moon a few of the smallest craters no longer show: they did only because the ground was finer than the settings ask for.

None of 53 million heights lay outside on five bodies with volcanoes and islands, none of 72 million on three with craters, and no bit of 4,400 Surface Chunks and 1.8 million places changed. `NodeBoundsLimit` holds steep volcanoes, islands and craters to six sides and 100 m now. On the smallest body there is, one Node in 4,000 is still 1.6 times over that, where many craters overlap.

**Tried and left out:** saying a larger error for grids over 250 m, so that more craters show from orbit. High took 1.53 times the Nodes at 2 m, and from orbit nothing changed: a grid step was three pixels already.

## Second part: terraces, bays and peaks

One young crater, 93 km wide, on the same body, High, 2,048 slots, the eye still; counted without a GPU:

| Where the eye is | Without it | With it |
| --- | --- | --- |
| 90 km up | at rest after 3 s, 462 slots in use | 3 s, 462 |
| At the foot of its wall, 900 m up | 2 s, 478 | 3 s, 502 |
| Before its peaks, 1.2 km up | 2 s, 450 | 2 s, 458 |

- **Bounds first were far too large there,** up to 60% of the depth for a Node however small. The eye counted as inside of hundreds of Nodes, 1,050 to 1,950 slots were in use, and the selection swung between 9.9 and 11.4 px for ever. They now follow how far the noises can change within the Node: 0.2 to 4.3 times as high as it is wide in the mean, by level. No test had asked whether Bounds are too large; `NodeBoundsLimit` does now, for craters and islands.
- **Smooth, they looked like dough from 20 km and nearer,** as the orchestrator's review said beside a photograph of Copernicus. Rough slopes mend that. How much the brightness varies, seen from the same angle and the peaks as large: on the peaks 0.63 against 0.70 in the photograph, on the wall 0.60 against 0.76, on the floor 0.23 against 0.35.
- **What they cost,** without a GPU, on a moon 4.05 billion years old at High: from 90 and 20 km nothing, on the rim 998 slots instead of 766, at the foot of the wall 826 instead of 490, on top of the peaks 1,166 instead of 690. All come to rest. At Low only on top of the peaks the ground gets coarser than asked, 9.7 pixels instead of 8.
- **Lit slopes looked like combs** from 28 km, in upright bars as wide as the grid's steps. Drawn on the processor they were there with the game's grid and gone with a finer one: a ridge got fewer than five points, and its slope turned round from one to the next. Ridges are now rounder on a coarse grid and begin at four steps. The review also found that steps of the wall were measured twice as wide as they are, and so began at one and a half points.
- **Its depth is that of the formula,** 4.05 km from rim to floor at 93 km. It looks flatter than its neighbours because it is: a 23rd of its width, against an eighth in one of 20 km.
- **On the rounded rims of old ones** a small Node still took hundreds of metres. It now goes by the height in its middle and the steepest climb there: 42 m wide, 407 m high at most before, 246 m now.
- **They held** at 4.6 million heights in and around one, at 50 million on the rims of five, 30 to 150 km wide, and the stated error at 84,000 points.
- **Looks that were left out:** steps without a shift ran round it like the seats of a stadium; without softer faces on a coarse grid the sunlit wall showed rows of dots; fading them out early instead left a smooth bowl from 90 km up. Terraces shifted by the finer noise alone wound like worms, and peaks along the zero lines of one noise closed into rings: a plan view of six Seeds showed both at once.

### Time, and a bar that rim and peaks miss

A Surface Chunk against plain ground, the mean of levels 4 to 17, one thread, nothing else running (2026-12-30):

| | Before | With terraces and peaks | And rough slopes |
| --- | --- | --- | --- |
| Over a moon 4.05 billion years old | 1.41 | 1.58 | 1.68 |
| In a crater 93 km wide, 800 million years old | 1.38 | 1.62 | 1.82 |

**The bar of 1.5 is missed.** It was set before rough slopes, and stays for bodies without rough large craters and for places without one. For rough ones the orchestrator set another on 2026-12-30, after these times were known: at most 1.75 over the moon and 1.9 in the crater, and a landing there may take no longer than on the home world or in River Country. A moon has no plants and no rivers, so its ground may take more of what others spend elsewhere.

**Of that second bar the landing is missed on the rim and on the peaks,** and let pass. Seconds until the ground rests, set down cold, on the processor alone with four workers, one run each:

| | High | Low |
| --- | --- | --- |
| The bar: the slower of the home world and River Country's first ground | 1.90 | 3.48 |
| Crater, floor | 1.81 | 3.08 |
| Crater, foot of the wall | 1.86 | 3.26 |
| Crater, rim | 2.36, missed by 0.46 | 3.89, missed by 0.41 |
| Crater, peaks | 2.80, missed by 0.90 | 4.41, missed by 0.93 |

- **A flight down** in 12 s from 400 km, to floor and rim, finds the ground at rest on arrival, as on the other two. On the way it falls behind farther for a moment: up to 64 Chunks asked for at once, against 16 to 20.
- **Why it was let pass:** rim and peaks load more because they show more, 998 and 1,162 Chunks at High against 862 at home. Coarser ground there would take away the look that was agreed to.
- **What limits it** is that 8 Chunks a Frame are taken in (`TerrainOptions.MaxIntegrations`), 480 a second. If a Chunk cost nothing, the rim would still need 2.08 s at High. A game that needs it sooner looks there first. Working out a crater's single noises together, as `EightNoises` does for eight, would save time of a Chunk but not close this gap.
- **Only Grey Moon in the sample has craters,** so no other world pays for this.
