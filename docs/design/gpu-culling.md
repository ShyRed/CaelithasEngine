# GPU culling

Status: built (M3 slices 11, 12, 13 and 19) · Package: `CaelithasEngine.Rendering` · Split out of [rendering.md](rendering.md)

How the Views pass culls, picks Detail Levels and hides what is behind other geometry, all on the GPU. Research: [gpu-driven-culling.md](../research/gpu-driven-culling.md), [two-pass-hi-z.md](../research/two-pass-hi-z.md).

## Decisions

| Area | Decision | Why |
| --- | --- | --- |
| Occlusion | Two-pass Hi-Z, last Frame's visibility bit per instance and View | No previous transforms or pyramid kept; a newly visible instance draws in the same Frame |
| Pyramid | `R32_SFLOAT`, **MIN** reduction, levels halve rounding up | Reversed Z puts the farthest depth lowest; odd sizes stay exact |
| Build | 4 clamped integer loads per texel, one dispatch per level | Each View's area is clamped, so a build never reads another View's depth; no min-max sampler feature needed |
| Foliage | Culled against a second pyramid, never feeds one | Alpha-tested depth occludes falsely |
| Terrain | Its Nodes take the same two phases in `terrain-cull.slang`, with the same sphere test (`hiz-test.slang`), and feed both pyramids ([terrain-culling.md](terrain-culling.md)) | Ground is the largest occluder; one test for both keeps them conservative alike |
| Detail Levels | Screen size with a stateless **Fade Band** | No pop, no timer, no hysteresis state |

## Records and phases

