# Terrain rendering

Status: built in M2 slice 15 (one shared grid mesh, the Tile Pool, the morph, streaming by screen-space error, the Ground Camera, the wireframe Debug View); GPU-driven culling, materials, water and the move onto the shared staging ring come later · Package: `CaelithasEngine.Rendering` (`Renderer.AddTerrain`, `TerrainInstance`, `TerrainOptions`, `TerrainStats`, `GroundCamera`; internal `TerrainStreamer`, `TilePool`, `TerrainDraw`, `TerrainMorph`)

How a terrain Surface reaches the screen: which Nodes each View draws, how their Surface Chunks get to the GPU, and how neighbouring Detail Levels meet without cracks or pops. Heights and Surface Chunk building are in [terrain.md](terrain.md), the cube-sphere and selection in [universe-surfaces.md](universe-surfaces.md), camera-relative transforms and depth in [views-and-depth.md](views-and-depth.md). Research: [terrain-rendering.md](../research/terrain-rendering.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Mesh | One index buffer of 64 × 64 quads plus four skirts, every quad's diagonal from (i, j) to (i + 1, j + 1); vertices come from the Tile Pool by vertex id | One draw per View and terrain, instanced per Node; the morph's midpoint target needs one diagonal direction |
| Tile Pool | One device-local storage buffer reached by device address: 1,024 slots of 67² samples, 16 B each (float3 vertex, packed normal), 70 MiB | No descriptor, so no storage-range limit (only `maxBufferSize`, at least 1 GiB); no image layout or layer limit per slot; one 16-byte load per sample, border included for the morph |
| Positions | Float vertices relative to each Node's double origin; per Node a hi/lo camera offset worked in double | About 6e-6 px per ulp at the range limit, at every level (research §3) |
| Morph | 3D, towards the midpoint of the two even neighbours, over the last 25 % of the range, ending 1 % early; normals morph with the same factor | CDLOD's scheme on a sphere; the early end makes the coarse grid exact before the switch |
| Edges | Odd vertices facing a coarser Node snap fully, those facing finer Nodes stay | Shared edges match whatever the two morph factors are |
| Skirts | Each edge hangs one Node error down | Hides sub-pixel gaps from float rounding at shared vertices, not cracks |
| Streaming | The streamer is the selector's `IDetailGate`: a Node splits only once its four children are resident | What is drawn is always resident, balanced and crack-free; no fallback draws |
| Out of view | A Node splits only within two of its radii of the view, so levels ramp down around it | Balancing needs same-level neighbours; nothing behind the camera refines |
| Integration | At most 8 Surface Chunks a Frame, none while the pool's uploads wait for a recorded Frame | Bounded upload per Frame; a skipped Frame never loses data |
| Eviction | Least recently used slot that no View touched this Frame; never a root | Split Nodes stay resident, so merging back never shows a hole |
| Budget | Above 90 % of the pool in use, the pixel error coarsens 10 % a Frame, up to twice the option; below 60 % it refines back 5 % a Frame | Uniform quality instead of missing detail under the camera |
| Upload | A per-frame-slot host-visible staging buffer per terrain, copied in the Views pass before its rendering scope | Not the Staging Ring, which uploads into fresh resources through an ownership transfer; the pool is updated in place under Frames reading its other slots. Moving it needs slot retirement two Frames late |

## Mesh and Tile Pool

`TerrainDraw.GridIndices` is 26,112 16-bit indices: the grid's 8,192 triangles and 512 skirt triangles. Vertex ids below 4,225 are the grid, row by row; the next 260 are the skirt vertices, 65 per edge in the order MinY, MaxX, MaxY, MinX. A skirt vertex reads its edge vertex and drops it along the local up.

Each slot holds a Surface Chunk's 67 × 67 samples in `SurfaceChunk.IndexOf` order, border included. Samples are 16 bytes: the vertex's float bits and the octahedral normal. A storage buffer beat an array texture for this layout: one fetch per sample, no format conversion, and the border is read directly ([research §1](../research/terrain-rendering.md#1-tile-pool-layout)). Heights alone would halve the pool but need the cube-sphere maths in the shader, in float.

## Morph and edges

`terrain.slang` mirrors `TerrainMorph`, which the CPU tests use. Per vertex:

1. The morph factor from the unmorphed vertex's camera distance and the Node's range, `TerrainMorph.Range`: start at 75 % of the range, end 1 % of the band early. Level 0 never morphs.
2. The edge rules override it: 1 for an odd vertex on an edge facing a coarser Node, 0 on one facing finer Nodes.
3. The vertex moves towards the midpoint of its two even neighbours along the row, column or diagonal; even vertices stay.

The far end of the morph band is the coarser level's switch distance, so the morph alone pops only where a coarser Node meets nothing coarser: the sphere's far side and the horizon. There the Atmosphere's Aerial Perspective covers the ground (not measured yet). The gate pops too: a Node whose children arrive after its range was reached, or one held whole out of view that turns into view, splits to full detail in one Frame once its children are resident. Streaming fast enough keeps that rare; it is not morphed. Neighbours do not share bit-identical edge vertices. Each Chunk stores the shared ground points as floats relative to its own Origin (`TerrainSurface.Build`), so the same point rounds differently in each, by up to |v| 2^-24 per Node. That bound is about 2 mm for a level-8 Node, whose vertices reach 35 km from its Origin, and halves each level deeper (0.5 mm measured). The drawn mesh has that seam: far below a pixel wherever such a Node is drawn, and the Skirts close it. Making shared points bit-identical needs a Surface Chunk format change: points on a common grid with offsets that floats hold exactly. That is out of this slice. `precise` is not relied on: Slang emits no `NoContraction` for it.

## Streaming

`TerrainStreamer` belongs to the main thread. Per Frame, `TerrainDraw.Prepare` (before the image is acquired) runs `BeginFrame`, then `Select` once per View, then `EndFrame`:

- **Select** runs `DetailSelector.Select` with the streamer as gate. Each selected Node that is resident and in the frustum and above the horizon is drawn; one that is not resident is wanted.
- **MaySplit** wants the Node itself and its missing children, at priority distance over the children's error, and touches what is resident. It refuses unless all four children are resident.
- **EndFrame** cancels what no View wanted this Frame, integrates up to 8 Surface Chunks through `SurfaceChunkScheduler`, then adjusts the budget.

A request is refused while the pending and touched Nodes would fill the pool. The budget scaling then raises the pixel error until what the Views keep fits. `TerrainStats.PixelError` reports the error in use.

## Level of detail and pool size

The selector's balancing splits a Node only when its four same-level neighbours exist ([universe-surfaces.md](universe-surfaces.md#selection)). Below a projection scale of about 50 per pixel of error, the neighbours' parents fail the error test and selection stops refining at level 9 or shallower, however close the camera is. At 1080p and 60° the projection scale is 935, so up to 18 px reaches the finest level.

Slots needed on the ground at 1.7 m, settled with a pool large enough that the budget never acts (a Surface of 3 continent and 10 detail octaves, 60° field of view):

| View | Pixel error | Drawn | Selected | Resident |
| --- | --- | --- | --- | --- |
| 1080p | 4 | 950 | 1,833 | 2,470 |
| 1080p | 6 | 544 | 1,188 | 1,606 |
| 1080p | 8 (default) | 394 | 915 | 1,278 |
| 1440p | 8 | 544 | 1,188 | 1,702 |
| 2160p | 8 | 950 | 1,833 | 2,618 |

Halving the error about doubles the Nodes near the ground. About a quarter of what is resident is split Nodes kept for merging back, and over half of what is selected lies just outside the view. With the default 1,024 slots, 1080p on the ground settles at 11.7 px (259 Nodes drawn); 4K at 8 px wants `PoolSlots` 3,072.

## Ground Camera

`GroundCamera` places a `Camera` at `EyeHeight` above `ISurface.Sample` along a direction from the body's centre, looking along `Heading` pitched by `Pitch`. `Walk` moves along the great circle of the heading by the reference sphere's arc, so walking back returns to the start; `Turn` turns left about the local up. No physics: it follows the sampled ground exactly.

## Debug View

`TerrainInstance.Wireframe` draws every triangle's edges over the ground, pulled forward by a slope depth bias, tested `GREATER_OR_EQUAL` without depth writes. It needs `fillModeNonSolid`, which the device enables when offered (`DeviceFeatures.FillModeNonSolid`); without it the ground draws as usual.

## Costs

The terrain's GPU time is the Views pass with it less without it, over 60 settled Frames on the ground, on an RTX 5090: 0.067 ms at 1080p with the defaults (259 Nodes at 11.7 px), 0.24 ms at 2160p and 8 px (950 Nodes, 3,072 slots). Lavapipe's numbers come from the nightly. A steady Frame allocates nothing. Generation is the bottleneck on the way down: two below-normal threads build about 580 Surface Chunks a second in Release ([terrain.md](terrain.md#costs)), so settling a thousand Nodes after a teleport takes about 2 s.

## Tests

- CPU, a real terrain Surface and real Generation threads, faking only the upload: streaming draws only resident Nodes that never overlap, integrates at most 8 a Frame and settles on the error target and on the depth an ungated selection reaches; a full pool coarsens selection and evicts the least recently used Node, never one in use or a root.
- CPU: every morphed Node meets its neighbours' edges within 0.1 mm plus 2e-6 of the distance, for random cameras (CsCheck).
- CPU: walking keeps the eye at its height above the sampled ground, looking along the heading, and walking back returns (CsCheck).
- GPU, under synchronization validation: a Scripted Run flies from 2,000 km to the ground and walks, then matches `terrain-ground` and runs a steady Frame without allocating; the wireframe Debug View over a magenta sky shows no sky pixel and matches `terrain-wireframe`.

## Gotchas

- `TerrainOptions.PixelError` below the threshold above silently stops refinement; small test windows need 1 to 2 px.
- A terrain's `Centre` frame's axes are the Surface's body-fixed axes.
- `RemoveTerrain` waits for the GPU to go idle.
- The ground golden depends on the Generation threads only through what settles; tests use a pool large enough that budget scaling never acts.

## Open questions

- Force-splitting neighbours in the selector instead of refusing would lift the projection-scale threshold and cut the out-of-view Nodes.
- Priority-aware eviction, so a full pool trades far detail for near.
- GPU-driven culling and indirect draws per Node, with Hi-Z, in M3.
