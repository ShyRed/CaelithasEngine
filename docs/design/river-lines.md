# Rivers from far above

Status: built · Package: `CaelithasEngine.Procedural` (`RiverLines`, `RiverSight`) · Extends [water.md](water.md#rivers-the-grid-is-too-coarse-for)

Where a Node's points lie too far apart to find a river's bed, its water is drawn as a line from what each sample says of the river. A triangle shows a line only if all three of its corners know the river. A place asked by itself knows a river as far as its banks reach, 260 m at most, and at High the points of an Earth-sized body lie 0.3 km apart from 90 km up and 2.4 km from 1,200 km. So thin rivers broke into dashes, and from higher up nearly all did ([#635](https://github.com/ShyRed/CaelithasEngine/issues/635)).

| Decision | Why |
| --- | --- |
| **A far Node lays each river once and tells all samples within about two steps of its grid** (`RiverLines`), in place of what they know themselves | Looked for from each sample, a river farther off than its banks costs laying out every bend between, and beyond 3.3 km nothing is looked at |
| **From 60 m between points on,** less on a small body as its cells are smaller. Finer Nodes are as they were, to the bit | That is where a brook's banks no longer reach all corners of a triangle it runs through |
| **As straight as the grid can show it.** Bends are there in full from four steps of the grid a bend on, and gone at two; the course itself goes in steps of the grid. Where bends show, banks swell as they do near by | Samples of a tighter bend say left and right by chance, and the line breaks or becomes a patch |
| **Which rivers: by the water they carry against the grid,** not by their banks: none below 1/24 of a step, from 1/12 on as wide as they are (`BodyList.LeastFarRiver`; infinity draws none). Half as wide ones are known but not drawn | Water changes evenly along a river, so none comes and goes on its way, and it fades in with the Node's morph. At High that is what the shader shows no full line of anyway, 25 m from 90 km up: with a higher limit a river would fade away towards the picture's edge, where coarser Nodes begin. Medium and Low, with coarser grids, show fewer. On satellite pictures with pixels of 30 m rivers are [found from one pixel on](https://zenodo.org/records/1269595). A planet under a net of blue threads looks wrong |
| **Small rivers are lines only in Nodes that have them in their ground too** (`RiverField.HoldsSmall`), and fade out into the first coarser one. A view asks for no region's solve | Only land around an eye lower than 1,000 km and at landing places is solved. From higher up the border between solved and unsolved land would show |
| **A side river's line goes on along the river it joins,** under that one's line | One that ended at the joint would end up to a step of the grid before it, and one that went straight on would come out on the other side |
| **A side arm is a line of its own from half a step of its river's width on,** and below that its water is in the main one | Else a river would be thinner beside its islands than above them |
| **What a sample says follows from its place, the grid and the rivers alone,** in whatever order they are laid | Nodes beside each other agree on their edge to the bit, or lines would break there |
| **A sample goes by no river where it would only show a false line:** where one beside it goes by another river on its other side, and its own river's line doesn't reach it | The distance passes zero between the two, and short spurs stood out beside joints. Not on a Node's edge, as each Node knows only its own side there. A small river that goes on as a large one counts as that one, or the line broke where the one becomes the other |
| **A sample that happens to lie in the bed of a river drawn as a line is dry** | It would show a pond as wide as the grid |
| **Under lasting [ice](walkable-ice.md) a river has no line,** nor beside it (`IceField.Hide`), by the Climate at the sample's own height | Near by it has none there either, and a blue line lay on frozen land and sea. So far apart no sample knows the river's own level: where a hill stands between, the line ends a little earlier than the open water does |
| **Visual Output.** Heights, `SampleLiquid` and who swims or floats where don't read it. No Generator's output holds it, so no Version or Look Revision moves | A Surface Chunk is built when it is needed and never kept in the Asset Cache |

## How much it was

The share of the rivers' length that is meant to be a full line and shows no pixel, three views straight down a body at 1,080 lines on the Nodes High draws, for the small body one (`RiverSight`). All but that have the radius of the sample's planets, 6,915 km:

| Body | 90 km before | now | 1,200 km before | now |
| --- | --- | --- | --- | --- |
| River Country, the place of #635 first | 25% in 826 gaps | 0.1% | 80% | 0.4% |
| Seed 47's plain Recipe | 15% in 543 gaps | 0.1% | 87% | 0.7% |
| Lakes | 6.3% in 224 gaps | 0.1% | 82% | 0.2% |
| Giant Mountains | 6.7% in 273 gaps | 0.3% | 86% | 0.7% |
| Salt Lakes | 22% in 35 gaps | 0.3% | 90% | 0.2% |
| A radius of 1,000 km | 67% in 1201 gaps | 0.2% | 98% | 1.7% |

From 1,200 km nearly all of it were corners that knew of no river. From 90 km that was a quarter to half of it on most bodies, and the rest mostly bends too tight for the grid: samples said left and right of them by chance. Other rivers near by and the packing's rounding hardly counted. Lines where no river is show in 10 pixels of all 32 views together.

`preview body` with `"layer": "farRivers"` counts it for any Recipe, by cause, with the lines that stand where no river is. It draws the view at `latitude` and `longitude`, or else the one with most missing, with that in red. It works out each pixel as the shader does, without a graphics card. Hold it against a real picture when the terrain's way of choosing Nodes changes: a first version took a coarser grid than the game and was far off.

**How wide a line is:** at least a pixel ([water.md](water.md#rivers-the-grid-is-too-coarse-for)). At High, which renders at 67%, a pixel covers 2.1 km from 1,200 km and 158 m from 90 km [calc]. So a river shows as a full line from some 530 and 40 m on, up to four times as wide as it is, and as wide as it is from a pixel on.

## Limits

- **The thinnest rivers end in dots** over the stretch where their line fades below a quarter of a pixel.
- **Three rivers of one kind within some steps of the grid:** the middle one breaks, as in [water.md](water.md#rivers-the-grid-is-too-coarse-for).
- **Small rivers stop where solved land stops.** A view from above asks for no solve beyond what an eye lower than 1,000 km asks for around itself.
- **From some 2,500 km up a line may lie up to a pixel beside its river,** as a sample can say no more than 3.7 km (`SurfaceChunk.PackRiver`) [calc].