Instances are 32-byte records in one pool (`InstancePool`), each in an **Instance Group** whose origin each View turns into hi/lo in double. The cull, the mesh and Impostor shaders and the terrain cull ask for `ShaderFloats.Precise`, so no driver reorders those hi + lo sums ([views-and-depth.md](views-and-depth.md)). The cull places an instance's sphere centre in the same order as the mesh places a vertex, `hi` plus the instance's offset first, so a sphere near the camera is not off by the rounding of an offset hundreds of metres long. A flag in the record marks foliage: every instance of a Foliage-kind mesh, which sways ([foliage.md](foliage.md)). A Foliage mesh's sphere grows by the most the Frame's wind moves a vertex, for the frustum and the pyramid, not for the Detail Level. One cull shader (`cull.slang`), its mode a specialisation constant (early, late, foliage, scatter, shadow), appends visible instances per mesh and Detail Level. One draw command per mesh, level and Submesh is shared by all phases: each phase appends after the last (instances that do not fade from the front of the command's run, those that fade from its back), and `compact.slang` emits only the new runs of each command, so every phase draws in one `vkCmdDrawIndexedIndirectCount` per pipeline bucket ([materials.md](materials.md#vertices-and-pipelines)). The `cull` pass tracks no image; its buffers carry their own barriers (`ViewPass`, `InstanceCull`). **Previous transforms:** a record never moves, so each group and MeshInstance keeps its last Frame's `GroupView` per View, and the ring carries those beside this Frame's, by the same rows, for the pre-pass's motion ([depth-prepass.md](depth-prepass.md#motion)).

## Pass order

Per View, inside the Views pass:

1. `cull-early` (in the `cull` pass, all Views): frustum and Detail Level, drawn if last Frame's bit is set. No occlusion test. Then each Shadow Cascade drawn this Frame, as a cull view of its own over the slices whose bounds may cast into what it draws: cascade 0, unless Low caches it, in the shadow mode (its box, a fixed Detail Level, no fade, no occlusion, no Scatter instances), each cached cascade in the cached mode (only instances over its dirty rects, casting an Impostor, a Caster Level or the last level; [sun-shadows.md](sun-shadows.md#casters)). The cull pass ends with the terrain's uploads and its early Node cull, so the `shadows` pass can draw the first View's Nodes into each cascade.
2. `draw-early`: those instances, then the early terrain Nodes.
3. `hiz-build`: pyramid 1 from the depth so far, when the View has solid instances or terrain.
4. `cull-late`: every solid instance, then every terrain Node, against pyramid 1; rewrites the bits; draws what is visible and was not drawn early.
5. `draw-late`: instances, then terrain Nodes.
6. `hiz-build` and `cull-foliage`: foliage, then the GPU Scatter's groups in the scatter mode, against pyramid 2, only when the View has either. The Scatter's slices follow every other group's, so each mode takes one range. The scatter mode keeps an instance while a hash of its position is below `min(1, r0 / d)` and `d < end` ([grass-rendering.md](../research/grass-rendering.md#2-density-and-fade-by-distance)), measured from its root, and grows its sphere by the widening; the vertex shader widens it and sinks it into the ground before the cull drops it, so the thinning discards nothing (a Detail Level's Fade Band still dithers). Grass casts no shadow: a shadow mode leaves Scatter instances out.
7. `draw-foliage`, then the sky.

Every indirect draw in the Views pass is counted: `vkCmdDrawIndexedIndirectCount`, for a single command too, with its own `instanceCount` as the count and a maximum of 1. On Mesa 26.2.4's lavapipe, a plain `vkCmdDrawIndexedIndirect` recorded after a counted draw drew nothing. Its command (`indexCount`, `instanceCount`, firstIndex, vertexOffset and firstInstance 0) and its records read back right, the same records drawn with `vkCmdDrawIndexed` showed, and sync validation was clean. To check it again on a newer Mesa: switch `TerrainDraw.DrawPhase` back to the plain call and run `DawnRunTests` in the nightly. `morning-sunrise` then loses its ground, while `TerrainRenderingTests`, which draws no instances, still matches.

`compact.slang` also adds each emitted command's draws, instances and triangles (`indexCount / 3 × instanceCount`) to a small host-visible buffer per frame slot, one sum for the Views and one for the cascades. The renderer reads the slot when it comes round again, and the terrain adds its own Nodes, commands and shadow draws, as `Renderer.DrawCounts` (M3 slice 23): what the exit criterion's count of triangles and commands reads, with no stall. `RenderingSettings.DetailBias` scales every screen height the pick compares by 2^−bias, in the Views and the scatter mode alike, as `scatter.w` of the View's constants; the shadow mode keeps its fixed level.

`RenderingSettings.FarDetailBias` moves only the switches past Level 0's, by 2^bias in the mesh's own record (`InstanceCull.SwitchHeight`), so near content keeps its finest level while the rest gets cheaper. The last mesh level always keeps some distance of its own before the Impostor, and no two Fade Bands meet at Level 0's switch. A level left with no height of its own never draws: its commands carry the mesh of the next level that does (`InstanceCull.ShownLevel`), so Level 0 fades straight into that, and the pick stays as it is. Casters take a level by its number, whatever the biases, so shadows change only where that very level is left out and its commands hold the next one's mesh; Low's cascades cast the last level, which never is. The sample's Low sets it to 1: before its `DetailBias` of 1, which doubles all of them, its trees fade from Level 0 into Level 2 at 0.5 of the View's height, into Level 3 at 0.28 and into the Impostor at 0.19.

**One instance's own bias** (`MeshInstance.DetailBias`, #661) adds to the picture's, for what a player looks at closely while a Graphics Quality saves on everything else. It is on the instance, as the same mesh is the hero in one place and one of fifty in another. It scales all switch heights of the row the instance names (`InstanceCull.SwitchScale`; the sum counts from −4 to 3), so the order of the switches stays, and fades, the Impostor's start and the calming of wind before it follow without a change in a shader. A posed body has a row of its own anyway. A rigid instance takes one that draws its mesh's own levels with its draws, shared by all with that mesh and bias, for as long as one of them is drawn (`BiasedRows`). Shadows don't follow: no shadow map picks a level by the size on screen. Scatter instances have none of their own.

The depth target moves attachment → shader-read → attachment between scopes, so depth targets carry `SAMPLED` usage. The visibility bits are one buffer, one bit per pool slot per View, rebuilt zeroed when the pool or the View count grows. A bit can be wrong for one Frame: zero after a rebuild, or stale when a freed slot is reused or a removed View shifts the indices. A zero bit moves the instance to the late draw, and a stale set bit draws it early without an occlusion test. The late phase retests every instance and rewrites its bit, so either costs one Frame's time, never a wrong pixel.

## Placements

The foliage cull works out once, for each Foliage instance it draws as a mesh, what all its vertices share (`PlacedInstance`, `placement.slang`): the turn, scale and origin from the mesh's axes to the View's, the wind on it, and its sphere for the Anime hull, in this Frame and the last. The visible list then names that placement instead of the pool slot (`FlagPlaced`), and a vertex reads it and adds only its own sway. Each vertex used to work all of it out again, up to four times a Frame with the pre-pass's motion and the shading, and twice that under a hull. On an AMD integrated GPU the forest's draws cost nothing but that: with every triangle moved off the screen they took as long. The placements took 5 ms off a Frame there, 6 to 7 under Anime ([results](../plans/nature-results-igpu-savings.md#foliage-placed-once-an-instance)).

- **One path of maths:** `placementOf` serves the cull and the vertex shader. An instance without a placement has its vertices call it: one not flagged as foliage, a cascade's caster, the GPU Scatter's (many, and small), an arrival's (two meshes on one row), and those past the limit. The flag in the visible list alone tells the vertices which it is, not their mesh's kind: an instance flagged as foliage may draw a Static mesh.
- **The limit** is 32,768 placements a View, 176 bytes each, and never more than the scene's Foliage instances: at most 5.8 MB a View and frame slot, after the cull views' parts of the work buffer. The cull counts down what is left.
- **The picture** is the same but for rounding: at most 2 of 102,400 pixels of the tests' tree differ by more than 2 of 255 from the vertex's own sums. Under MSAA more do, as a cut-out's sample mask turns with the last bits of its depth.

## Pyramid

Level 0 is ceil(area/2) of the View's depth, and each level is ceil(parent/2); a texel takes the min of its 2×2 parents, the second row and column clamped to the parent's last. A pixel maps to level m by `p >> (m+1)`. The image is shared by all Views, its base rounded up to powers of two per axis so Vulkan's round-down mips hold every level: about 8 MB at 1440p. `HiZ` is the CPU mirror.

The occlusion test projects the bounding sphere's 2D tangents (Mara and McGuire 2013), picks the level where the box spans at most 2×2 texels, and calls it hidden when the sphere's nearest point lies behind all 4: `near/(forward − r) < min`. A sphere reaching the near plane is never hidden.

## Fade band

An instance whose height on screen h lies in `[s, s(1 + 0.1))` above a switch height s draws in both levels. Its fade byte is `1 + min(⌊127t⌋, 126)` with t the position in the band; the coarser copy gets the byte with bit 7 set, and 0 means whole. The fragment shader keeps a pixel when an R2 dither of its position, in 32-bit fixed point and 0..127, is below the threshold, with the coarser copy inverted, so each pixel shows exactly one level. Above the last level's switch height of a mesh with a ready Impostor, the coarser side is the Impostor, the level past the mesh's in every phase ([impostors.md](impostors.md#draw)). Without one there is no coarser level to show. The instance draws only its finer side, so it dissolves out over the band instead of fading into another level. CPU and GPU agree bit for bit (`InstanceCull.Keeps`); every 8×8 block shows the finer level within 3/64 of its share. Under TAA the dither adds an offset per jitter phase, so each pixel shows the finer level in its share of the eight phases within one. With or without TAA, the coarser copy's depth sits 2⁻¹⁵ back, so where the levels' triangles coincide only the kept level shades ([depth-prepass.md](depth-prepass.md#known-limits)).

### Arrivals

A CPU Scatter variant is a row of its own (`CpuScatterLayers`, [progressive-content.md](progressive-content.md)). Each Frame `ViewPass` points it at the variant's mesh once resident, else a resident sibling of its species (a Stand-in), else nothing. When that changes under placed instances, the row carries an **arrival** for 0.25 s: the fade byte from the time since the change, `1 + min(⌊127t⌋, 126)`, and the row of the mesh it replaced. The cull draws the new mesh on the finer side at the level it picks, with no Fade Band meanwhile, and the replaced mesh on the coarser side at its own level, never as its Impostor, whose frames would read the new row; it sways by the new row's wind for those 0.25 s. That is one word per mesh row and no per-instance state. A CPU Scatter Node newly placed fades in the same way from nothing: its Instance Group's threshold, in its GroupView's row 1 w, from the first Frame it draws, picks only its level, with no Fade Band and no replaced side. Shadow cascades never fade: they cast the replaced mesh below byte 64 and the new one from it on, all cascades in the same Frame (`InstanceCull.ArrivalThreshold`, `ArrivalShadowSwap`); the cached cascades redraw the bounds of the groups drawing that row at both changes.

## Tests

A tree the cull placed draws as one its vertices place, in the wind and with outlines (`FoliageTests`). CPU properties: the Detail Level and fade pick from 1 m to 1e9 m, the Hi-Z test against a ray-traced oracle, and the dither's per-pixel exclusivity and block coverage (`InstanceCullTests`). GPU (nightly): the cull matches the mirror and leaves out only what the final depth hides; solid walls hide instances and foliage walls do not (`ViewTests`).

## Measured

RTX 5090, 1M cubes in three Detail Levels over 2 km × 2 km and 4 m high, 10% of them foliage, the camera inside at 2 m; five runs of 60 Frames, medians per run, on a GPU shared with other work (outliers to 1 ms were other work). Per View, in ms at 1080p / 1440p:

| Step | 1080p | 1440p |
| --- | --- | --- |
| `cull-early` (the `cull` pass) | 0.02–0.03 | 0.02–0.03 |
| Pyramid 1 | 0.024–0.028 | 0.030–0.034 |
| `cull-late` and compaction | 0.015 | 0.015 |
| Pyramid 2 | 0.019–0.020 | 0.024–0.025 |
| `cull-foliage` and compaction | 0.013 | 0.012 |

Cull plus both pyramids: about 0.1 ms at 1440p, against the 0.5 ms budget. Grass (slice 19): 513,000 Clumps on 25 Nodes add 0.41 to 0.67 ms to the `views` pass, culled and drawn ([grass-rendering.md](../research/grass-rendering.md#design-and-results-slice-19)). A pyramid costs mostly its one dispatch and barrier per level, not its texels.

