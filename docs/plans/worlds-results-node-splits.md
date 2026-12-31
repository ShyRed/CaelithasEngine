# Worlds results: per-Node splits

What W2h of the [Worlds phase](worlds.md) built and measured. Brief: [worlds-sessions-runtime.md](worlds-sessions-runtime.md#w2h-per-node-splits). Design: [terrain-detail.md](../design/terrain-detail.md#per-node-splits).

**Built:** `ISurface.NodeError`, a Node's own reach and morph range in the selection, and one shared range along edges whose Nodes differ ([design](../design/terrain-detail.md#per-node-splits)). No Surface reports rough Nodes yet, so today's ground is selected and drawn as before; W5e's channels come first.

**A net of rivers,** 71 of 600 m by 25 m and 160 of 120 m by 6 m within 400 km, on the dawn sample's ground, in Nodes selected over the whole body (calculated on the CPU, the sample's reach from high up):

| Height | No rivers | Rivers | 24 canyons, 500 m deep and 2 km wide |
| --- | --- | --- | --- |
| 1.7 m | 552 | 573 | 675 |
| 300 m | 516 | 531 | 639 |
| 5 km | 780 | 780 | 921 |
| 50 km | 654 | 654 | 759 |
| 400 km | 390 | 390 | 390 |

At 1080p on the full grid; at Low (360 lines, half grid) rivers add up to 5 % and canyons up to 28 %. While every river counted, however shallow, the same net added up to 41 %.

**The rivers of real regions,** from 10 m width on, as [W5d](worlds-results-rivers.md) lays them: Seeds 47 and 1, of each the two wettest regions, one of the wettest tenth and one of the wettest third, with 4,200 to 15,000 pieces of small rivers each and the large ones near. From 32 places beside rivers, in 8 directions each, Nodes in view (calculated on the CPU, channels alone, without banks or valleys). "More" is the mean of each Seed, then the most in any view:

| Height | 1080p, full grid | More with rivers: mean, most | Low: 360 lines, half grid | More with rivers: mean, most |
| --- | --- | --- | --- | --- |
| 1.7 m | 157 | 8 and 13; 33 | 195 | 6 and 10; 21 |
| 300 m | 147 | under 1; 9 | 176 | 1; 9 |
| 5 and 20 km | 141 to 149 | 0 | 151 to 173 | 0 |

At Low that is at most 43,000 triangles more. An AMD integrated GPU (RDNA 2) takes 1.45 ms for 279,000 of them, pixels included, so rivers cost it about 0.1 ms, at most 0.2 ms [calc]. Wide valleys cut deep would need a count of their own.

**Towards a canyon,** from 60 km to 1.5 km in 3,000 steps at 1080p, 300 points of its ground, drawn as the shader does: how far each lies from the ground, and its largest jump from one step to the next, in pixels (CPU).

| Canyon | One error per level: off, jump | Per Node: off, jump |
| --- | --- | --- |
| 500 m deep, 2 km wide | 1.5, 1.0 | 1.0, 0.8 |
| 100 m deep, 300 m wide | 3.3, 2.9 | 1.8, 0.9 |
| 200 m deep, 100 m wide | 38.6, 37.4 | 5.2, 3.1 |

**Today's ground costs the GPU what it did.** On an AMD integrated GPU (RDNA 2) at Low, 1280 × 720, world 12 from orbit, which draws the most terrain, alternating launches in the GPU's faster state: a Frame takes 15.74 and 15.75 ms against 15.74 and 15.75 on `main`, the depth pre-pass 1.45 ms in all. The first version cost 0.1 ms there, as every vertex carried the path for mixed edges, even behind a branch. So only the pipelines for changing ground have it.

**What it costs the processor.** The first version made every selection dearer though no Surface has rough Nodes: each new Node was asked some twenty times, all of them again after a step, and each kept a morph range of its own. Now a Surface whose six roots aren't rough is asked no more (`DetailView.IsRoughAnywhere`), and a level shares one range. Medians in the Bench on the main machine, four to five alternating runs a side:

