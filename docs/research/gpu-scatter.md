# GPU Scatter research (M3 slice 1b)

Date: 2026-12-14. Legend: [V] checked at the source this session; [S] secondary source; [M] from memory or judgement, re-verify; [V spike] measured by the slice 1b spike.

Placing, culling and drawing Scatter on the GPU, for [procedural.md](../design/procedural-content.md#scatter) and [rendering.md](../design/rendering-scene.md#scatter-rendering). Spike code: branch `spike/m3-scatter` (never merged).

## 1. Shipped GPU placement

- **Horizon Zero Dawn** (GDC 2017): run-time GPU placement around the player from an artist rule graph [V] https://www.guerrilla-games.com/read/gpu-based-procedural-placement-in-horizon-zero-dawn . Per-tile compute, nothing stored, deterministic [S] https://github.com/lobinuxsoft/kooch/issues/1650 . The slides were too large to fetch: no counts or timings verified.
- **Far Cry 5** (GDC 2018): offline; Houdini rebuilds the world nightly in 64 x 64 m sectors and the engine loads baked buffers [S] https://christianjmills.com/posts/procedural-tools-far-cry-5-notes/ .
- **Ghost of Tsushima** (GDC 2021): per-tile compute lays out grass blades and culls by frustum and distance; instanced indexed draws without vertex streams; blades of 15 vertices near and 7 far; far tiles twice as big with the same count [S] https://jairsantana.com/posts/grass/ ; abstract only [V] https://gdcvault.com/play/1027033/Advanced-Graphics-Summit-Procedural-Grass .
- **UE5 PCG on the GPU**: beta; GPU-spawned instances live only in GPU memory, without baked lighting, HLOD, collision or ray tracing; no determinism guarantee or benchmarks [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/using-pcg-with-gpu-processing-in-unreal-engine . UE 5.7 adds experimental Nanite Foliage [S] https://videocardz.com/newz/unreal-engine-5-7-rolls-out-with-new-pcg-nanite-foliage-and-metahuman-tools .

## 2. GPU-driven culling and compaction

- **Assassin's Creed Unity** (Haar and Aaltonen, SIGGRAPH 2015): instance cull, cluster expansion and cull, index compaction; two-phase occlusion against last Frame's depth pyramid, then a retest of the culled set. Xbox One, 1080p, 250,000 objects: object cull 0.28 + 0.26 ms, cluster cull 0.09 + 0.04 ms, pyramid 0.06 ms, draw 1.60 ms; CPU 0.2 ms [V] https://advances.realtimerendering.com/s2015/aaltonenhaar_siggraph2015_combined_final_footer_220dpi.pdf .
- **Frostbite** (Wihlidal, GDC 2016): compaction by wave ballot plus one atomic per wave; ordered output rarely worth it; empty indirect draws cost command-processor time, up to 1.5 ms per Frame [V] https://archive.org/stream/GDC2016Wihlidal/GDC2016-Wihlidal_djvu.txt .
- **Kapoulkine**: `vkCmdDrawIndirectCount` with `gl_DrawID`, draws bucketed by pipeline [V] https://zeux.io/2020/02/27/writing-an-efficient-vulkan-renderer/ .

## 3. Vulkan

- `vkCmdDrawIndexedIndirectCount`: core 1.2, feature `drawIndirectCount`; offsets and stride multiples of 4, stride at least 20 B (`VkDrawIndexedIndirectCommand`, five 32-bit fields); `firstInstance` must be 0 without `drawIndirectFirstInstance` [V] https://docs.vulkan.org/refpages/latest/refpages/source/vkCmdDrawIndexedIndirectCount.html , https://docs.vulkan.org/refpages/latest/refpages/source/VkDrawIndexedIndirectCommand.html . `gl_DrawID` needs `shaderDrawParameters` [V spike: validation].
- **Mesh shaders**: NVIDIA suggests at most 64 vertices and 126 primitives per meshlet and says task shaders can replace instancing for small meshes, without a benchmark [V] https://developer.nvidia.com/blog/introduction-turing-mesh-shaders . AMD: at least 32 mesh groups per amplification group; its grass sample draws patches of 32 blades [V] https://gpuopen.com/learn/mesh_shaders/mesh_shaders-optimization_and_best_practices/ , https://gpuopen.com/learn/mesh_shaders/mesh_shaders-procedural_grass_rendering/ .
- **GPUs** (spec aggregators) [S]: RTX 3060 360 GB/s, 12.7 TFLOPS; RTX 4060 272 GB/s, 15.1 TFLOPS; RTX 5090 1,792 GB/s, 104.8 TFLOPS https://gpupoet.com/gpu/learn/card/nvidia-geforce-rtx-3060 , https://www.gpu-monkey.com/en/gpu-nvidia_geforce_rtx_4060 , https://www.runpod.io/articles/guides/nvidia-rtx-5090 . L2: 96, 24 and 3 MB [M].

## 4. Spike plan: `spikes/m3-scatter` (slice 1b)

Offscreen Vulkan 1.3 on BRUTAL's bindings, as M2 slice 1a. Ground: the engine's `TerrainSurface` (Earth radius) in Surface Chunks at Node level 17 (76 m). Proxy meshes carry procedural.md's tree budgets (20,000 / 6,000 / 1,500 triangles, then a 4-triangle impostor quad); no alpha test, wind, shadows or terrain draw.

- **Placement** per chunk in compute, with a CPU twin: one candidate per point of a face-wide integer lattice; jitter, priority and attributes from the engine's `Seed.At` (SplitMix64, `shaderInt64`), or pcg3d as a variant; Matern II thinning against recomputed neighbours; height on the terrain mesh's own triangles. Float steps are adds and multiplies marked `precise`. Layers: forest (2 m lattice, 3 m radius; tree, rock) and ground (0.25 m; grass).
- **Instances**: 32 B hi/lo floats, 16 B chunk-relative floats or 8 B 16-bit quantised. A CPU sweep checks each against a double oracle with M2's bars.
- **Cull**: chunk frustum cull into 1,024-instance slices; per-instance frustum and distance cull picks the Detail Level and appends to one bucket per species and level; one `vkCmdDrawIndexedIndirectCount`. Variants: no chunk cull, per-thread atomics, Hi-Z from the previous Frame (static camera; no second phase).
- **Measured**: GPU timestamps at 1M, 4M and 10M candidates per layer, 1080p, medians of 200 Frames; CPU record and submit, against one draw per visible chunk and bucket; memory.
- **Mid-range estimate**: scale each pass by the 5090's ratio to the card in what bounds it: bandwidth for cull and Hi-Z (4060 6.6x, 3060 5.0x), FP32 for placement and draw (6.9x, 8.3x). Not scaled: L2 size, raster and triangle-setup rates.
- **Pass**: CPU and GPU placement bit-identical; 16 B within 0.01 px and 0.05 px jitter at 1 m; the forest walk at most 8 ms on the mid-range estimate and its cull at most 1 ms; record and submit under 0.1 ms at any count; no validation errors here or on lavapipe.

## 5. Spike results (run 2026-12-14)

RTX 5090, driver 617.14, Windows, 1920 x 1080. A game and other sessions shared the GPU (about 22 % load). Two runs and two view directions agreed within 2 %; passes under 0.1 ms varied up to 1.5x between runs [V spike].

| Layer, candidates | Survivors | Place | Cull (chunk + instance) | Draw | Visible triangles |
| --- | --- | --- | --- | --- | --- |
| forest 1M / 4M / 10M | 0.15M / 0.58M / 1.46M | 0.06 / 0.21 / 0.51 ms | 0.017 / 0.021 / 0.030 ms | 0.56 / 0.65 / 0.84 ms | 10.5M / 10.8M / 11.4M |
| ground 1M / 4M / 10M | 0.23M / 0.93M / 2.30M | 0.06 / 0.20 / 0.49 ms | 0.019 / 0.019 / 0.020 ms | 0.06 to 0.09 ms | 0.48M |
| forest walk (4M + 1M) | 0.82M | 0.26 ms | 0.025 ms | 0.74 to 0.78 ms | 11.3M |
| same with Hi-Z | 0.82M | 0.26 ms | 0.025 ms | 0.50 to 0.55 ms + 0.116 build | 9.6M |

- **1440p** (for the plan's bar): 1.01M grass instances from 4.4M candidates cost place 0.22, cull 0.019 and draw 0.06 to 0.09 ms, so 0.30 to 0.33 ms even when placed every Frame. The forest walk drew in 0.76 ms, or 0.55 ms with Hi-Z plus a 0.166 ms build.
- **Parity**: CPU and GPU placement matched word for word, 0 mismatches over 1M to 2M candidates per run, for both hashes. Lavapipe (Mesa 26.2.4, llvmpipe on LLVM 22.1.2, subgroup size 8, GitHub `ubuntu-latest`) has every feature used; it matched too (0 mismatches over 200,000 to 293,000 candidates in each of six runs), with zero validation errors there and on the 5090, and its precision sweep equalled Windows' digit for digit.
- **Hashes**: pcg3d placed 23 % faster on the GPU but ran 1.4 to 1.9x slower on the CPU. One thread placed a 1,444-candidate forest chunk in 0.09 ms with `Seed.At` (0.13 to 0.17 ms with pcg3d) and a 92,000-candidate grass chunk in 9.8 ms (14 ms).
- **Precision**: a 16 B float offset under a one-float chunk offset erred 0.005 px with 0.009 px jitter 54 m from its origin at 1 m, and 0.057 px at 512 m (M2's figure). With the chunk origin as a hi/lo pair, as [views-and-depth.md](../design/views-and-depth.md#camera-relative-rendering) plans, it stayed at or under 2e-4 px even at 512 m, the same as 32 B per-instance hi/lo. 8 B quantised offsets move a point up to 0.58 mm, and 7-bit yaw changed 274,000 pixels of the image.
- **Layouts and append**: 32, 16 and 8 B culled in the same time, since the buffers fit the 5090's L2. Wave-aggregated append beat per-thread atomics only at 10M (0.021 against 0.027 ms). Chunk cull saved 0.004 ms at 10M looking along the ground.
- **Draw** dominates. The 1,500-triangle level (120 to 400 m, 28 px tall at 400 m) held 56 % of the triangles. Each impostor quad instance cost about 1.25 ns: from 4M to 10M the forest gained 147,000 of them and 0.18 ms of draw. Hi-Z from the previous Frame cut impostors 20-fold (107,000 to 5,400) with a pixel-identical image, but its unoptimised build (depth copy and 11 dispatches) cost 0.116 ms.
- **CPU**: record 14 to 60 us and submit 10 to 22 us, flat from 1M to 10M; p95 up to 74 and 42 us. Medians pass the 0.1 ms bar; with Hi-Z's extra dispatches a p95 record plus submit reached 0.12 ms on the shared machine. One draw per chunk and bucket instead cost 32 to 46 us per 1,000 draws to record.
- **Memory**: survivors were 15 to 23 % of candidates, but the spike sized buffers per candidate (153 MiB at 10M in 16 B); compacted, 1.46M survivors take 22 MiB. Surface Chunk heights (16 KiB each, 112 MiB at 10M forest) are needed only while placing.
- **Mid-range estimate** for the forest walk: 4060 about 5.5 ms (4.7 ms with Hi-Z), 3060 about 6.6 ms (5.3 ms), cull 0.13 to 0.17 ms: passes. A 6 ms Scatter budget on a 4060 holds about 12M proxy triangles plus 150,000 small instances [M, from the rates above]. Shadows, alpha-tested leaf cards and wind are not counted and would multiply the draw.
- **Not measured**: a real mid-range, AMD or Intel GPU; 4K; mesh shaders; two-phase occlusion with a moving camera; terrain as an occluder; shadows, leaf cards and wind; placing while walking (chunks streaming in); Scatter across cube-face edges; density and slope masks; the chunk hi/lo offset on the GPU (the GPU ran the one-float offset; the sweep covered hi/lo).
