# Sun shadows

The sun's **Shadow Cascades**: how they are fitted, drawn, refreshed and read, and the reasons. Built in M3 slice 20. The sources are [forest-shadows.md](../research/forest-shadows.md) and [forest-shadows-sources.md](../research/forest-shadows-sources.md). The mechanics are in `SunShadows`, `ShadowMaps`, `ViewPass.Shadows`, `shadows.slang` and cull.slang's shadow mode.

## Cascades

| Decision | Value | Why |
| --- | --- | --- |
| Count and map | 4 layers of a 2048² D32_SFLOAT array | Enough reach for a forest at 400+ trees/ha; one image, one descriptor |
| Splits | Practical split, λ 0.8, 0.5 m to 1,000 m | Fixed per Shadow Quality, so the sphere fit stays stable |
| Fit | The smallest sphere around each slice of the first View's frustum | Its size does not change as the camera turns |
| Texel | 2r / (size − 1), rounded up to a whole number of 1/4096 m | Exact in double; a centre rounded to the nearest texel keeps the sphere inside |
| Snap | Centre rounded to whole texels on the light axes through the origin of the light's frame (a Zone's), in double | Shadow edges do not crawl, even 6,400 km from a body's centre, and a scene casts the same shadows wherever its Zone lies |
| Light axes | z towards the sun; x and y from a fixed reference; held until the sun turns 0.05° | The grid depends on the sun alone |
| Depth | Orthographic, reversed (the sun's side is 1), reaching 2 km towards the sun | Casters above the slice still cast; one compare convention with the Views |
| Blend | The outer 10% of each box blends into the next cascade, or into lit past the last | No seam where cascades meet |

The cascades fit the first View and are shared by every View. A second View receives through the same maps; outside them it is lit. That keys them on a View, not on the Zone as [views-and-depth.md](views-and-depth.md) asks for shared work: which View comes first decides where the shadows are sharp. Fitting a Zone's cascades to every View in it is left for split screen and VR.

## Shadow Quality

`RenderingSettings.Shadows` picks one. The software renderer (lavapipe) draws Minimal at most, since a 2048² map is too slow there.

| Quality | Cascades | Map | Reach | Filter | Nearest casters |
| --- | --- | --- | --- | --- | --- |
| Off | 0 | – | – | – | – |
| Minimal | 1 | 512² | 100 m | 2×2 (1 tap) | Level 3 |
| Low | 3 | 1024² | 400 m | 2×2 (1 tap) | Level 3 |
| Medium | 4 | 2048² | 1 km | 3×3 (4 taps) | Level 3 |
| High | 4 | 2048² | 1 km | 5×5 (9 taps) | Level 2 |

## Casters

Each cascade drawn this Frame is a cull view after the Views. It has its own constants, group transforms and part of the work buffer, and the cull pass culls it in cull.slang's shadow mode right after the Views' early phase ([gpu-culling.md](gpu-culling.md)). The shadow mode tests the cascade's box, grown by each instance's sphere. It picks the cascade's Detail Level, not one by size, so a caster draws the same however the camera moves. Nothing fades, and there is no occlusion test: what hides a caster from the sun is not in any View's pyramid.

- **Levels:** Level 3 in every cascade (procedural.md: Level 3 keeps the canopy's mass). High draws Level 2 in cascade 0.
- **Cut-outs:** tested in every cascade, at every quality. The research planned the test for cascade 0 on High only, with a solid-hull Level 3; the Generator's Level 3 has leaf cards instead, which drawn solid would cast card-shaped blocks.
- **Impostors:** cascades 2 and 3 draw a mesh's ready Impostor instead, its card turned to the sun as to an orthographic eye, cut out as the View's card is. Cascade 2 joined in M3 slice 23: with the sun 30° up its footprint is about 50 ha, and on the forest walk its Level 3 trees took the Frame to 21.8M triangles at p95 instead of 10.1M, and the `shadows` pass 0.45 ms longer. The trade: on High, crowns from about 120 m to 270 m cast their baked outline, not their leaves.
- **Grass:** the GPU Scatter's instances cast nothing.
- **Terrain:** every resident Node of the first View's selection, in view or not, draws into each cascade whose box its bounds touch, the box stretched 2 km towards the sun (`TerrainDraw.PrepareShadows`). Depth only, morphed as that View sees it, through every other row and column of the Node's grid: a quarter of the Views' triangles (M3 slice 23). With Nodes split by measured error this saves no GPU time on the forest walk, but 0.75M triangles at p50 and 1.1M at p95, which the 8M bar needs. The trade: casters miss relief finer than two grid steps, which the receivers' normal offset covers; the slice's pictures show no difference. Out of view the selection stays coarse, so a ridge behind the camera casts at its coarse level.
- **Pipelines:** solid casters run no fragment shader. Cut-outs run only their coverage test. Both sides of every face draw. Where the device has `depthClamp`, a caster nearer the sun than the 2 km reach is flattened onto the near plane instead of clipped; without it, it is clipped.

The shadows pass, between the cull and the Views, draws each cascade into its layer. Every indirect draw there is the counted form.

## Refresh

Cascades 0 and 1 draw every Frame. Cascades 2 and 3 take alternate Frames, and redraw only on a snap step, a sun turn of 0.05°, a change in what casts, or every 240 Frames. A cascade not redrawn keeps its layer, and its receivers keep reading the cascade as it was drawn.

What casts is a cheap stamp: each MeshInstance's and group's placement in the cascades' frame (so a moving Reference Frame counts), rotation, scale and mesh, groups arriving and leaving, meshes and Impostors becoming ready, and the terrain's casting Nodes by id. The GPU Scatter's groups cast nothing and do not count. Turning the camera changes the terrain's coarse selection out of view, so it redraws the far cascades too.

A change of quality, or of the first View's Reference Frame, resets the cascades. A cascade not drawn since the reset holds no point, so its receivers are lit until its turn comes, never shadowed by the layer's old contents.

## Receivers

Each View's constants carry every cascade as its receivers read it: rows from the View's axes into the light's, each with the camera's offset from the cascade's centre, so the GPU sees only small floats. Receivers bind the maps in set 1.

- **Filter:** hardware-compare PCF with Castaño's weights, through MJP's Shadows sample (MIT; `notices/MJP-Shadows-LICENSE.txt`): 1, 4 or 9 bilinear taps.
- **Bias:** the receiver moves 1.5 texels of the cascade along its geometric normal and half a texel towards the sun. Casters add a hardware slope bias. A constant hardware bias would scale with depth's magnitude in D32_SFLOAT (Vulkan's depth bias for float formats).
- **Presets:** the visibility goes through the Shading Preset's `shadow` hook. Photoreal passes it through; Anime makes it a hard step ([shading-presets.md](shading-presets.md)).
- **Terrain:** both terrain fragment shaders pass it, times the textured ground's terminator, to the preset through `lightSurface` since slice 16, so under Anime the ground's shadows take the same hard step as meshes ([terrain-materials.md](terrain-materials.md#normals-and-lighting)).

## Deferred

- **Beyond 1 km:** a shadow-height pass per Surface Chunk, for relief at dawn and the far forest's canopy, is a slice of its own.
- **Wind:** casters sway in cascades 0 and 1 as the Views do, from the same constants; cascades 2 and 3 keep the rest pose, so the wind never redraws them. There a swaying Foliage receiver looks its shadow up where it rests, so caster and receiver agree ([foliage.md](foliage.md#wind)).
- **Occlusion per cascade:** none for now. Casters are frustum-culled only.

## Budgets and tests

- GPU: estimated 0.8 ms at 1440p on a high-end GPU and 1.5 ms on a mid-range one; measured on an RTX 5090 in [m3-results-light.md](../plans/m3-results-light.md#20-sun-shadows).
- `SunShadowsTests`: CsCheck properties on the CPU mirror. They check that a fixed point moves by whole texels under sub-texel camera motion 6,400 km from the frame's origin, that texels are constant under rotation, that every slice corner is in its box, that the cascade pick is continuous across the band, and that a cascade not yet drawn holds no point.
- `ViewTests`: two camera poses less than a texel apart draw the same nearest map, bit for bit. The llvmpipe goldens show Minimal's shadows.
- Not on CI: lavapipe draws Minimal, one cascade, so cascades 1 to 3, the 4- and 9-tap filters, the blend band, Impostor casters and the far refresh run only on a hardware GPU. The CPU mirror covers their maths.
