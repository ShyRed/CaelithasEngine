# Forest review: terrain on flat ground and objects on the ground

Date: 2026-12-16. Legend: [V] = fetched and read this session (URL given; some through a summarising fetch); [S] = secondary source or search summary (named); [M] = from memory, re-verify; [calc] = our arithmetic or a CPU probe run this session; [A] = analysis. Overview and verdicts: [forest-review.md](forest-review.md).

## 1. Triangles on flat ground

### How the engine does it today

- [V] A Node's geometric error is its nominal vertex spacing, not a measured deviation: `DetailView.NodeError(radius, level) = π/2 · radius / (64 · 2^level)` (`src/CaelithasEngine.Universe/Surfaces/DetailView.cs`, lines 15 and 47). Nothing per Node is measured or stored; the Node's height range only sizes its bounding sphere (`DetailSelector.cs`, around line 178).
- [V] A Node splits while the camera is nearer its sphere than `NodeError · ProjectionScale / PixelError` (`DetailSelector.cs`, line 151). The default `PixelError` is 8 px (`TerrainOptions.cs`), raised up to 2× only when the Tile Pool is full. Morph ranges, skirt depth (`terrain.slang`, `morph.z`) and eviction priority use the same `NodeError`.
- [V] Every drawn Node is the full shared 64 × 64-quad grid, 8,704 triangles with skirts ([terrain-rendering.md](../design/terrain-rendering.md)). Nothing coarsens a flat Node.
- [A] So "pixel error" is really a pixel spacing. Every quad projects to at most 8 px at its near edge. On ground seen at a grazing angle those quads become triangles about 8 px wide and 1 to 2 px tall, whatever the relief. This is what the wireframe shots showed. It is CDLOD's distance-only rule working as documented. It is not a bug, but the feature that adapts to relief is missing.
- [V] The sample's terrain has no relief below about 200 m: `DetailOctaves = 10` over the default `DetailWavelength` of 100 km gives a finest octave cell of 100 km / 2^9 ≈ 195 m at about 9.8 m amplitude (`TerrainRecipe.cs`; `DawnWorld.cs` in the sample) [calc]. Yet level 20 (0.16 m quads) is drawn within about 38 m of the eye, where level 19's Nodes split.

### How far each level really is from the ground (CPU probe)

[calc] We sampled `TerrainSurface.Sample` of the dawn world around the start (±300 m, 40 patches × 6 quads × 49 points per level). The table gives the largest gap between a level's triangulated grid (the renderer's diagonal) and the true surface:

| Level | Quad spacing | Max deviation | Mean |
| --- | --- | --- | --- |
| 12 | 41.4 m | 0.91 m | 0.19 m |
| 13 | 20.7 m | 0.26 m | 0.048 m |
| 14 | 10.4 m | 0.066 m | 0.012 m |
| 15 | 5.18 m | 0.015 m | 0.003 m |
| 16 | 2.59 m | 4.3 mm | 0.9 mm |
| 17 | 1.30 m | 1.0 mm | 0.2 mm |
| 18 to 20 | 0.65 to 0.16 m | ≤ 0.3 mm | — |

- [calc] The deviation falls about 4× per level, as a smooth surface should (error ∝ spacing²). At 8 px, a level-16 Node 2 m from the eye is off by 2 px at most, but today's rule draws level 20 there.
- [calc] A flat-plane model of the selector (camera 1.7 m up, 60° vertical field of view, 1080p, the 91° horizontal wedge, CDLOD rings from level 7) counts the drawn Nodes:

