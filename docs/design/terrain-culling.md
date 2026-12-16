# Terrain culling

Status: built in M3 slice 13 (GPU Node culling with Hi-Z; split out of [terrain-rendering.md](terrain-rendering.md)) · Package: `CaelithasEngine.Rendering` (`TerrainStats.Occluded`; internal `TerrainStreamer.Select`, `TerrainEye`, `TerrainDraw`, `terrain-cull.slang`)

Which selected terrain Nodes each View draws: the CPU's frustum and horizon tests, then the GPU's two Hi-Z phases. Drawing is in [terrain-rendering.md](terrain-rendering.md), the instance cull these phases share in [gpu-culling.md](gpu-culling.md). Research: [terrain-culling.md](../research/terrain-culling.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Culling | Selection stays on the CPU, which keeps Nodes in the frustum and above the horizon in double; the GPU culls those against the Hi-Z pyramid in two phases and draws them indirectly | The horizon test needs double near the ground; occlusion needs the pyramid; terrain then occludes terrain and instances |

## Phases

Per View, `TerrainStreamer.Select` keeps the selected Nodes that are resident, in the frustum (`TerrainEye.InFrustum`) and above the horizon (`TerrainEye.BelowHorizon`), all in double. The horizon is one opaque ball per body at the lowest ground any root admits, which is strictly conservative, unlike Cesium's per-tile occluder, which a lower valley in between can break ([research §2](../research/terrain-culling.md#2-terrain-below-the-occluder)). Its test stays on the CPU: 2 m above the ground, `|C|² − 1` is about 5 float ulps.

`TerrainDraw` then writes each kept Node's record and a `NodeCull` beside it: its sphere in the View's axes, widened by 1e-6 of its distance for the float rounding; its visibility bit; and its batch, one per View and terrain. `terrain-cull.slang` runs the instance cull's two phases ([gpu-culling.md](gpu-culling.md#pass-order)) on them:

1. Early, for every View in one dispatch before the first rendering scope: a Node whose bit last Frame's late phase set is copied into its batch's early run and counted in the batch's early command. It is drawn with the View's early instances, so it feeds pyramid 1.
2. Late, per View after pyramid 1: every Node is tested against the pyramid (`hiz-test.slang`, shared with `cull.slang`), its bit rewritten, and those visible now and not drawn early are drawn after the late instances, so they feed the foliage's pyramid.

Each batch draws with one `vkCmdDrawIndexedIndirectCount` per phase, counted by its own instance count; the vertex shader reads the visible records by instance, as it read the ring before, and did not change. The bits are one per View, terrain and Tile Pool slot, kept across Frames; a slot reused by another Node, or a buffer grown and cleared, costs one Frame's occlusion test, never a wrong pixel. A View with Nodes builds a pyramid even without instances. After the last View the commands are copied back, so `TerrainStats.Occluded` counts the Nodes the pyramids hid, two Frames late. The wireframe Debug View draws both phases' lines after the late fill, which would otherwise cover the early lines.

Selection itself still covers the whole sphere ([universe-surfaces.md](universe-surfaces.md#selection)); out of view, the gate keeps Nodes whole instead. The drawn surface can dip below its vertices onto the occluder ball: a level-0 facet sags up to 1.5e-4 of the radius, about 1 km on an Earth-sized body, which stays within the pixel error ([research §2](../research/terrain-culling.md#2-terrain-below-the-occluder)).

## Costs

The GPU Node cull adds one dispatch a Frame and one per View with terrain, and a View with only terrain now builds a pyramid. On the ground at 1080p with the defaults, the terrain took 0.125–0.177 ms against 0.109–0.170 ms before it, on an RTX 5090 that stayed at reduced clocks.

## Tests

- CPU, through `TerrainStreamer.BoundsOf` and `TerrainEye`: from random eyes, every vertex of the nearest and of random selected Nodes, unmorphed, morphed and on skirts, lies inside its Node's bounds and the sphere sent to the GPU, and none of a culled Node's vertices is in the frustum with a clear line past the ground; 12 eyes in the PR suite, 200 `Slow` (CsCheck). The GPU's Hi-Z test is the instance cull's ([gpu-culling.md](gpu-culling.md#tests)).

## Gotchas

- Terrain's indirect draws are counted, for lavapipe ([gpu-culling.md](gpu-culling.md#pass-order)).
- A Node's visibility bit lives in its slot, so `TerrainStats.Occluded` reads back two Frames late and a slot reused by another Node is tested again rather than trusted.