| Benchmark | Before W2h | W2h | Now |
| --- | --- | --- | --- |
| `Surface.Select20Levels`, the camera moves a metre | 24.3 µs | 29.4 µs | 26.7 µs |
| `Surface.Select20LevelsBare`, on a sphere without liquid or noise | 163 µs | 203 µs | 180 µs |
| `Surface.SelectMoving`, 20 m a Frame | 29.1 µs | 35.3 µs | 31.2 µs, within the noise |
| `Surface.SelectAfterTeleport`, nothing cached | 75 µs | 101 µs | 86 µs |
| `Surface.SelectAfterStep`, the Frame in which a step is over (new) | 29.0 µs | 63.4 µs | 28.5 µs |

Keeping what is known of rough ground apart from the cached spheres, for smaller entries, gained nothing and is left out. What is selected has the same bits as before, with rough ground and steps too: 6.4 million Nodes of 9,600 views, compared by hash.

**The picture is unchanged:** at the home's five stops and two of the body of Seed 47, at High and at Low, it differs from `main` by no more than `main` from itself.

**Terrain's pixel error under the Render Scale** ([#204](https://github.com/ShyRed/CaelithasEngine/issues/204)). A CPU probe compared counting rendered pixels, as built, with counting output pixels: 12 places a ground, at 1.7 m, 300 m and 5 km, 4,000 points each on the drawn triangles, and how far each lies from the ground, in output pixels at 1080p.

| Ground | Scale, grid | Nodes selected | 99 % within | Largest | Nodes by output pixels | 99 % within | Largest |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Dawn sample | 50 %, full | 485 | 0.46 | 0.97 | 485 | 0.46 | 0.97 |
| | 50 %, half | 667 | 0.75 | 1.5 | 1,555 | 0.47 | 1.1 |
| Body of Seed 47, coarse | 67 %, full | 528 | 0.16 | 0.72 | 739 | 0.14 | 0.36 |
| | 50 %, half | 1,748 | 0.18 | 0.54 | 5,366 | 0.11 | 0.29 |
| A rugged moon, 1,700 km | 67 %, full | 621 | 0.19 | 0.90 | 1,028 | 0.16 | 0.64 |
| | 50 %, half | 1,765 | 0.21 | 0.70 | 5,068 | 0.11 | 0.36 |

At 2160p the largest was 2.2 output pixels, on the dawn sample's half grid.

## Three levels and not two

A Node asks how rough the ground in it and around it is on the levels below. W2h asked two. CI then found a trench that counts as rough only three below, by chance ([#673](https://github.com/ShyRed/CaelithasEngine/issues/673)): a Node two steps away stayed whole and held back those over the trench. Random views at up to 30 km and 3 to 64 px, 120,000 for each row and CI's case the first of them, of a trench 20 m to 2 km deep near the camera (CPU, 2026-12-31). How much a Node shows is by the nearest of its ground, not by its bounds:

| Levels asked | Views that hold a Node over it back | Worst, times the accepted error | Nodes over the accepted error | Nodes | Questions |
| --- | --- | --- | --- | --- | --- |
| 2 | 1.0 % | 1.90, CI's case | 198 | | |
| **3** | 0.3 % | 1.29 | 15 | +0.17 % | +45 % |
| 4 | 0.1 % | 1.00 | 0 | +0.23 % | +90 % |
| 3, and a Node reaches 1.25 sides farther instead of 1 | 1.5 % | 1.29 | 15 | +0.9 % | +51 % |
| All, and 1.5 sides | 0.1 % | 1.00 | 0 | +3.7 % | 10 times |

A Node that counts as rougher should show no more than the accepted error, and one that doesn't may show twice. So three do, and what is left gets less with each level: a Node splits within its own side in any case, and that doubles.

**A share of its reach says nothing about what a Node shows.** The reach holds a side that only the Nodes around it need. A test that allowed no Node to be held back under 0.6 of it failed once more in 20,000 views, at 0.54, where the ground was as fine as asked for.

**On a planet with a steep volcano,** near it, a selection takes 0.3 to 0.8 % more Nodes, at Low as at High. From nothing it takes 0.13 to 0.22 ms longer, of 0.5 to 0.9 ms; walking, or flying 20 m a Frame, 0.1 to 0.4 µs longer in the mean, of 80 to 100, and up to 1.5 in the median (both kinds by turns in one process, desktop processor). One with rivers alone has no rough Nodes, so nothing changes there.
