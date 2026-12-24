# How others fit dense vegetation on small GPUs

Date: 2026-12-24. Question: how do shipped games and engines reach 30 fps with dense vegetation on GPUs like an AMD integrated one, and what do the vendors advise? Background for our own levers for Low, [nature-igpu-levers.md](nature-igpu-levers.md) ([#205](https://github.com/ShyRed/CaelithasEngine/issues/205)).

Tags as in [visual-foundation.md](visual-foundation.md): [V] read at the source, [S] a secondary source or search summary.

## Games and engines

| Who | What they did | Tag |
| --- | --- | --- |
| The Witcher 3 on Switch, 30 fps | Began at 10 fps. The grass algorithm and the tree LODs were reworked. Shadows mix a static map, a terrain lightmap and a dynamic map ([Saber, reported](https://nintendoeverything.com/saber-interactive-on-how-it-got-the-witcher-3-running-on-switch/)). It has fewer cascades than on PS4 and Xbox One ([CD Projekt Red](https://www.videogameschronicle.com/features/interviews/the-secrets-of-witcher-3s-lavish-switch-port/)) | [V] |
| The same port | Vegetation was about half of an outdoor Frame ([GamesBeat](https://gamesbeat.com/witcher-3-switch/), read only as a search summary) | [S] |
| Horizon Zero Dawn | Trees step from about 10,000 triangles to 2,600, 1,200, 200 and a 12-triangle billboard; separate cheap casters ([visual-foundation-look.md](visual-foundation-look.md#horizon-zero-dawn-and-forbidden-west-vegetation)) | [V] there |
| Far Cry 5's terrain | Nodes split into 8 × 8 patches of a 16 × 16 vertex grid, each patch culled on the GPU (frustum, occlusion, back faces); 1.5 to 2 ms in all, platform not stated ([notes on the talk](https://wolfand11.github.io/blogs/graphics/TerrainRenderingInFarCry5.html)) | [S] |
| Frostbite's compute culling | 78% of 443,000 triangles could be culled. Doing so took PS4 from 4.56 to 3.80 ms, and a tessellated scene from 12.8 to 8.1 ([Wihlidal, GDC 2016](https://slideshare.net/gwihlidal/optimizing-the-graphics-pipeline-with-compute-gdc-2016)) | [V] |
| Unreal's Low | One cascade at 512², no scalable foliage or grass, no ambient occlusion ([Epic](https://dev.epicgames.com/documentation/en-us/unreal-engine/scalability-reference-for-unreal-engine)) | [V] |
| Unity's terrain | Knobs for grid error, billboard start, a cap on mesh trees, and detail distance and density ([Unity](https://docs.unity.com/en-us/engine/current/manual/creating-environments/script-terrain/terrain-other-settings)) | [V] |

## What the vendor guides say

- **Triangle size:** Google asks for over 10 pixels a triangle ([Android](https://developer.android.google.cn/games/optimize/geometry)) [V]. A 2014 test on older desktop GPUs advises about 8 × 8 pixels ([G-Truc](https://www.g-truc.net/post-0662.html)) [V]. Intel: with many primitives per pixel, vertex threads "add very little value to the final render target" ([Xe-LP guide](https://www.intel.com/content/www/us/en/developer/articles/guide/lp-api-developer-optimization-guide.html)) [V].
- **Pre-pass:** Arm advises against one, as it repeats the vertex work ([guide](https://documentation-service.arm.com/static/67a62b17091bfc3e0a947695)) [S]; its reasons are partly specific to its tile-based GPUs. AMD's RDNA guide supports a pre-pass with an equal test, and a separate position stream for depth passes ([GPUOpen](https://gpuopen.com/learn/rdna-performance-guide/)) [V].
- **Vertex reuse:** it happens inside batches. On an old AMD GPU a batch is 384 indices ([Kerbl 2018, summarised](https://erkaman.github.io/posts/kerbl2018_tldr.html)) [V], modelled as about 15 recent vertices [S]. An ideal grid order shades 0.5 vertices a triangle ([meshoptimizer](https://github.com/zeux/meshoptimizer)) [V].
- **Registers:** the fewer a shader takes, the more waves a GPU keeps in flight. Only work that waits, as on texture reads, may gain, and work bound by memory can lose ([GPUOpen](https://gpuopen.com/learn/occupancy-explained/)) [V].
- **FP16:** AMD's author saw roughly 10% on Vega and warns about TAA's coordinates ([GPUOpen](https://gpuopen.com/learn/first-steps-implementing-fp16/)) [V].

## What follows

**Confirmed:** the Switch port cut vegetation and cascades, and Unreal's Low cuts both and ambient occlusion. **Inferred:** that the same suits us. No published per-pass timing was found for a GPU of two compute units, or for a Switch forest.

**Missing:** the Horizon and Hogwarts Legacy decks were too large to fetch, and the Witcher 3 port's talk needs a login, so their finer numbers are missing.
