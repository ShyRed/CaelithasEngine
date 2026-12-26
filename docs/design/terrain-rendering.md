# Terrain rendering

Status: built in M2 slice 15 (one shared grid mesh, the Tile Pool, the morph, the Ground Camera, the wireframe Debug View), M3 slice 13 (GPU Node culling with Hi-Z), M3 slice 16 (materials, in [terrain-materials.md](terrain-materials.md)) and measured error after slice 23's review ([terrain-detail.md](terrain-detail.md)); water and the move onto the shared staging ring come later · Package: `CaelithasEngine.Rendering` (`Renderer.AddTerrain`, `TerrainInstance`, `TerrainOptions`, `TerrainStats`, `GroundCamera`; internal `TerrainStreamer`, `TilePool`, `TerrainDraw`, `TerrainMorph`, `TerrainEye`)

How a terrain Surface reaches the screen: how each View draws its Nodes, and how neighbouring Detail Levels meet without cracks or pops. How near a Node must be to split is in [terrain-detail.md](terrain-detail.md). Streaming into the Tile Pool and eviction are in [terrain-streaming.md](terrain-streaming.md), heights and Surface Chunk building in [terrain.md](terrain.md), the cube-sphere and selection in [universe-surfaces.md](universe-surfaces.md), camera-relative transforms and depth in [views-and-depth.md](views-and-depth.md), culling Nodes in [terrain-culling.md](terrain-culling.md), the instance cull in [gpu-culling.md](gpu-culling.md). Research: [terrain-rendering.md](../research/terrain-rendering.md), [terrain-culling.md](../research/terrain-culling.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Mesh | One index buffer of 64 × 64 quads plus four skirts, every quad's diagonal from (i, j) to (i + 1, j + 1); vertices come from the Tile Pool by vertex id | One draw per View and terrain, instanced per Node; the morph's midpoint target needs one diagonal direction |
| Index order | The quads row by row | Strips six wide should shade a third fewer vertices, yet drew the two terrain passes 9 to 13 % slower on an AMD integrated GPU and no faster on an RTX 5090 ([measured](../plans/nature-results-igpu-slices.md#the-half-terrain-grid)) |
| Half grid | `RenderingSettings.TerrainGrid`: `Full` by default, or `Half`, every second row and column ([below](#the-half-grid)) | A quarter of the triangles, for a GPU that geometry holds back. A setting, so each game's presets choose |
| Tile Pool | One device-local storage buffer reached by device address: 1,024 slots of 67² samples, 24 B each (point in whole units as float3, packed normal; three 16-bit fractions), 105 MiB | No descriptor, so no storage-range limit (only `maxBufferSize`, at least 1 GiB); no image layout or layer limit per slot; one 16-byte and one 8-byte load per sample, border included for the morph |
| Positions | Each ground point encoded on its own from its exact body-fixed position, the eye the same way per View; the shader subtracts high from high and low from low, morphs, then turns into the camera frame's axes ([ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)) | No per-Node input places a vertex, so shared vertices are bit-identical; exact near the eye, then one float rounding at the point's distance |
| Morph | 3D, towards the midpoint of the two even neighbours, over the last 25 % of the range, ending 1 % early; normals morph with the same factor | CDLOD's scheme on a sphere; the early end makes the coarse grid exact before the switch |
| Edges | Odd vertices facing a coarser Node snap fully, those facing finer Nodes stay; along a Node of the same level with another range, both take the smaller | Shared edges match whatever the two morph factors are |
| Skirts | Each edge hangs one vertex spacing (`DetailView.Spacing`) down, not the level's error | Hides the sub-pixel gaps at T-junctions, where a finer Node's snapped vertex meets a coarser Node's edge |
| Bounds | The box of a Surface Chunk's points, as a sphere, widened by the skirt's depth | Every vertex the shader draws, morphed or on a skirt, lies inside |
| Streaming | [terrain-streaming.md](terrain-streaming.md): the streamer gates splits on residency, integrates 8 Surface Chunks a Frame, evicts by priority and coarsens under a full pool | |

## Mesh and Tile Pool

`TerrainDraw.GridIndices(1)` is 26,112 16-bit indices: the grid's 8,192 triangles and 512 skirt triangles. `GridIndices(2)` follows it in the same buffer for the shadow casters and the half grid: every other row and column, a quarter of the triangles, on the even vertices the full grid's morph never moves. Vertex ids below 4,225 are the grid, row by row; the next 260 are the skirt vertices, 65 per edge in the order MinY, MaxX, MaxY, MinX. A skirt vertex reads its edge vertex and drops it along the local up.

Each slot holds a Surface Chunk's 67 × 67 samples in `SurfaceChunk.IndexOf` order, border included. A sample is 24 bytes, split so both loads are aligned: every slot's 16-byte halves (the point's whole units as floats, the octahedral normal), then every slot's 8-byte fractions (`TilePool`, `TerrainPosition`). The unit is 1 m up to bodies of 8,388 km radius and a larger power of two beyond, so whole units are exact floats; a fraction step is 1/65,536 of it: 15 µm on bodies up to 8,388 km, 244 µm for a 70,000 km giant, about 2 mm at `TerrainGenerator.MaxRadius`. A storage buffer beat an array texture for this layout: no format conversion, and the border is read directly ([research §1](../research/terrain-rendering.md#1-tile-pool-layout)). Heights alone would shrink the pool but need the cube-sphere maths in the shader, in float.

The pool is a fixed allocation outside slice 11's residency split (60 % textures, 15 % meshes, 25 % targets): `ResidencyBudget` does not count it yet, and `TilePool.Bytes` only feeds a test's report. Known, not yet accounted for.

Per draw the CPU pushes 128 bytes, the guaranteed `maxPushConstantsSize`, so the block is full: the turn into the camera frame (48), the eye's encoding (48) and four device addresses (32). Anything more per View and terrain goes into the records or a ring.

## Morph and edges

`terrain.slang` mirrors `TerrainMorph`, which the CPU tests use. Per vertex:

1. The morph factor from the unmorphed vertex's camera distance and the Node's range, `TerrainMorph.Range`: start at 75 % of the range, end 1 % of the band early. Level 0 never morphs.
2. The edge rules override it: 1 for an odd vertex on an edge facing a coarser Node, 0 on one facing finer Nodes, and on a mixed edge the factor by the range both Nodes were given ([per-Node splits](terrain-detail.md#per-node-splits)).
3. The vertex moves towards the midpoint of its two even neighbours along the row, column or diagonal; even vertices stay.

Positions come first. `terrain.slang`'s `relativeOf` (mirrored by `TerrainPosition.Relative`) takes a sample's whole units minus the eye's, plus its fractions minus the eye's times the step, minus what the eye's encoding left out. Near the eye both differences are exact, so the sum rounds once, but only if the driver computes it as written. `TerrainDraw.Shader` asks for `ShaderFloats.Precise` (`NoContraction` on every float operation; Slang emits none for `precise`). Without it an RTX 5090 added a point's fraction to its whole units at the body's scale, where floats step by half a metre, and the near ground rose into pyramids. The morph runs on these camera-relative points in body axes, and only the result turns into the camera frame's axes. No input depends on the Node, so every Node that draws a vertex draws it with the same bits, at any morph factor: the crack property asserts equality. Shared vertices also take identical instructions: a vertex that does not move (even, or factor 0) is the point itself rather than `v + (middle − v) · 0`, and the two morph targets are summed in the order of their bits, not of the Node's orientation, which flips across a cube edge. Odd vertices snapped onto a coarser Node's edge are float midpoints and form T-junctions, within float rounding of that edge; the Skirts cover those. Identity needs the same instructions on the same inputs, not `precise`, so any later pass that draws terrain must place vertices with the same function ([research](../research/watertight-terrain-edges.md)).

The far end of the morph band is the coarser level's switch distance, so merging never pops. Splitting may: where a level's reach is its one-side floor, a Node splits while its far vertices are still morphing, a pop of at most the coarser level's error at 3/4 of its range ([terrain-detail.md](terrain-detail.md#node-counts-and-pops)). The morph alone also pops where a coarser Node meets nothing coarser: the sphere's far side and the horizon. There the Atmosphere's Aerial Perspective covers the ground (not measured yet). The gate pops too: a Node whose children arrive after its range was reached, or one held whole out of view that turns into view, splits to full detail in one Frame once its children are resident. Streaming fast enough keeps that rare; it is not morphed. Until [ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md), Chunks stored floats relative to each Node's Origin, and neighbours drew a shared point up to |v| 2^-24 apart per Node (0.5 mm measured at level 8).

## Ground that changes

A Node built again for a step (`TerrainInstance.ChangeTo`) is drawn as it was until the step ends: `terrain-nodes.slang` takes each sample's change off along the way up, before the morph, and reads the normals from before ([terrain-change.md](terrain-change.md)). Its record says where in the pool they lie; for every other Node that is 0, and nothing more is read.

## The half grid

`TerrainGrid.Half` draws every terrain at every second row and column, for one GPU's sake: Low on an integrated GPU ([nature-results-igpu.md](../plans/nature-results-igpu.md)). The step (1 or 2) travels in each Node's record, so a switch costs no pipeline and the push constants stay as they are. Every View and terrain of a Frame draws at one step, so no edge joins two. The first Frame after a switch places the last Frame at the new step too, a sub-pixel error in its motion.

- **Morph:** the same scheme one step wider. Vertices whose index is odd in steps slide to the midpoint of their neighbours a step away, so a fully morphed Node is the coarser level's half grid, and edges meet as on the full grid.
- **Shadows:** cascade 0's casters are the drawn ground itself. The cached cascades (on Low cascade 0 too) pin the morph off, so past a level's 75 % the ground morphs up to four times as far from its caster as on the full grid; the normal offset has to cover it. A switch redraws them.
- **Liquid:** the shore's grid takes the same step, so the shoreline holds. The drowned Nodes' grid (step 8) never morphs under either.
- **Detail:** one level deeper under the camera, and errors weighed fourfold ([terrain-detail.md](terrain-detail.md#the-half-grid)).
- **Look:** a normal comes from every second point, so far relief shades softer.

## From high up

An eye in orbit sees points a kilometre and more apart (W1c). Their stored normals are the ground's at one point each, so the slopes between them are noise. From 10 to 60 km up `terrain.slang` leans them halfway to level, by the eye's height alone: every Node shares it, so no edge or merge shows. It holds for every terrain, whatever its `TerrainOptions`, and calms the rules that read the slope (rock, snow) with the shading; the triangles stay where they are. Averaging a Tile's neighbouring points would keep more relief but differs between levels. How far levels reach from there is in [terrain-detail.md](terrain-detail.md), the haze in [atmosphere-and-sky.md](atmosphere-and-sky.md).

The far forest's normal leans to the eye (`CrownLean`), for crowns seen from the side. It eases out between 30 and 58 degrees below the horizontal, where their tops show: from orbit it made the forest up to 3.6 times darker towards the sun.

## Ground Camera

`GroundCamera` places a `Camera` at `EyeHeight` above `ISurface.Sample` along a direction from the body's centre, looking along `Heading` pitched by `Pitch`. `Walk` moves along the great circle of the heading by the reference sphere's arc, so walking back returns to the start; `Turn` turns left about the local up. No physics: it follows the sampled ground exactly.

## Ground textures

`TerrainInstance.Material` takes a `TerrainMaterial`: Body-fixed Triplanar layers blended by height, lit by each View's Shading Preset ([terrain-materials.md](terrain-materials.md)). Without one, the ground draws stand-in colours by height and slope, lit by the preset too. The texture coordinates come from the eye-relative point this section's vertex shader already places, so they need no per-Node input either.

## Debug View

`TerrainInstance.Wireframe` draws every triangle's edges over the ground, pulled forward by a slope depth bias, tested `GREATER_OR_EQUAL` without depth writes. It needs `fillModeNonSolid`, which the device enables when offered (`DeviceFeatures.FillModeNonSolid`); without it the ground draws as usual.

## Costs

The terrain's GPU time is the Views pass with it less without it, over settled Frames on the ground, on an RTX 5090. M2 measured 0.067 ms at 1080p with the defaults (259 Nodes at 11.7 px) and 0.24 ms at 2160p and 8 px (950 Nodes), with 16-byte samples; the 24-byte encoding costs about 25 % more. The GPU Node cull's cost is in [terrain-culling.md](terrain-culling.md#costs). `NoContraction` costs nothing measurable. Measured error: see [terrain-detail.md](terrain-detail.md#gpu). A steady Frame allocates nothing. Integration encodes each Surface Chunk on the main thread in `TilePool.Write`: 14.7 µs per chunk at best in Release, so 8 chunks take about 0.12 ms of the 1 ms integration budget. Generation is the bottleneck on the way down: two below-normal threads build about 580 Surface Chunks a second in Release ([terrain.md](terrain.md#costs)), so settling a thousand Nodes after a teleport takes about 2 s.

## Tests

- Streaming and eviction: [terrain-streaming.md](terrain-streaming.md#tests).
- CPU, through the shader's mirror: every vertex two Nodes share is drawn with the same bits by both, morphed, and every snapped odd vertex lies within 2e-6 of its distance of the coarser edge; one pinned camera in the PR suite, 200 random ones `Slow` (CsCheck).
- The half grid takes the same tests: the edges, the culling bounds, the motion's CPU twin, the eviction, and a switch to it under the wireframe view.
- Ground textures: [terrain-materials.md](terrain-materials.md#tests).
- CPU: walking keeps the eye at its height above the sampled ground, looking along the heading, and walking back returns (CsCheck).
- GPU, under synchronization validation: a Scripted Run flies from 2,000 km to the ground and walks, then matches `terrain-ground` and runs a steady Frame without allocating; the wireframe Debug View over a magenta sky shows no sky pixel and matches `terrain-wireframe`.

## Gotchas

- A terrain's `Centre` frame's axes are the Surface's body-fixed axes.
- `RemoveTerrain` waits for the GPU to go idle.
