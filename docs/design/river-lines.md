# Rivers from far above

Status: built · Package: `CaelithasEngine.Procedural` (`RiverLines`, `RiverSight`) · Extends [water.md](water.md#rivers-the-grid-is-too-coarse-for)

Where a Node's points lie too far apart to find a river's bed, its water is drawn as a line from what each sample says of the river. A triangle shows a line only if all three of its corners know the river. A place asked by itself knows a river as far as its banks reach, 260 m at most, and from 90 km up the points of an Earth-sized body lie 0.6 to 1.2 km apart, from 1,200 km 5 km. So most of each river was missing ([#635](https://github.com/ShyRed/CaelithasEngine/issues/635)).

| Decision | Why |
| --- | --- |
| **A far Node lays each river once and tells all samples within about two steps of its grid** (`RiverLines`), in place of what they know themselves | Looked for from each sample, a river farther off than its banks costs laying out every bend between, and beyond 3.3 km nothing is looked at |
| **From 60 m between points on,** less on a small body as its cells are smaller. Finer Nodes are as they were, to the bit | That is where a brook's banks no longer reach all corners of a triangle it runs through |
| **As straight as the grid can show it.** Bends are there in full from four steps of the grid a bend on, and gone at two; the course itself goes in steps of the grid. Where bends show, banks swell as they do near by | Samples of a tighter bend say left and right by chance, and the line breaks or becomes a patch |
| **Which rivers: by the water they carry against the grid,** not by their banks: none below 1/40 of a step, from 1/20 on as wide as they are (`BodyList.LeastFarRiver`). Half as wide ones are known but not drawn | Water changes evenly along a river, so none comes and goes on its way, and it fades in with the Node's morph. From 90 km none is narrower than 30 m, and from 1,200 km than 120 m: on satellite pictures with pixels of 30 m rivers are [found from one pixel on](https://zenodo.org/records/1269595). A planet under a net of blue threads looks wrong |
| **Small rivers are lines only in Nodes that have them in their ground too** (`RiverField.HoldsSmall`), and fade out into the first coarser one. A view asks for no region's solve | Only land near a player or a landing place is solved. From higher up the border between solved and unsolved land would show |
| **A side river's line goes on along the river it joins,** under that one's line | One that ended at the joint would end up to a step of the grid before it, and one that went straight on would come out on the other side |
| **A side arm is a line of its own from half a step of its river's width on,** and below that its water is in the main one | Else a river would be thinner beside its islands than above them |
| **What a sample says follows from its place, the grid and the rivers alone,** in whatever order they are laid | Nodes beside each other agree on their edge to the bit, or lines would break there |
| **A sample goes by no river where it would only show a false line:** where one beside it goes by another river on its other side, and its own river's line doesn't reach it | The distance passes zero between the two, and short spurs stood out beside joints. Not on a Node's edge, as each Node knows only its own side there |
| **A sample that happens to lie in the bed of a river drawn as a line is dry** | It would show a pond as wide as the grid |
| **Visual Output.** Heights, `SampleLiquid` and who swims or floats where don't read it. No Generator's output holds it, so no Version or Look Revision moves | A Surface Chunk is built when it is needed and never kept in the Asset Cache |

