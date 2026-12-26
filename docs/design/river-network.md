# River Network

Status: the large rivers built (W5d, [results](../plans/worlds-results-rivers.md)); a region's smaller rivers next (W5d), `RiverField` designed (W5e) · Package: `CaelithasEngine.Procedural` (`RiverNetwork`, `RiverReach`, `BodyWaters`, `LargeRivers`, `RiverShape`) · Extends [planet-drainage.md](planet-drainage.md)

Rivers as curves, with their water, width, depth and level (`RiverNetwork`, `RiverReach`, `BodyWaters`). Nothing is drawn and no ground is carved by it: that is `RiverField`'s, below.

Its shapes are fitted to [591,000 half bends of real rivers](../research/river-shapes.md).

**Built: a body's large rivers,** once for the body, from [the waters every region holds](planet-drainage.md#waters-every-region-holds). The smaller ones of each region come next.

| Decision | Why |
| --- | --- |
| **A river is a run of nodes from its mouth up,** one a fine cell. At a confluence the branch with more water goes on, the other ends there | From mouth to source without a search, and 20 bytes a node: no node needs to name its neighbours |
| **A large river's water is the coarse map's, everywhere.** It grows evenly from where the river enters a coarse cell to where it leaves | Fine ground sends one river of 100 to 300 m in ten another way, so what is routed there can't say what a large river carries. Width and level agree at every region's edge by construction ([#385](https://github.com/ShyRed/CaelithasEngine/issues/385)) |
| **A small river that joins a large one adds nothing,** as the coarse map has counted its water. A large one that finds no way but into a river that isn't its own ends there as well, and the other carries at least as much from there on | Else that water would be counted twice. Some 30 to 50 of 11,000 steps a body end in another's river, and none may shrink there |
| **The level `HeldWaters` holds is the water's surface;** the bed lies below it by the depth | Ground beside it is kept above that level and no higher, and the heights it is fitted to come from satellites, which see water and not beds |
| **The surface never rises on the way down:** where a lake at the end stands higher, the river is raised to it | Needed only beside a lake that stands higher than its banks can be raised |
| Width `7.2 · √Q` metres, depth `0.27 · Q^0.4` | [Why not the published 0.30](../research/river-shapes.md#depth) |
| **A cubic B-spline over the nodes,** each up to a fifth of a cell beside its cell's middle | Hides the grid. Moved farther, rivers would cut through more hills |
| **Bends aren't stored.** Between two nodes a river makes a whole number of them, some 12 widths long, each half with a size and length of its own by a hash; they lean, and strong ones close into loops | A reach needs only its own few numbers, so any Node gets the same bits, and a river of 10 m has 90 bends between two nodes |
| **How much a river winds changes slowly over the body,** by noise, and less on steep ground and in wide rivers | Real rivers have straight and winding parts tens of kilometres long |
| **A river too wide for a bend in one cell winds only by its course:** on Earth bends fade out from 0.8 to 1.6 km of width | Such rivers wind 1.04 times there. The limit is in cells, 12.5 widths against one: on a body with a radius of 30 km it lies at 4 to 7 m, so there no river of the default width has bends of its own |
| **The smallest river is a Recipe value** (`BodyRecipe.SmallestRiver`, 10 m). No map or solve depends on it, so none is made anew for it | A body with a radius of some 30 km has next to none as wide as that, and an empty network is right where there is none. A game may ask for narrower ones, or for none |

**For what is put on the ground later,** such as Stamps: `BodyWaters.Near` says in some microseconds whether a held river, however narrow, a lake or a shore is at a place or in a cell beside it.

**Waterfalls** are reaches that fall by 400 m and more on ground of Earth's heights, 7 to 30 of some 55,000 a body (`RiverReach.IsWaterfall`, with `Fall`). They stand where hard rock or a steep coast left a step. W6c draws them, and says where in the reach the water falls.

**Deltas and rivers with many arms** are deferred.

## `RiverField`

One pure function (W5e). It carves Surface Chunks and feeds heights, collision and `ISurface.SampleLiquid` ([water.md](water.md)). Rivers are Gameplay Output end to end, so boats, fords and swimming agree on every machine.

## Sources

[river-shapes.md](../research/river-shapes.md) · [erosion-and-hydrology.md](../research/erosion-and-hydrology.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) · [ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md)
