# Terrain rendering (M2 slice 15)

Date: 2026-12-13. Legend: [V] = fetched and checked this session at a primary source (URL given); [S] = secondary source (named); [M] = from memory, re-verify; [calc] = our arithmetic, [A] = analysis.

Scope: three open questions for the shared 65x65 grid mesh drawn once per visible Node from a pool of 1,024 Surface Chunk slots (67x67 samples of 16 B: float3 position relative to a double origin plus a two-snorm16 octahedral normal). Camera-relative rendering, CDLOD ranges and balancing are in [cube-sphere-lod.md](cube-sphere-lod.md) and are not repeated. Not reached: Mesa's `lvp_device.c` (gitlab returned an Anubis block, the GitHub raw path 404ed), so lavapipe values are [M]. Cesium's own "precisions" blog URL 404ed; the author's archived post (AGI) was read instead.

## 1. Tile pool layout

**Pool size.** [calc] 1,024 x 67 x 67 x 16 B = 73,547,776 B = 70.1 MiB (the "73.5 MB" in decimal). One 16 B sample is one `uint4`: a single 128-bit load.

**Limits**

| Limit | Spec minimum | Real devices | Tag |
| --- | --- | --- | --- |
| `maxImageArrayLayers` | 256 (Core); 2048 (Roadmap 2022, Vulkan 1.4) | Windows, 2,956 reports: 91.9% = 2048, 7.4% = 8192, 0.4% = 65536, 0.1% = 1 (3 reports). Linux, 3,016 reports: 75.2% = 2048, 23.4% = 8192, 0.9% = 65536, 0.5% = 256 | [V] |
| `maxImageDimension2D` | 4096 (Core); 8192 (Roadmap 2022) | 67 is nowhere near any limit | [V] |
| `maxStorageBufferRange` | 2^27 = 134,217,728 B | Windows: 78.5% = 4,294,967,295; min seen 134,217,728 (6.0%) | [V] |
| `maxBufferSize`, `maxMemoryAllocationSize` | 2^30 each | not checked on gpuinfo | [V] |
| `maxPerStageDescriptorSampledImages` | 16 (Core); 200 (Roadmap 2022) | not checked | [V] |
| `maxPerStageDescriptorUpdateAfterBindSampledImages`, `maxDescriptorSetUpdateAfterBindSampledImages` | 500,000 each, only when `descriptorIndexing` features are supported | gpuinfo page for the name returned "wrong limit name"; not checked | [V] |
| `maxMemoryAllocationCount` | 4096 | one image per slot costs up to 1,024 allocations unless sub-allocated | [V] |

Spec: https://docs.vulkan.org/spec/latest/chapters/limits.html (Table 2, "Required Limits"). gpuinfo: https://vulkan.gpuinfo.org/displaydevicelimit.php?name=maxImageArrayLayers&platform=windows , `...platform=linux` , and `...name=maxStorageBufferRange&platform=windows`.

- [V] The spec says `maxStorageBufferRange` "does not apply" when `shader64BitIndexing` is enabled. That limit bounds descriptor ranges, so it is a descriptor limit, not a limit on the device address itself.
- [A] A buffer reached by device address has no per-access range limit beyond the buffer size (`maxBufferSize`, at least 1 GiB). Pointer loads need `bufferDeviceAddress` (core in 1.2). We could not find a primary line stating "no range limit", so treat this as analysis.
- [A] 1,024 layers is safe on Roadmap 2022 (2048) and on 99.5% of Linux and 99.9% of Windows reports. It fails only on 256-layer devices (15 Linux reports).
- [A] The pool fits in one plain storage-buffer descriptor: 73.5 MB is 55% of the guaranteed 2^27 range. So BDA is not needed for the 1,024-slot pool, only if the pool grows past 128 MiB (about 1,870 slots).
- [M] Lavapipe: `maxImageArrayLayers` 2048, `maxStorageBufferRange` 1<<27 or larger, `maxImageDimension2D` 16384, descriptor indexing and BDA exposed. Re-verify in `lvp_device.c` before relying on it. Lavapipe is the CI device, so any choice must run there.

