# River Network

Status: built (W5d, with W5e's first steps, [results](../plans/worlds-results-rivers.md)), all of them carve the ground through `RiverField` (W5e, [results](../plans/worlds-results-river-ground.md)) · Package: `CaelithasEngine.Procedural` (`RiverNetwork`, `RiverReach`, `RiverContact`, `RiverEnds`, `RiverField`, `RiverStretches`, `ValleyShape`, `HillNoise`, `SpaceBending`, `BodyWaters`, `LargeRivers`, `RegionRivers`, `SmallRivers`, `RiverCells`, `HillsFoot`, `RiverShape`) · Extends [planet-drainage.md](planet-drainage.md)

Rivers as curves, with their water, width, depth and level (`RiverNetwork`, `RiverReach`, `BodyWaters`). It carves no ground itself: that is `RiverField`'s, below. Its shapes are fitted to [591,000 half bends of real rivers](../research/river-shapes.md).

**Two parts:** a body's [large rivers](#large-rivers), once for the body, from [the waters every region holds](planet-drainage.md#waters-every-region-holds), and the smaller ones and small lakes of [each Bake Region](#a-regions-rivers). Both are the same kind of curves.

## The curves

| Decision | Why |
| --- | --- |
| **A river is a run of nodes from its mouth up,** one a fine cell. At a confluence the branch with more water goes on, the other ends there | From mouth to source without a search, and 20 bytes a node: no node needs to name its neighbours |
| **A branch comes in at an acute angle, downstream,** and not at a node but along the river's next stretch, by where it comes from (`RiverNetwork.PlaceOfJoint`): from behind near the node, from beside the next cell near that one, and from the left and right not at the same place. On a river's last stretch in its first two fifths, as that ends where it touches the other river. It winds right up to there. At its source it may set out to either side | Branches from the middle of one cell to the middle of the next were straight sticks in eight directions, and met in stars. On photographs small rivers wind to the last bend before they join, a kilometre and more apart ([Red Rock River](../research/river-shapes.md)). By a hash two came in at one place, or crossed each other's way to it |
| Width `7.2 · √Q` metres in the mean ([banks](river-banks.md)), depth `0.27 · Q^0.4` | [Why not the published 0.30](../research/river-shapes.md#depth) |
| **A cubic B-spline over the nodes,** each up to a fifth of a cell beside its cell's middle | Hides the grid. Moved farther, rivers would cut through more hills |
| **Bends aren't stored.** Between two nodes a river makes a whole number of them, some 12 widths long, each half with a size and length of its own by a hash; they lean, and strong ones close into loops | A reach needs only its own few numbers, so any Node gets the same bits, and a river of 10 m has 90 bends between two nodes. Stored they would take 19 MB a region in the middle and up to 139 |
| **How much a river winds changes slowly over the body,** by noise, and less on steep ground and in wide rivers | Real rivers have straight and winding parts tens of kilometres long |
| **Space itself is bent,** by noise of 3.1 and 1.3 km and up to about 1 km where the ground is rugged, a tenth of that where it is even, and every river is taken along (`SpaceBending`), in four steps so that it doesn't fold | Valleys wind over some kilometres. When each river was bent by a rule of its own, rivers crossed; one bending for all keeps apart what is apart and together what meets |
| **A side river ends where its bends first touch the river it joins,** or a larger side river on its way there, at the height that has there. `RiverEnds` finds all of a network once, in pieces, and keeps 8 bytes a river; the solves don't need them, so they are found beside those. So does one that touches a larger river on its way into the same cell of a lake or the sea | Rivers run side by side before they meet, so their bends touch before their courses do: in nature that is the confluence. Without it 43 pairs in 1,000 reaches crossed, now about 0.5 [(measured)](../plans/worlds-results-rivers.md#where-side-rivers-end) |
| **A side river falls steeply first and flatly last** | Real ones do, and else it comes in on a dam over the other's valley floor |
| **A river too wide for a bend in one cell winds only by its course:** on Earth bends fade out from 0.8 to 1.6 km of width | Such rivers wind 1.04 times there. The limit is in cells, 12.5 widths against one: on a body with a radius of 30 km it lies at 4 to 7 m, so there no river of the default width has bends of its own |
| **The smallest river is a Recipe value** (`BodyRecipe.SmallestRiver`, 10 m). No map or solve depends on it, so none is made anew for it | A body with a radius of some 30 km has next to none as wide as that, and an empty network is right where there is none. A game may ask for narrower ones, or for none. If it asks for no valley narrower than the large rivers (100 m on Earth), regions have none of their own and no Node waits for solves farther off (`SmallRivers.AreOn`) |

## Large rivers

| Decision | Why |
| --- | --- |
| **A large river's water is the coarse map's, everywhere.** It grows evenly from where the river enters a coarse cell to where it leaves | Fine ground sends one river of 100 to 300 m in ten another way, so what is routed there can't say what a large river carries. Width and level agree at every region's edge by construction ([#385](https://github.com/ShyRed/CaelithasEngine/issues/385)) |
| **A small river that joins a large one adds nothing,** as the coarse map has counted its water. A large one that finds no way but into a river that isn't its own ends there as well, and the other carries at least as much from there on | Else that water would be counted twice. Some 30 to 50 of 11,000 steps a body end in another's river, and none may shrink there |
| **The level `HeldWaters` holds is the water's surface;** the bed lies below it by the depth | Ground beside it is kept above that level and no higher, and the heights it is fitted to come from satellites, which see water and not beds |
| **Rivers come down to the foot of the hills beside them** (`HillsFoot`), where the water below lets them. A fine cell's height is the mean of 10 km, and a river that lies on it has no higher land beside it | Hills stand on their river's level, so each river had a rim and its source a ring, from some kilometres up like a mole's run. One in a thousand lies over 100 m below that foot, in a gorge up to 600 m deep: water is routed over two octaves of the hills' noise, and they stand on four |
| **In the sea a river has the sea's level and no land of its own,** from its mouth back to the last land. One that would end on land goes on to sea at most 8 km off (`RiverNetwork.MeetSea`) | Ground beside a river is kept above it, so each large one [ended in a tongue of land](../plans/worlds-results-rivers-sea.md#a-river-ends-in-the-sea) |
| **The surface never rises on the way down:** where water ahead is held higher, the river is raised to it | Where rough mountains can't be cut deep enough, a river is dammed ([how much](../plans/worlds-results-rivers.md#rivers-above-their-ground), mended by W5e) |

## A region's rivers

`RegionRivers` makes them from a region's finished ground and the solves it needs, with two more layers of each: `ways` and `flow`, 8 bytes a cell. Every solve keeps them since `region-erosion`'s version 3; plain ground, also that of a stage that failed, has no rivers.

**What a cell holds follows from the cell alone,** whichever region asks. So neighbours read one river where it goes from one into the other, to the bit, without telling each other anything.

| Of a cell | Rule | Why |
| --- | --- | --- |
| **Water** | The mean of the solves that share in it, as for its ground | Both see all of a small river's land in their margins and nearly agree |
| **Way** | Where the solve of the cell's own region sends it. If finished ground doesn't fall that way, the steepest way down | Every step goes down on ground that is the same for all. Only where the mean of two solves leaves a pit can a circle close; it is cut open at its lowest-numbered cell, and that river ends on dry ground |
| **Level** | The finished ground's own height, or its lake's, but no higher than any of the twelve cells before it; then down to the hills' foot as far as the next two cells let it | Where two solves are mixed, hollows are left on rivers' ways, up to twelve cells long. The river cuts through the sill behind one, by up to 190 m, once or a few dozen times a body. A pass along whole rivers would need ground far outside the region |
| **Lake** | A hollow of four cells and 5 m of depth or more (where a body asks for water in lakes, [otherwise](lakes.md#small-lakes)). Its level is the one it has in the solve of the region that holds its lowest-numbered cell, or in the cell's own solve if that one has no such hollow. Beside a held river or lake that stands higher than the ground, it is that water's | A lake that both solves see has one level on both sides |
| **Smaller hollow** | A river runs through it at the level of its sill | |

- **A river ends** in the sea, in a lake or in a river, and begins in the lake it leaves. One that reaches a large river ends on that one's curve and adds nothing, as the coarse map has counted its water.
- **A region looks at 27 rows around itself.** Within six rows of an edge both sides hold equal reaches; farther out a piece is cut (`RiverEnd.Cut`).
- **Until a needed solve is there,** the cells that need it have no rivers, and those of up to 21 cells around may still change. `RegionRivers.IsFinal` says where they won't.
- **None begins on a steep volcano** ([body-landforms.md](body-landforms.md#steep-volcanoes)): it has gullies of its own, and a valley would take the place of its flank. Rain sinks into it and comes out as rivers at its foot. One from beyond goes on over it.
- **No level rises** at any of 7.9 million reaches of six whole bodies, and a test follows every way on two. Should a hollow ever be longer than twelve cells, the water climbs evenly over that reach of some 10 km, and its bed with it. It never leaps.
- **Once all solves are there that some wanted Node needs,** a region's exact ground and its rivers are made anew (`SmallRivers`). Not with every solve that comes: that took up to nine rounds a region, a tenth of a second or two each. Each step of the drawn ground takes in the rivers of the solves there are. The ends of those that can't change are taken over, as finding them takes the longest.
- **A Node waits for the solves within 26 cells,** 5 for the rivers that can reach it and 21 for what those depend on (`BakeRegions.Looks`). That is nine solves at most, as before, and one in a region's middle.
- **A river can run dry:** in the mixed rows, or where a way was changed, less water may go on than came, and below the smallest width it ends on dry ground (`RiverEnd.DryGround`, [how often](../plans/worlds-results-rivers.md#third-part-a-regions-rivers-and-small-lakes)).
- **A river can lose water at a node,** where the way a region works out leaves the coarse map's: one came 80 m wide and went on 56 m wide, and one brought 2.3 times the water of the large river it joined. Large rivers keep the coarse map's water, so the two don't add up there. A river's water changes evenly from node to node, so its width has no step, and the largest that feeds a large river's source, or has more than it, comes to that one's width. Its depth follows the same water. That hides the mismatch and doesn't mend it.

## What others ask

**For what is put on the ground later,** such as Stamps: `BodyWaters.Near` says in some microseconds whether a held river, however narrow, a lake or a shore is at a place or in a cell beside it.

**Waterfalls** are reaches that fall by 400 m and more on ground of Earth's heights, 7 to 30 of some 55,000 a body (`RiverReach.IsWaterfall`, with `Fall`). They stand where hard rock or a steep coast left a step. W6c draws them, and says where in the reach the water falls.

**Deltas and rivers with many arms** are deferred.

## `RiverField`

One pure function (W5e). It carves Surface Chunks and feeds heights, collision and `ISurface.SampleLiquid` ([water.md](water.md)). Rivers are Gameplay Output end to end, so boats, fords and swimming agree on every machine.

| Decision | Why |
| --- | --- |
| **Rivers make the small hills,** not noise: they rise with the distance to the rivers near by, and gullies run down them | Noise has hollows and no valleys, so a river in it looks laid on |
| **All near rivers count, nearer ones more,** also for banks. Nothing is picked | A picked one leaps where two are equally near, by up to 3 m in the first trials |
| **Floors, slopes and how both vary along a river are fitted** to 46,000 profiles across real rivers, all in `ValleyShape` | [Copernicus heights](https://registry.opendata.aws/copernicus-dem) of eight places. They say little of land with under 60 m of relief, as trees count as ground, and of floors under 100 m |
| **Nothing is kept:** what is near a place is laid out in room each thread has of its own, for three bodies at a time (`RiverStretches`). It has a fixed size and is given out in a circle | A body's bends would take over 100 MB, a list of what is near where 4 MB and more than a second. Bends differ in length up to 25 times, so room for each would grow for long |
| **Rivers narrower than the smallest leave a dry valley,** down to half as wide unless the Recipe says (`BodyRecipe.SmallestValley`; as wide as the smallest river for none) | Real hills have up to twice as many valleys as rivers of 10 m make. Dry ones follow the river's course and not its bends, and need no ends |
| **A river's bank reaches 60 m and four widths,** 260 m at most | A brook doesn't flatten the land as far as a wide river |
| **Hills beside a river reach only as high as the land around** where it can't come down to their foot | Else they stand over it like a rim, seen from some kilometres up |
| **Each place asks its region's small rivers and the body's large ones** (`RiverCells`), in the order of their cells | Two regions sum the same rivers, and sums differ by their order. They find the same bits up to 4.5 cells over their edge; no Node looks farther than four |
| **The place and the ground are apart** (`Look`, `Height`) | A drawn step works out two states of the ground, and the rivers only once |
| **Ends are found on several threads,** all rivers of equal depth in the tree at once (`RiverEnds`) | On one, a new body's first exact ground came 22% later. The order doesn't matter |
| **Small rivers and dry valleys are only in ground whose points lie 2.1 km apart or closer** (`RiverField.HoldsSmall`, `ValleyShape.Holds`): as far as crests stand from a river. By a Node's level and not by the grid drawn of it | Coarser points can't hold such a valley, only a dent here and there, and laying out every river between them was half of what the small rivers cost a landing. Large rivers' valleys are in every level. Drawn so, far ground lies within its Level Error as before |
| **How far bends lie off a stretch is found, not proven:** 0.77 of what is allowed at most, of two million on four Seeds. So are no leaps of over 2 cm in 90 million ways of 3 m | Space bends them, and that has no useful bound |

**How a place lies to its river** comes with the level (`RiverWater`): how far from the middle, on which side, and the river's width. It is that of the river whose water is nearest, along the same straight pieces that carve the bed, so what is drawn from it ([water.md](water.md#rivers-the-grid-is-too-coarse-for)) lies in the bed and not beside it. It may leap from one river to another where they meet; heights and levels don't read it.

**Light on far ground:** a Node's normals come from its own points, and from 620 m between those on some noise is added for the hills they miss (`RiverField.GrainOf`), or land would look smooth from orbit.

## Sources

[river-shapes.md](../research/river-shapes.md) · [erosion-and-hydrology.md](../research/erosion-and-hydrology.md) · [ADR 0006](../adr/0006-pure-deterministic-generators.md) · [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) · [ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md)
