# Terrain rendering

Status: built in M2 slice 15 (one shared grid mesh, the Tile Pool, the morph, the Ground Camera, the wireframe Debug View) and M3 slice 13 (GPU Node culling with Hi-Z); materials, water and the move onto the shared staging ring come later · Package: `CaelithasEngine.Rendering` (`Renderer.AddTerrain`, `TerrainInstance`, `TerrainOptions`, `TerrainStats`, `GroundCamera`; internal `TerrainStreamer`, `TilePool`, `TerrainDraw`, `TerrainMorph`, `TerrainEye`)

How a terrain Surface reaches the screen: which Nodes each View draws and culls, and how neighbouring Detail Levels meet without cracks or pops. Streaming into the Tile Pool and eviction are in [terrain-streaming.md](terrain-streaming.md), heights and Surface Chunk building in [terrain.md](terrain.md), the cube-sphere and selection in [universe-surfaces.md](universe-surfaces.md), camera-relative transforms and depth in [views-and-depth.md](views-and-depth.md), the instance cull in [gpu-culling.md](gpu-culling.md). Research: [terrain-rendering.md](../research/terrain-rendering.md), [terrain-culling.md](../research/terrain-culling.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Mesh | One index buffer of 64 × 64 quads plus four skirts, every quad's diagonal from (i, j) to (i + 1, j + 1); vertices come from the Tile Pool by vertex id | One draw per View and terrain, instanced per Node; the morph's midpoint target needs one diagonal direction |
| Tile Pool | One device-local storage buffer reached by device address: 1,024 slots of 67² samples, 24 B each (point in whole units as float3, packed normal; three 16-bit fractions), 105 MiB | No descriptor, so no storage-range limit (only `maxBufferSize`, at least 1 GiB); no image layout or layer limit per slot; one 16-byte and one 8-byte load per sample, border included for the morph |
| Positions | Each ground point encoded on its own from its exact body-fixed position, the eye the same way per View; the shader subtracts high from high and low from low, morphs, then turns into the camera frame's axes ([ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)) | No per-Node input places a vertex, so shared vertices are bit-identical; exact near the eye, then one float rounding at the point's distance |
| Morph | 3D, towards the midpoint of the two even neighbours, over the last 25 % of the range, ending 1 % early; normals morph with the same factor | CDLOD's scheme on a sphere; the early end makes the coarse grid exact before the switch |
| Edges | Odd vertices facing a coarser Node snap fully, those facing finer Nodes stay | Shared edges match whatever the two morph factors are |
| Skirts | Each edge hangs one Node error down | Hides the sub-pixel gaps at T-junctions, where a finer Node's snapped vertex meets a coarser Node's edge |
| Culling | Selection stays on the CPU, which keeps Nodes in the frustum and above the horizon in double; the GPU culls those against the Hi-Z pyramid in two phases and draws them indirectly | The horizon test needs double near the ground; occlusion needs the pyramid; terrain then occludes terrain and instances |
| Bounds | The box of a Surface Chunk's points, as a sphere, widened by the skirt's depth | Every vertex the shader draws, morphed or on a skirt, lies inside |
| Streaming | [terrain-streaming.md](terrain-streaming.md): the streamer gates splits on residency, integrates 8 Surface Chunks a Frame, evicts by priority and coarsens under a full pool | |

## Mesh and Tile Pool

`TerrainDraw.GridIndices` is 26,112 16-bit indices: the grid's 8,192 triangles and 512 skirt triangles. Vertex ids below 4,225 are the grid, row by row; the next 260 are the skirt vertices, 65 per edge in the order MinY, MaxX, MaxY, MinX. A skirt vertex reads its edge vertex and drops it along the local up.

Each slot holds a Surface Chunk's 67 × 67 samples in `SurfaceChunk.IndexOf` order, border included. A sample is 24 bytes, split so both loads are aligned: every slot's 16-byte halves (the point's whole units as floats, the octahedral normal), then every slot's 8-byte fractions (`TilePool`, `TerrainPosition`). The unit is 1 m up to bodies of 8,388 km radius and a larger power of two beyond, so whole units are exact floats; a fraction step is 1/65,536 of it: 15 µm on bodies up to 8,388 km, 244 µm for a 70,000 km giant, about 2 mm at `TerrainGenerator.MaxRadius`. A storage buffer beat an array texture for this layout: no format conversion, and the border is read directly ([research §1](../research/terrain-rendering.md#1-tile-pool-layout)). Heights alone would shrink the pool but need the cube-sphere maths in the shader, in float.

The pool is a fixed allocation outside slice 11's residency split (60 % textures, 15 % meshes, 25 % targets): `ResidencyBudget` does not count it yet, and `TilePool.Bytes` only feeds a test's report. Known, not yet accounted for.

Per draw the CPU pushes 128 bytes, the guaranteed `maxPushConstantsSize`, so the block is full: the turn into the camera frame (48), the eye's encoding (48) and four device addresses (32). Anything more per View and terrain goes into the records or a ring.

## Morph and edges

`terrain.slang` mirrors `TerrainMorph`, which the CPU tests use. Per vertex:

1. The morph factor from the unmorphed vertex's camera distance and the Node's range, `TerrainMorph.Range`: start at 75 % of the range, end 1 % of the band early. Level 0 never morphs.
2. The edge rules override it: 1 for an odd vertex on an edge facing a coarser Node, 0 on one facing finer Nodes.
3. The vertex moves towards the midpoint of its two even neighbours along the row, column or diagonal; even vertices stay.

Positions come first. `terrain.slang`'s `relativeOf` (mirrored by `TerrainPosition.Relative`) takes a sample's whole units minus the eye's, plus its fractions minus the eye's times the step, minus what the eye's encoding left out. Near the eye both differences are exact, so the sum rounds once, but only if the driver computes it as written. `TerrainDraw.Shader` asks for `ShaderFloats.Precise` (`NoContraction` on every float operation; Slang emits none for `precise`). Without it an RTX 5090 added a point's fraction to its whole units at the body's scale, where floats step by half a metre, and the near ground rose into pyramids. The morph runs on these camera-relative points in body axes, and only the result turns into the camera frame's axes. No input depends on the Node, so every Node that draws a vertex draws it with the same bits, at any morph factor: the crack property asserts equality. Shared vertices also take identical instructions: a vertex that does not move (even, or factor 0) is the point itself rather than `v + (middle − v) · 0`, and the two morph targets are summed in the order of their bits, not of the Node's orientation, which flips across a cube edge. Odd vertices snapped onto a coarser Node's edge are float midpoints and form T-junctions, within float rounding of that edge; the Skirts cover those. Identity needs the same instructions on the same inputs, not `precise`, so any later pass that draws terrain must place vertices with the same function ([research](../research/watertight-terrain-edges.md)).

The far end of the morph band is the coarser level's switch distance, so the morph alone pops only where a coarser Node meets nothing coarser: the sphere's far side and the horizon. There the Atmosphere's Aerial Perspective covers the ground (not measured yet). The gate pops too: a Node whose children arrive after its range was reached, or one held whole out of view that turns into view, splits to full detail in one Frame once its children are resident. Streaming fast enough keeps that rare; it is not morphed. Until [ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md), Chunks stored floats relative to each Node's Origin, and neighbours drew a shared point up to |v| 2^-24 apart per Node (0.5 mm measured at level 8).

## Culling

Per View, `TerrainStreamer.Select` keeps the selected Nodes that are resident, in the frustum (`TerrainEye.InFrustum`) and above the horizon (`TerrainEye.BelowHorizon`), all in double. The horizon is one opaque ball per body at the lowest ground any root admits, which is strictly conservative, unlike Cesium's per-tile occluder, which a lower valley in between can break ([research §2](../research/terrain-culling.md#2-terrain-below-the-occluder)). Its test stays on the CPU: 2 m above the ground, `|C|² − 1` is about 5 float ulps.

`TerrainDraw` then writes each kept Node's record and a `NodeCull` beside it: its sphere in the View's axes, widened by 1e-6 of its distance for the float rounding; its visibility bit; and its batch, one per View and terrain. `terrain-cull.slang` runs the instance cull's two phases ([gpu-culling.md](gpu-culling.md#pass-order)) on them:

1. Early, for every View in one dispatch before the first rendering scope: a Node whose bit last Frame's late phase set is copied into its batch's early run and counted in the batch's early command. It is drawn with the View's early instances, so it feeds pyramid 1.
2. Late, per View after pyramid 1: every Node is tested against the pyramid (`hiz-test.slang`, shared with `cull.slang`), its bit rewritten, and those visible now and not drawn early are drawn after the late instances, so they feed the foliage's pyramid.

Each batch draws with one `vkCmdDrawIndexedIndirectCount` per phase, counted by its own instance count; the vertex shader reads the visible records by instance, as it read the ring before, and did not change. The bits are one per View, terrain and Tile Pool slot, kept across Frames; a slot reused by another Node, or a buffer grown and cleared, costs one Frame's occlusion test, never a wrong pixel. A View with Nodes builds a pyramid even without instances. After the last View the commands are copied back, so `TerrainStats.Occluded` counts the Nodes the pyramids hid, two Frames late. The wireframe Debug View draws both phases' lines after the late fill, which would otherwise cover the early lines.

Selection itself still covers the whole sphere ([universe-surfaces.md](universe-surfaces.md#selection)); out of view, the gate keeps Nodes whole instead. The drawn surface can dip below its vertices onto the occluder ball: a level-0 facet sags up to 1.5e-4 of the radius, about 1 km on an Earth-sized body, which stays within the pixel error ([research §2](../research/terrain-culling.md#2-terrain-below-the-occluder)).

## Ground Camera

`GroundCamera` places a `Camera` at `EyeHeight` above `ISurface.Sample` along a direction from the body's centre, looking along `Heading` pitched by `Pitch`. `Walk` moves along the great circle of the heading by the reference sphere's arc, so walking back returns to the start; `Turn` turns left about the local up. No physics: it follows the sampled ground exactly.

## Ground textures

`TerrainInstance.Material` takes a `TerrainMaterial`: a colour texture and a normal map each for shore, flat and steep ground, repeating every `TileSize` metres (4 by default). The terrain wants each texture at full detail. The ground keeps its flat colours until all six have at least their tails on the GPU, and keeps them for good if one fails, so a half-loaded material never shows; finer levels stream in after that. Up to 8 textured terrains draw at once, each with one descriptor set per frame slot; the push constants did not grow. Terrains without a material use a vertex shader that skips the texture work.

Coordinates come from the Node, never from the body position, which floats cannot hold at a planet's size. Each colour is sampled twice: at its repeat, and turned a quarter and `TerrainDraw.MacroRepeats` (7) times larger, blended to break up the repeat. `TerrainDraw.TextureOrigin` gives each Node its origin along its face with whole multiples of `MacroRepeats` taken off. So Nodes that meet inside a face differ by a whole multiple of it, and both samples join without a seam. A quarter turn keeps whole numbers whole. A Node's own span is not reduced: a level-0 Node spans about 2.7 million repeats on a 6,900 km body, where floats step a quarter of a repeat. That is harmless, because coarse Nodes are only drawn far away, where one pixel covers thousands of repeats and the textures sample their smallest levels. Near the eye a level-20 Node spans about 2.6 repeats. Cube faces meet with the grid's directions turned, so the textures show a seam along a face's edge. Normal maps are applied along the grid's own directions, taken by central differences in the vertex shader. Weights by height and slope pick shore, flat or steep; snow and the seabed keep their flat colours.

## Debug View

`TerrainInstance.Wireframe` draws every triangle's edges over the ground, pulled forward by a slope depth bias, tested `GREATER_OR_EQUAL` without depth writes. It needs `fillModeNonSolid`, which the device enables when offered (`DeviceFeatures.FillModeNonSolid`); without it the ground draws as usual.

## Costs

The terrain's GPU time is the Views pass with it less without it, over 60 settled Frames on the ground, on an RTX 5090: 0.067 ms at 1080p with the defaults (259 Nodes at 11.7 px), 0.24 ms at 2160p and 8 px (950 Nodes, 3,072 slots), both measured with 16-byte samples. The 24-byte encoding costs about 25 % more (GPU ground test: 0.098–0.112 against 0.083 ms). The GPU Node cull (slice 13) adds one dispatch a Frame and one per View with terrain, and a View with only terrain now builds a pyramid. On the ground at 1080p with the defaults, the terrain took 0.125–0.177 ms, against 0.109–0.170 ms before it, on a GPU that stayed at reduced clocks. `NoContraction` costs nothing measurable (0.160–0.228 ms with, 0.151–0.397 ms without). A steady Frame allocates nothing. Integration encodes each Surface Chunk on the main thread in `TilePool.Write`: 14.7 µs per chunk at best in Release, so 8 chunks take about 0.12 ms of the 1 ms integration budget. Generation is the bottleneck on the way down: two below-normal threads build about 580 Surface Chunks a second in Release ([terrain.md](terrain.md#costs)), so settling a thousand Nodes after a teleport takes about 2 s.

## Tests

- Streaming and eviction: [terrain-streaming.md](terrain-streaming.md#tests).
- CPU, through `TerrainStreamer.BoundsOf` and `TerrainEye`: from random eyes, every vertex of the nearest and of random selected Nodes, unmorphed, morphed and on skirts, lies inside its Node's bounds and the sphere sent to the GPU, and none of a culled Node's vertices is in the frustum with a clear line past the ground; 12 eyes in the PR suite, 200 `Slow` (CsCheck). The GPU's Hi-Z test is the instance cull's ([gpu-culling.md](gpu-culling.md#tests)).
- CPU, through the shader's mirror: every vertex two Nodes share is drawn with the same bits by both, morphed, and every snapped odd vertex lies within 2e-6 of its distance of the coarser edge; one pinned camera in the PR suite, 200 random ones `Slow` (CsCheck).
- CPU: where two Nodes of a face meet, along either grid direction or between parent and child, ground texture coordinates differ by whole multiples of the larger sample's repeat, at any level and position (CsCheck).
- CPU: walking keeps the eye at its height above the sampled ground, looking along the heading, and walking back returns (CsCheck).
- GPU, under synchronization validation: a Scripted Run flies from 2,000 km to the ground and walks, then matches `terrain-ground` and runs a steady Frame without allocating; the wireframe Debug View over a magenta sky shows no sky pixel and matches `terrain-wireframe`.

## Gotchas

- A terrain's `Centre` frame's axes are the Surface's body-fixed axes.
- `RemoveTerrain` waits for the GPU to go idle.
- Terrain's indirect draws are counted, for lavapipe ([gpu-culling.md](gpu-culling.md#pass-order)).
- A Node's visibility bit lives in its slot, so `TerrainStats.Occluded` reads back two Frames late and a slot reused by another Node is tested again rather than trusted.