**Texture fetch versus buffer load in a vertex shader.** [M] No vendor guide was found that ranks them; none fetched. Memory recollection: modern GPUs run both through the same L1/L2, a texture adds a sampler-state lookup and tiling that helps 2D locality, and a buffer load returns raw bits with no format conversion. We do exact integer-coordinate fetches (no filtering, no mips), so a texture buys nothing. [A] An SSBO row stride of 67 x 16 B = 1,072 B gives sequential 16 B loads per vertex, which coalesce well across adjacent vertex ids.

**What other terrain renderers do.** CDLOD uses a heightmap texture read with vertex texture fetch; its paper names that fetch as a possible GPU bottleneck [V: [paper](https://aggrobird.com/files/cdlod_latest.pdf), "GPU performance"]. Its shader reads the full-resolution mip 0 for every level and the normals come from a normal map in the pixel stage [V: [CDLODTerrain.vsh](https://github.com/fstrugar/CDLOD/blob/master/source/BasicCDLOD/Shaders/CDLODTerrain.vsh)]. [M] Unreal Landscape reads a heightmap texture in the vertex shader. [M] Cesium streams per-tile vertex buffers (quantized-mesh). None keeps full 3D positions per sample.

**Recommendation**

| Option | Pros | Cons | Verdict |
| --- | --- | --- | --- |
| 2D array texture, 1,024 layers | one descriptor; 2D cache locality | needs 128-bit format (RGBA32_UINT) and bit casts; layer limit risk on 256-layer devices; copy via image layout transitions | second choice |
| Bindless, one image per slot | per-slot residency | 1,024 images and allocations; needs descriptor indexing (500,000 min); heavy update-after-bind churn; lavapipe support [M] | reject |
| One storage buffer (descriptor), later BDA | no format or layer limits; one `uint4` load; plain `vkCmdCopyBuffer` into a slot offset; fits the 2^27 minimum | no hardware 2D tiling | **recommended** |

## 2. Morph popping at the far range

**What CDLOD does** [V: paper, "LOD distances and morph areas", "Morph implementation", "Granularity issues"]
- Each vertex morphs by its own distance. Per-node morphing (Ulrich) is the contrast the paper draws.
- The morph area is "usually the last 15%-30%" of each level's range. A node supports exactly two layers: its own and the next coarser.
- At morphK = 1 the node "exactly matches" the next coarser layer, so the swap is seamless. Edge vertices must stay identical between nodes, so the distance function must be consistent over the whole domain.
- Granularity: a too-small range or too-shallow tree leaves two transitions inside one node. Shrinking the morph area helps but makes transitions visible.
- Far end: the last level's range is the view distance. The paper says nothing about the last level fading out; there is no coarser grid to morph into.
- Code detail already recorded in [cube-sphere-lod.md](cube-sphere-lod.md) section 1 [V]: morph end is lerped 1% toward start so K reaches 1 slightly early. [A] Reason: float noise could leave K at 0.9999 when the parent replaces the node.
- "Safe" condition [V, same doc]: the farthest point of a node's box must lie inside the next coarser level's `morphStart`. Then no vertex ever needs a grid two levels coarser.

**Normals and lighting.** [V] The CDLOD vertex shader fetches no normals; the pixel stage reads a normal map in texture space, so the lighting normal is not tied to the morphed mesh and does not pop when vertices move. [A] We interpolate per-vertex octahedral normals. If positions morph and normals do not, a node swap flips normals from the fine set to the coarse set at once, a visible lighting pop on slopes. Fix: morph the decoded normal toward the normalised average of the two even neighbours by the same K. At K = 1 that equals the coarse node's normal only if the coarse generator averages the same way; otherwise a small step remains. Alternative, as CDLOD: a per-Chunk normal texture in the pixel stage, at the cost of a second pool.

**Midpoint versus snapping.** [V] CDLOD snaps odd vertices by subtracting the fractional part, then re-samples the height at the snapped xy. The collapsed triangles are degenerate. It needs the full-resolution heightmap, not the coarse level's heights. [A] We hold only the 67² samples of one Node, so our "midpoint of the two even neighbours" is a legitimate morph target: even samples are shared with the parent grid, so the target equals the coarse surface along every coarse grid line. It needs no coarse data.
- For an odd/even vertex (one odd index) the midpoint of its two even neighbours lies on a coarse edge. Exact on the coarse mesh.
- For an odd/odd vertex (cell centre of a coarse quad) the target must lie on the coarse quad's **diagonal**, because the coarse mesh is two triangles on one diagonal. The midpoint of the other diagonal is off the coarse surface on curved terrain.
- [A] So the diagonal convention must be uniform: the same direction in every cell of the 65x65 grid, and odd/odd vertices target the midpoint of that diagonal's endpoints. An alternating (checkerboard) diagonal breaks it: fine cells inside one coarse quad would disagree about the diagonal.
- The paper only says "eight triangles collapse into two". It gives no diagonal rule [V]; the demo's connectivity lives in the index buffer, not the shader [V, vsh]. The uniform-diagonal rule is our analysis.

**Where hand-over pops come from, and what hides them** [A]
1. K not yet 1 at swap (cured by the early end).
2. Normals (above).
3. Border mismatch with a still-fine neighbour (needs balancing and edge flags).
4. Far view distance: no coarser level exists, so the farthest nodes end abruptly. Use atmospheric haze or fog to hide it. Proland was not read.

## 3. Vertex precision on a 6,371 km body

[V] Single floats keep about seven digits. Ohlarik targeted 1 cm and found that holds only to about 131,071 m from the origin; earth-centred coordinates (6,356,750 m) exceed it and jitter. RTC puts a double-computed offset in the matrix; RTE subtracts the eye on the CPU; GPU RTE splits each double into a high and low float and subtracts both parts separately. The author's hi/lo combination had about 1.35 cm 3D error and doubled the position data, and left long edges between far-apart vertices untested. https://help.agi.com/AGIComponents/html/BlogPrecisionsPrecisions.htm
[S] Search snippets on the same page and on virtualglobebook.com ("Under the Hood of Virtual Globes") say Cozzi and Ring's book (chapter 5, OpenGlobe) ships GPU RTE code. The book itself was not read [M].

**Error of a vertex stored relative to a Node origin** [calc]. Node size = (pi/2)R/2^L, local magnitude <= half the corner-to-corner span, float ulp = 2^(floor(log2 m) - 23). Pixel at the range limit: range(L) = NodeError(L-1) x 935 / 4, so one pixel there is NodeError(L-1)/4 = range/935.

| Level | Node size | Local magnitude | ulp, Node-relative | ulp, body-centre-relative | Pixel at range limit | Vertex spacing |
| --- | --- | --- | --- | --- | --- | --- |
| 5 | 313 km | 221 km | 1.6 cm | 0.5 m | 2.4 km | 4.9 km |
| 10 | 9.8 km | 6.9 km | 0.49 mm | 0.5 m | 76 m | 153 m |
| 15 | 305 m | 216 m | 15 um | 0.5 m | 2.4 m | 4.8 m |
| 20 | 9.5 m | 6.7 m | 0.48 um | 0.5 m | 7.5 cm | 15 cm |

- [calc] Level 20 spacing is 0.15 m, not the brief's 2 m (level 16). The ratios below do not depend on it.
- [calc] The ratio ulp / pixel-at-range is constant in L: about 6.4e-6 pixel, so even 4 ulp of accumulated error is about 2.6e-5 px (power-of-two boundaries can double it). Node-relative storage does not degrade with level.
- [calc] Body-centre-relative storage has a 0.5 m ulp. It exceeds a pixel (7.5 cm at level 20, 0.6 m at level 17) from level 18 and shows as visible jitter well before that. Reject it.
- [calc] The final camera-relative sum has ulp(d) at distance d, about 935 x 2^-23 = 1.1e-4 pixel at any d. Fine.
- [A] Morph in float: `lerp(a, mid, K)` has an error of a few ulp of the local magnitude, again 1e-5 px class. It loses nothing material. The one place it matters is K = 1: then the morphed odd vertex is the float midpoint, which differs by about an ulp from what the parent would store. Same 1e-5 px.
- [A] Slang emits no NoContraction for `precise`, so an FMA may fuse `hi + M*local`. That differs per node and adds a few ulp to the mismatch below, no more.

**Cracks between neighbours with different origins.** Two Nodes store a shared border vertex as `float(p - origin_A)` and `float(p - origin_B)`, then each draw adds a different `hi`, `lo`. The sums differ by a few ulp, [calc] about 1e-4 px as above; they are not bit-identical in general. [A] Vulkan's rasterisation rule makes a shared edge watertight only when both triangles see bit-identical vertex positions after the same transform; positions snap to a fixed-point grid with `subPixelPrecisionBits` (at least 4, typically 8) [M]. A 1e-4 px mismatch moves a vertex across a snap boundary with probability about 1e-4 x 256 = 3% per shared vertex; each such event opens a gap at most 1/256 px wide, so a pixel centre falls in it with probability near 0.4% per edge pixel. Expect rare single-pixel sparkles, hard to see, but they exist on long edges at 1080p.

**Mitigations (cheapest first)**
1. **Skirts.** Drop each Node edge down by about 2 x its error. Hides any gap with no data dependence. [A] Cost: 4 x 64 extra quads per instance.
2. **Border vertex from the coarser Node.** Edges flagged "facing coarser" already morph to K = 1 on that edge, so their float positions should be computed by the same formula the coarser Node uses. That removes the morph mismatch but not the origin mismatch.
3. **Clear colour behind terrain** the same tone as the terrain at distance: hides a one-pixel hole that shows only the background. Cheap, universal, and the design should already do it. Pair it with skirts.

## What this means for slice 15

- Store the pool as **one storage buffer** (70.1 MiB, one `uint4` per sample). Skip the array texture and bindless options. Built: reached by device address, as the Views pass already reaches its per-View constants, which also lifts the 128 MiB descriptor range.
- Test the pool on lavapipe early; confirm its `maxStorageBufferRange` in `lvp_device.c` ([M] here).
- Keep **Node-relative** local positions. Float error is about 1e-5 pixel at every level; body-centre-relative storage fails by level 14-18.
- Use a **uniform diagonal** in the 65x65 index buffer and morph odd/odd vertices toward the midpoint of that diagonal, odd/even toward the edge midpoint. Add one test comparing the morphed fine mesh at K = 1 with the parent's triangles (within 1e-5 px).
- **Morph the normal** with the same K, and end K slightly early (1% as CDLOD) so the swap happens at K = 1.
- Add **skirts** plus a clear colour near the haze colour; do not rely on bit-identical borders. Add one regression render test at a level-20 border if the CI device allows it.
- Fade the farthest level into **haze** rather than expect a morph to hide the far limit.
- Reconcile the brief: level 20 is 0.15 m spacing under the stated formula, 2 m at level 16.

What was built and measured is in [terrain-rendering.md](../design/terrain-rendering.md). Not done from this list: the K = 1 comparison with the parent's triangles (a CPU test checks shared edges instead) and the level-20 border render test.

## Sources

- Vulkan spec, limits chapter: https://docs.vulkan.org/spec/latest/chapters/limits.html [V]
- gpuinfo `maxImageArrayLayers` Windows: https://vulkan.gpuinfo.org/displaydevicelimit.php?name=maxImageArrayLayers&platform=windows [V]; Linux: https://vulkan.gpuinfo.org/displaydevicelimit.php?name=maxImageArrayLayers&platform=linux [V]; `maxStorageBufferRange`: https://vulkan.gpuinfo.org/displaydevicelimit.php?name=maxStorageBufferRange&platform=windows [V]
- Strugar, CDLOD paper: https://aggrobird.com/files/cdlod_latest.pdf [V]; shader: https://github.com/fstrugar/CDLOD/blob/master/source/BasicCDLOD/Shaders/CDLODTerrain.vsh [V]; code (MIT): https://github.com/fstrugar/CDLOD
- Ohlarik, "Precisions, Precisions" (AGI archive): https://help.agi.com/AGIComponents/html/BlogPrecisionsPrecisions.htm [V]
- Cozzi and Ring, 3D Engine Design for Virtual Globes, ch. 5; slides: https://virtualglobebook.com/Under_the_Hood_of_Virtual_Globes.pdf [S, not read]
- Mesa lavapipe: https://gitlab.freedesktop.org/mesa/mesa/-/blob/main/src/gallium/frontends/lavapipe/lvp_device.c [M, fetch blocked]
