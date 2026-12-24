# Sun shadows

The sun's **Shadow Cascades**: how they are fitted, drawn, cached and read, and the reasons. Built in M3 slice 20; Caster Levels and the cache in N9a. The sources are [forest-shadows.md](../research/forest-shadows.md), [forest-shadows-sources.md](../research/forest-shadows-sources.md) and [nature-shadow-cache.md](../research/nature-shadow-cache.md). The mechanics are in `SunShadows`, `ShadowMaps`, `ViewPass.Shadows`, `shadows.slang` and cull.slang's shadow and cached modes.

## Cascades

| Decision | Value | Why |
| --- | --- | --- |
| Count and map | 4 layers of a 2048² D32_SFLOAT array | Enough reach for a forest at 400+ trees/ha; one image, one descriptor |
| Splits | Practical split, λ 0.8, 0.5 m to 1,000 m | Fixed per Shadow Quality, so the sphere fit stays stable |
| Fit | The smallest sphere around each slice of the first View's frustum | Its size does not change as the camera turns |
| Texel | 2r / (size − 1), rounded up to a whole number of 1/4096 m | Exact in double; a centre rounded to the nearest texel keeps the sphere inside |
| Snap | Centre rounded to whole texels on the light axes through the origin of the light's frame (a Zone's), in double | Shadow edges do not crawl, even 6,400 km from a body's centre, and a scene casts the same shadows wherever its Zone lies |
| Light axes | z towards the sun; x and y from a fixed reference; held until the sun turns 0.05°, on Low longer in a coarse cached cascade ([Refresh](#refresh)) | The grid depends on the sun alone |
| Depth | Orthographic, reversed (the sun's side is 1), reaching 2 km towards the sun | Casters above the slice still cast; one compare convention with the Views |
| Blend | The outer 10% of each box across the light blends into the next cascade, or into lit past the last. Along the light there is no band: a point past a box's far side changes cascade at once ([below](#receivers)) | No seam where cascades meet across the light, and none seen along it |
| Cache | Cascade 0 redraws whole every Frame, except on Low; every later cascade is cached in a layer that wraps | Only cascade 0's casters sway; the rest are still, so a Frame redraws only what moved in ([Refresh](#refresh)) |
| Held depth | A cached cascade holds its centre's cell along the light, with max(half its side, 256 m) more reach away from the sun | Walking moves the box along the light every Frame; stored depths cannot shift |

The cascades fit the first View and are shared by every View. A second View receives through the same maps; outside them it is lit. That keys them on a View, not on the Zone as [views-and-depth.md](views-and-depth.md) asks for shared work: which View comes first decides where the shadows are sharp. Fitting a Zone's cascades to every View in it is left for split screen and VR.

## Shadow Quality

`RenderingSettings.Shadows` picks one. The software renderer (lavapipe) draws Minimal at most, since a 2048² map is too slow there.

| Quality | Cascades | Map | Reach | Filter | Nearest casters |
| --- | --- | --- | --- | --- | --- |
| Off | 0 | – | – | – | – |
| Minimal | 1 | 512² | 100 m | 2×2 (1 tap) | Level 3 |
| Low | 3 | 1024² | 250 m | 2×2 (1 tap) | Level 3 |
| Medium | 4 | 2048² | 1 km | 3×3 (4 taps) | Level 3 |
| High | 4 | 2048² | 1 km | 5×5 (9 taps) | Level 2 |

## Casters

Each cascade drawn this Frame is a cull view after the Views. It has its own constants, group transforms and part of the work buffer, and the cull pass culls it in cull.slang's shadow mode right after the Views' early phase ([gpu-culling.md](gpu-culling.md)). The shadow mode tests the cascade's box, grown by each instance's sphere. It picks the cascade's Detail Level, not one by size, so a caster draws the same however the camera moves. Nothing fades, and there is no occlusion test: what hides a caster from the sun is not in any View's pyramid.

- **Levels:** cascade 0 draws Level 3, Level 2 on High, cut out and swaying. The cached cascades draw a mesh's **Caster Level** where it has one (`MeshBundle.Caster`, procedural.md): opaque and still, so a solid caster with no fragment shader and no wind, as Horizon's second caster mesh is ([nature-shadow-cache.md](../research/nature-shadow-cache.md)). A tree's is Level 3's tubes and cards, the cards solid and shrunk until they cover Level 0's silhouette. A mesh without one (rocks, bushes, imported meshes, Stand-ins of those) draws its last level, cut out, at rest.
- **A still nearest cascade, on Low** (`ShadowSettings.StillNear`): cascade 0 is cached like the others and casts what they cast. In the forest its cut-out Level 3 leaves cost an AMD integrated GPU 5.3 ms every Frame, about 3.6 of them the coverage test; with the opaque Caster Level a whole draw took 1.5, and cached the pass takes 0.2 on a Frame without a whole redraw ([results](../plans/nature-results-igpu-savings.md#shadows-in-the-forest)). The trade: near trees' and bushes' shadows no longer sway, and the solid cards leave fewer and larger flecks of sun on the ground.
- **Cut-outs:** tested in cascade 0, and in the cached cascades for meshes without a Caster Level and for Impostors. Their dither, which Low's plain Impostors don't have, keys on the layer's pixel, which the wrap keeps fixed for a cell between whole redraws; a whole redraw resets the wrap, so a cut-out caster's soft alpha edge may flip texels then.
- **Impostors:** cascades 2 and 3 draw a mesh's ready Impostor instead, its card turned to the sun as to an orthographic eye from the same direction wherever it sits in the box, cut out as the View's card is. Cascade 2 joined in M3 slice 23: with the sun 30° up its footprint is about 50 ha, and on the forest walk its Level 3 trees took the Frame to 21.8M triangles at p95 instead of 10.1M, and the `shadows` pass 0.45 ms longer. The trade: on High, crowns from about 120 m to 270 m cast their baked outline, not their leaves.
- **Plain Impostors, on Low** (`ShadowSettings.PlainImpostors`): the card reads the coverage of one frame, the nearest to the sun of its three, by one sample cut at one half. The other qualities blend the three nearest frames, each moved to its stored depth. Those reads were nearly all a far cascade's whole redraw cost on an AMD integrated GPU: about 30 ms in the forest, 5 with the plain card ([results](../plans/nature-results-igpu-slices.md#shadows-at-low)). The cost is pixels, not casters, so a shorter reach alone did not lower it: the map keeps its size and the cards lie as many deep. The trade: a crown's shadow has the outline of the nearest baked view, not the sun's own, and changes at once when another frame becomes the nearest.
- **Grass:** the GPU Scatter's instances cast nothing.
- **Terrain:** every resident Node of the first View's selection, in view or not, draws into each cascade whose box its bounds touch, the box stretched 2 km towards the sun (`TerrainDraw.PrepareShadows`). Depth only, through every other row and column of the Node's grid, morphed as that View sees it in cascade 0 and with its morph pinned off in the cached ones, so a Node's shape there depends only on the Node and its edges: a quarter of the Views' triangles (M3 slice 23), or as many under the [half grid](terrain-rendering.md#the-half-grid), whose switch redraws every cached cascade's ground. With Nodes split by measured error this saves no GPU time on the forest walk, but 0.75M triangles at p50 and 1.1M at p95, which the 8M bar needs. The trade: casters miss relief finer than two grid steps, which the receivers' normal offset covers; the slice's pictures show no difference. Out of view the selection stays coarse, so a ridge behind the camera casts at its coarse level.
- **Pipelines:** solid casters run no fragment shader. Cut-outs run only their coverage test. Both sides of every face draw. Where the device has `depthClamp`, a caster nearer the sun than the 2 km reach is flattened onto the near plane instead of clipped; without it, it is clipped.

The shadows pass, between the cull and the Views, draws each cascade into its layer. Every indirect draw there is the counted form.

## Refresh

Cascade 0 draws whole every Frame, unless its casters are still too (`StillNear`, on Low). Each later cascade is **cached** (`SunShadows`):

- **Wrap:** absolute cell (x, y) of the light's grid lives at texel ((x + phase) mod size) of its layer, so the snap's whole-texel moves scroll the box over the layer and no texel moves. Receivers add where the box's first texel lives.
- **Dirty rects**, in absolute cells, up to 16 a Frame, merged by least growth past that: the strips a scroll brings in; the old and new bounds of every MeshInstance whose placement, rotation, scale or mesh changed; the bounds of every CPU Scatter group that arrives, leaves, finishes its upload, crosses its arrival's shadow swap, moves, or draws a mesh row that changed (residency, Impostor, Caster Level, Stand-in target, arrival phase); every terrain Node that entered or left the selection, by Node and edges. The GPU Scatter casts nothing and does not count.
- **Drawing them:** the cached cull mode takes the instances over a rect, from the slices whose bounds reach one. The pass loads the layer, clears the rects' pieces, and draws their casters once per quadrant of the wrap a piece lies in, scissored to that quadrant's pieces. A caster unchanged outside a rect draws the same depth again, so redrawing it there changes nothing ([nature-shadow-cache.md](../research/nature-shadow-cache.md): Insomniac's scroll redraws the exposed edges the same way).
- **Whole redraws:** a reset (quality, or the first View's Reference Frame), the sun turning past the cascade's hold, a new texel (field of view or aspect), the anchor moving, a jump of half the side, the held depth running out, or a Frame prepared but never recorded (the swapchain out of date). At most one cached cascade a Frame; the others freeze, and their receivers read them as last drawn. A whole redraw resets the wrap's phase, so it draws once.
- **The sun's step:** the hold is 0.05° in every cascade, but on Low `ShadowSettings.SunStep` lengthens it with the texel: the shadow of a caster 40 m up the light (a 20 m tree, the sun 30° up) may step half a texel, but no cascade holds longer than 0.25°. In the sample's View (65°, 16:9) that holds cascade 1 for 0.11° and the far one for 0.25°, so at 20× time they redraw every 1.3 and 3 s instead of 0.6; cascade 0, whose texels are finer, keeps 0.05°. A step of 0.11° moves that tree's shadow by 7 cm. A cascade keeps the axes it was drawn with meanwhile, so two cascades may hold directions up to that far apart. The price: the shadow of a ridge 500 m up the light steps about three far texels at once, and under a low sun, where a tree's shadow reaches farther than 40 m, a tree's steps more too. The other qualities keep 0.05° everywhere.
- **Rolling refresh:** one cached cascade a Frame redraws a band of rows, so each comes round every 480 of its Frames and heals what the list misses: a cut-out's streamed texture, a change no stamp saw.

A cascade not drawn since a reset holds no point, so its receivers are lit until its turn comes, never shadowed by the layer's old contents. Turning the camera changes the terrain's selection out of view, which dirties those Nodes' ground.

## Receivers

Each View's constants carry every cascade as its receivers read it: rows from the View's axes into the light's, each with the camera's offset from the cascade's centre, so the GPU sees only small floats, and where the box's first texel lives in its layer. Receivers bind the maps in set 1, with a repeating sampler: each tap is held half a texel inside its cascade's box (less 1/512, so a wrapped neighbour takes no bilinear weight), then moved by that offset (`SunShadows.TapTexel`), which gives ClampToEdge's result in every cascade.

- **Filter:** hardware-compare PCF with Castaño's weights, through MJP's Shadows sample (MIT; `notices/MJP-Shadows-LICENSE.txt`): 1, 4 or 9 bilinear taps.
- **Hand-over along the light:** with the sun behind the camera and lower than about 42°, the ground ahead leaves cascade 0 by the box's far side before it reaches the blend band. It then changes cascade within a pixel, in the sample's View about 125 m ahead; on Low, whose cascade 0 is cached, only much farther out, as below. Captures in still air don't show it: followed over 12 m of walking, ground points that changed cascade changed no more in brightness than the ground beside them, in the forest and at its edge, with the sun 28° and 8° up ([#414](https://github.com/ShyRed/CaelithasEngine/issues/414)). Swaying shadows, trunks and crowns were not measured. The cached cascades hold at least 256 m more along the light, so they do this only under a low sun and much farther out.
- **Bias:** the receiver moves 1.5 texels of the cascade along its geometric normal and half a texel towards the sun. Casters add a hardware slope bias. A constant hardware bias would scale with depth's magnitude in D32_SFLOAT (Vulkan's depth bias for float formats).
- **Presets:** the visibility goes through the Shading Preset's `shadow` hook. Photoreal passes it through; Anime makes it a hard step ([shading-presets.md](shading-presets.md)).
- **Contact shadows** (N9b) multiply it by a short march over this Frame's depth, for grass, which casts no map shadow, and the creases under rocks ([contact-shadows.md](contact-shadows.md)).
- **Terrain:** both terrain fragment shaders pass it, times the textured ground's terminator, to the preset through `lightSurface` since slice 16, so under Anime the ground's shadows take the same hard step as meshes ([terrain-materials.md](terrain-materials.md#normals-and-lighting)).

## Deferred

- **Beyond 1 km:** a shadow-height pass per Surface Chunk, for relief at dawn and the far forest's canopy, is a slice of its own.
- **Wind:** casters sway in cascade 0 as the Views do, except on Low, from the same constants; the cached cascades keep the rest pose, so the wind never redraws them. There a swaying Foliage receiver looks its shadow up where it rests, so caster and receiver agree ([foliage.md](foliage.md#wind)). Where cascade 0 blends into cascade 1 (40 to 60 m, nearer on Low), a leafy swaying shadow hands over to a still Caster Level's.
- **Arrivals:** the cascades swap a CPU Scatter arrival at its halfway byte instead of fading it ([#213](https://github.com/ShyRed/CaelithasEngine/issues/213)); a fade in a cached cascade would redraw every arriving instance's region each Frame.
- **Occlusion per cascade:** none for now. Casters are frustum-culled only.

## Budgets and tests

- GPU: estimated 0.8 ms at 1440p on a high-end GPU and 1.5 ms on a mid-range one; measured on an RTX 5090 in [m3-results-light.md](../plans/m3-results-light.md#20-sun-shadows); with the cache, 1.38 / 2.26 ms (p50 / p95) on a laptop RTX 3070 (115 W) on the forest walk ([nature-results-shadows.md](../plans/nature-results-shadows.md#n9a-caster-levels-and-the-shadow-cache)).
- `SunShadowsTests`: CsCheck properties on the CPU mirror. They check that a fixed point moves by whole texels under sub-texel camera motion 6,400 km from the frame's origin, that texels are constant under rotation, that every slice corner is in its box, that the cascade pick is continuous in view but where a point leaves a box by its depth, which happens only past that cascade's slice, and that a cascade not yet drawn holds no point. For the cache: a simulated cached layer, followed through walks, jumps, sun turns, invalidations and unrecorded Frames, holds every cell where its wrap puts it, at its latest version, and the receivers' taps address it; a sun turn redraws whole only past each cascade's hold, and the held depth only past its slack.
- `InstanceCullTests`: the cached mode's choice per instance (`InstanceCull.CastCached`). `ViewTests`: a cached cascade that a walk scrolled and a moving cube dirtied matches the same cascade drawn whole, with no allocation on the way.
- `ViewTests`: two camera poses less than a texel apart draw the same nearest map, bit for bit. The llvmpipe goldens show Minimal's shadows.
- Not on CI: lavapipe draws Minimal, one cascade, so cascades 1 to 3, the 4- and 9-tap filters, the blend band and Impostor casters run only on a hardware GPU; one Gpu test draws two small cascades there to check the cache. The CPU mirror covers the rest of the maths.
