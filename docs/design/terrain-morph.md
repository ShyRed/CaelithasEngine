# Terrain morph

Status: built in M2 slice 15; into the parent's tile since the Worlds phase · Package: `CaelithasEngine.Rendering` (internal `TerrainMorph`, `TerrainPosition`, `terrain-nodes.slang`) and `CaelithasEngine.Universe` (`DetailSelector`, `SelectedNode`) · Split out of [terrain-rendering.md](terrain-rendering.md)

How a Node goes over into the coarser level, and how Nodes that share an edge or a corner meet. The reasons for the scheme are in [terrain-rendering.md](terrain-rendering.md#decisions-at-a-glance).

## Per vertex

`terrain-nodes.slang` mirrors `TerrainMorph`, which the CPU tests use. Per vertex:

1. The morph factor from the unmorphed vertex's camera distance and the Node's range, `TerrainMorph.Range`: start at 75 % of the range, end 1 % of the band early. Level 0 never morphs.
2. On an edge or a corner a rule overrides it, the same for every Node that draws the vertex: 1 where one of them is coarser, else 0 where one is finer, and among Nodes of one level with other ranges the factor by the smallest ([below](#nodes-of-one-level-with-other-ranges)). `DetailSelector` knows what lies across each corner too. The record holds two bits for each of the eight places.
3. The vertex moves towards the parent's ground: an even one to the parent's sample at its place, an odd one to the midpoint of the two samples beside it along the row, column or diagonal.

## Nodes of one level with other ranges

On rough ground each Node morphs by the reach of the Node it was split from, so two beside each other may differ ([per-Node splits](terrain-detail.md#per-node-splits)).

- **An edge between two Nodes of a level that differ takes one range, the smaller** (`MixedEdges`, `EdgeEnds`; `MixedCorners`, `CornerEnds`), so the vertices they share stay identical ([ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)). The smaller, as the edge has to be morphed when the less rough Node hands over, and that one's error holds on it too.
- **Ordinary Nodes pay nothing in the shader.** Those with such an edge are drawn by the pipelines for changing ground (`HasStep`); in the others the test alone cost an AMD integrated GPU 0.1 ms. Siblings share their range, so a Node has at most two such edges, a byte each in its record, rounded down by up to an eighth. A corner has one too, of all Nodes that meet there.

## The parent is always there

The record names its slot and the quarter (`TerrainMorph.TileCode`), so there is one way to read and no branch. The streamer keeps every parent as long as a child is resident ([terrain-streaming.md](terrain-streaming.md#eviction)), so none comes back while a child of it is on its way. Only a root morphs within itself, and the children of a root whose build failed: any other Node that fails keeps its parent whole, so nothing below it is drawn. Beside such children, levels that lie differently can stand apart by the level's error.

## Nodes on their parent's grid

A split always makes four Nodes, so the far ones among them have often gone all the way already: at Low in the sample's forest 40 % of the Nodes in view (84 % of their points; counted on the CPU before Hi-Z). Every other row and column of theirs lies on the straight line between its neighbours, so **on the half grid (`TerrainGrid.Half`) their ground is drawn without those**, with a quarter of the triangles and the same record, shader and pipeline: another index range in a batch of its own. `TerrainDraw.DrawOf` alone says which batch a Node goes to.

- **The shape stays the same, up to float rounding,** so nothing jumps as a Node changes batches. It changes once it was all the way in the last Frame too, so each point's motion is right. What is worked out per vertex, the normal and the height for the colours, is interpolated where a vertex is left out. Colours by height change over hundreds of metres, so a Node whose points lie over 200 m apart is drawn whole (`MostApart`): without that the snow's edges got softer from orbit. The limit goes by the Node, not by the eye's height, which would switch all of them in one Frame.
- **Only on the half grid,** which is for GPUs that geometry holds back. Where a slope turns within a few points, as in a narrow gully, the points left out show: jagged edges on steep volcanoes got rougher (9,000 pixels at 1080p off by more than 2 of 255, at most 37). The full grid keeps every point, and so does ground that is fitted to its grid (`ISurface.FitsGrid`), as steep volcanoes are, on the half grid too.
- **No crack:** only a Node without a finer or mixed neighbour qualifies (`TerrainMorph.IsAllTheWay`), so its edges are all the way there on both sides. A neighbour of its level drawn whole has its odd vertices on the same straight edge, as beside a coarser Node, and the Skirts cover the rounding.
- **Not the liquid's:** where a parent has no liquid, a vertex keeps its own depth, so leaving vertices out could move a shoreline.
- Single quarters of a Node could be drawn that way too. The points say that might win as much again; it isn't measured.

## A level may lie differently from the next

Ground that is the same at every level looks as it did when Nodes morphed within themselves. Ground that isn't, such as normals taken from a level's own points beside rivers, slides from one to the other. A Surface that leaves out what a grid can't hold says so (`ISurface.FitsGrid`): steep volcanoes do, for their gullies. The half grid is twice as coarse, so such a Surface has to know which one is drawn (`SurfaceChunk.GridStep`). After a switch the streamer builds the ground in use again, in place; until then Nodes for both grids stand side by side, off by up to their level's error.

Four things follow:

- **What is stood on is the ground, not a level's.** Such a Surface shows the ground to the bit on the level things are placed on (`SurfaceScatter.LevelFor`, up to 2 m between points) and all finer ones, one deeper for the half grid. Steep volcanoes do so on grids up to 15 m, level 14 on a body like Earth. Scatter and grass read chunks of that placing level, the camera and collision `ISurface.Sample`. Whoever builds coarser chunks for a purpose of its own gets a level's ground, for the full grid unless it asks otherwise.
- **Where Nodes of three levels meet at a corner,** the finest goes onto the middle one's grid and the middle one onto the coarsest's. They are off from each other by up to that level's error in that one point, behind the Skirts.
- **Where the parent has no liquid at a place and the child does,** the child keeps its depth there until the parent takes over.
- **A Node without liquid draws none on its way into a parent that has some,** so a strip of shore under a pixel or two may appear only as the parent takes over.

## Shared vertices have the same bits

`terrain.slang`'s `relativeOf` (mirrored by `TerrainPosition.Relative`) takes a sample's whole units minus the eye's, plus its fractions minus the eye's times the step, minus what the eye's encoding left out. Near the eye both differences are exact, so the sum rounds once, but only if the driver computes it as written. `TerrainDraw.Shader` asks for `ShaderFloats.Precise` (`NoContraction` on every float operation; Slang emits none for `precise`). Without it an RTX 5090 added a point's fraction to its whole units at the body's scale, where floats step by half a metre, and the near ground rose into pyramids. The morph runs on these camera-relative points in body axes, and only the result turns into the camera frame's axes. No input depends on the Node, so every Node that draws a vertex draws it with the same bits, at any morph factor: the crack property asserts equality. Shared vertices also take identical instructions: a vertex with factor 0 is the point itself rather than `v + (middle − v) · 0`, one with factor 1 the parent's, and the two morph targets are summed in the order of their bits, not of the Node's orientation, which flips across a cube edge. Odd vertices snapped onto a coarser Node's edge are float midpoints and form T-junctions, within float rounding of that edge; the Skirts cover those. Identity needs the same instructions on the same inputs, not `precise`, so any later pass that draws terrain must place vertices with the same function ([research](../research/watertight-terrain-edges.md)).

## Pops

The far end of the morph band is the coarser level's switch distance, so merging never pops. Splitting may: where a level's reach is its one-side floor, a Node splits while its far vertices are still morphing, a pop of at most the coarser level's error at 3/4 of its range ([terrain-detail.md](terrain-detail.md#node-counts-and-pops)). The morph alone also pops where a coarser Node meets nothing coarser: the sphere's far side and the horizon. There the Atmosphere's Aerial Perspective covers the ground (not measured yet). The gate pops too: a Node whose children arrive after its range was reached, or one held whole out of view that turns into view, splits to full detail in one Frame once its children are resident. Streaming fast enough keeps that rare; it is not morphed. Until [ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md), Chunks stored floats relative to each Node's Origin, and neighbours drew a shared point up to |v| 2^-24 apart per Node (0.5 mm measured at level 8).