| Rule | Nodes in view | Finest level drawn |
| --- | --- | --- |
| Spacing, 8 px (today) | 226 | 20 |
| Spacing, 16 px (slice 23's experiment) | 82 | 20 |
| Measured deviation, 8 px | 82 | 16 |
| Measured deviation, 2 px | 130 | 17 |
| Measured deviation, 1 px | 136 | 17 |

- [A] The model ignores relief that lifts far hillsides into view and the four-neighbour rule, so real counts are higher: slice 23 measured about 540 Nodes' worth (below). The ratios are what carry over. Under the measured rule the near field (levels 12 and finer) drops about 4×. The rest is the far ring, which the model's 40 km cut-off sets.
- [V] Slice 23's runs at 1080p on the local RTX 5090 (not committed): terrain triangles, Views and cascades together, were 5.4M of 5.9M on the meadow start and 4.7M of 10.4M walking (p50). At 16 px the walk drew 2.6M terrain triangles, 7.3M in all, and the GPU p50 went from 5.8 to 4.7 ms. On the meadow, MSAA off took the early draw (terrain and Impostors) from 2.6 to 0.9 ms. [A] Sub-pixel-tall terrain triangles are poison for MSAA and quad shading, so coarser near-field terrain should cut MSAA's cost as well. Re-measure MSAA after this lands.

### How others do it

- [V] Losasso and Hoppe's geometry clipmaps make the tessellation independent of local roughness on purpose, for steady frame times, aiming at near pixel-sized triangles. They name adapting level sizes to smooth terrain as future work. https://hhoppe.com/geomclipmap.pdf
- [S] Strugar's CDLOD selects by 3D distance alone, with morphing. The paper text was unreachable, so this rests on the abstract and surveys. https://www.semanticscholar.org/paper/6a75892f45b72f8765379134e8d2a4ed6a04f1b0
- [S] Ulrich's chunked LOD tests ρ = δ / D · K, with δ each chunk's precomputed maximum geometric error. Source: secondary tutorials, e.g. https://www.cs.cit.tum.de/fileadmin/w00cfj/cg/Research/Tutorials/Terrain.pdf. [V] The project page gives the data's 4 m error tolerance at about 2 px. https://tulrich.com/geekstuff/chunklod.html
- [S] Cesium estimates heightmap terrain's level-zero geometric error from the ellipsoid and tile width only, i.e. from spacing, like us (`getEstimatedLevelZeroGeometricErrorForAHeightmap`, https://cesium.com/learn/cesiumjs/ref-doc/TerrainProvider.html). Its quantized-mesh tiles are TINs simplified at build time, with few triangles on flat ground. https://community.cesium.com/t/clarifying-geometric-error-in-cesium-world-terrain-quantized-mesh-tiles/45699
- [V] Unreal's Nanite landscape decimates vertices where terrain is simple, such as flat areas, keeping the regular grid only up close. https://dev.epicgames.com/documentation/unreal-engine/using-nanite-with-landscapes-in-unreal-engine. [S] Users of classic Landscape report flat areas wasting nearly all triangles. https://forums.unrealengine.com/t/is-it-possible-to-reduce-the-landscape-triangles-count/1963136
- [V] Unity's `heightmapPixelError` bounds the popping in pixels; whether it is measured per patch is not stated. https://docs.unity.com/en-us/engine/current/script-reference/unityengine/terrain/heightmappixelerror
- [S] Far Cry 5 picks terrain LOD by distance with an artist bias per node (summary of Moore, GDC 2018: https://wolfand11.github.io/blogs/graphics/TerrainRenderingInFarCry5.html). Battlefield 3 tessellates by projected edge size, not flatness (Widmark, GDC 2012).

### Recommendation: (a), fix before the final measurement

- **Diagnosis:** a missing feature, not a bug. The metric is spacing in pixels, so flat ground is drawn as densely as rough ground.
- **Change:** use a measured error that is bounded below by the spectrum. For each Node, δ = max(own, tail):
  - "own" is max |second difference| / 8 of its 65 × 65 lattice, computed free when the Surface Chunk is built.
  - "tail" bounds the octaves finer than the Node's spacing, Σ A_k · min(2, (s / λ_k)²), from the Recipe.
  - δ travels with the Tile. Selection, morph ends and priority read δ where they read `NodeError` today. Skirts keep the spacing-based depth.
  - The cheaper first step, a per-level table from the spectrum alone (no per-Node data), gets most of the gain on fBm terrain, which looks the same everywhere.
- **Contact bound:** the Scatter places on level-17 triangles (section 2), so keep the measured rule at 2 px within the Scatter's reach, or floor the level there. The model gives 130 Nodes against 226, with contact gaps under about 1.2 px.
- **Effort:** 2 to 3 session-days with a property test: the drawn grid is within δ of `Sample` at random points. The terrain goldens change.
- **Gain:** about half of today's terrain triangles, which are about 45% of the walk's triangles. Expect at least the 16 px experiment's 1.1 ms p50, without its loss on rough ground.
- **Stopgap if no time:** the probe shows this terrain's true deviation at 16 px is far below a pixel. Slice 23 may measure at 16 px if it records why (this file) and that the default stays 8 until the measured error lands.

## 2. Objects on terrain whose detail changes

### How the engine does it today

- [V] CPU Scatter places on the exact level-17 triangles. Level 17 is the coarsest with Nodes of at most 128 m, about 1.3 m quads on an Earth-sized body. It interpolates the Surface Chunk's double ground points with the renderer's diagonal (`SurfaceScatter.cs`, lines 32 and 111; [procedural-content.md](../design/procedural-content.md)). It does not sample the analytic height or the drawn level.
- [V] GPU Scatter (grass) rebuilds the same level-17 triangles from the chunk's points (`scatter.slang`, around line 400). No shader snaps an instance to the drawn surface, and the terrain never morphs towards objects.
- [V] [ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md) guarantees exact double ground points, shared vertices bit-identical between Nodes at any morph, and CPU consumers such as collision agreeing along edges. It promises nothing about a drawn level against the true height.
- [V] Slice 23 adds a constant sink per Scatter layer (`CpuScatterLayers.SetSink`, 8 cm for rocks) and stood the dawn's rock 10 cm into the ground, "as it floated over the downhill side of its spot".
- [calc] On this terrain, the drawn levels near the eye (17 to 20) differ from level 17 by at most 1 mm. Level 14, drawn from about 600 m, is off by 6.6 cm, about 0.1 px. So terrain LOD did not float the rock. Its footprint on a slope did: a 1 m-wide rock on a 15° slope gaps 0.5 · tan 15° ≈ 13 cm on its downhill side.

### How others do it

- [S] No Man's Sky places by LOD: coarse levels carry only large objects such as trees, and finer ones add bushes and grass (summary of McKendrick, GDC 2017: https://gdcvault.com/play/1024265).
- [V] Unreal grass floats on slopes when Landscape LOD Distribution is raised. https://forums.unrealengine.com/t/landscape-grass-output-foliage-floats-when-landscape-lod-distribution-is-increased/2728244. [S] Nanite landscape heights once differed from non-Nanite ones by about 10 cm, floating grass (UE-198318).
- [M] Shipped practice for structures: flatten or sculpt the terrain under them (Unreal Landscape splines and patches), sink foundations below grade, and hide the seam with decals or height blending (Runtime Virtual Textures). We did not verify these sources this session.

### Recommendation

- **M3 content, (b), soon after M3:** a slope-aware sink for rocks and shrubs, sink = constant + footprint radius × tan(slope), from the ground normal the Scatter already has. Optionally, rocks lean partway to the normal. About 0.5 session-day, in the Scatter layers. It does not change GPU cost.
- **Keep the invariant (a):** if section 1's measured error lands, keep the drawn surface within about 2 px of level 17 inside the Scatter's reach, as given there.
- **Buildings (c), M7 building Generators:** make the ground agree, rather than the objects guess.
  - A building places a Surface modifier, a flattened pad with a falloff, that the Surface's height function applies. Every level, the Scatter, collision (ADR 0025's exact points) and the Tile normals then see the same ground.
  - Foundations reach below grade by the measured δ at the building's draw distance.
  - A terrain-blend decal hides the seam.
  - Never snap a building to the drawn level in the vertex shader. The ground moves as the level changes, and collision would disagree.
