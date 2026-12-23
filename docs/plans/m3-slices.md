# M3 slices: spikes

Status: 1a and 1b done · Slices 1a and 1b of the [M3 plan](m3-procedural-core.md). Other slices: 2 to 4 in [m3-slices-building-blocks.md](m3-slices-building-blocks.md), 5 and 6 in [m3-slices-materials.md](m3-slices-materials.md), 7 to 10 in [m3-slices-content.md](m3-slices-content.md), 11 to 17 in [m3-slices-rendering.md](m3-slices-rendering.md), and 18 to 23 in [m3-slices-forest.md](m3-slices-forest.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 1a. Spike: Octahedral Impostor quality versus cost

Done in `spikes/m3-impostors/` (branch `spike/m3-impostors`), with its research write-up [impostors.md](../research/impostors.md) and a result paragraph in [procedural.md](../design/procedural-content.md#detail-levels-and-impostors). This plan sets only the pass bars that later slices rely on:

- **Quality.** At the switch distance from Level 3, an Impostor of a broadleaf and of a tall conifer differs from the mesh by no more than the Level 2 to Level 3 switch does, measured as a pixel error over a turntable. Parallax between the three blended views stays under 1 px at the switch distance.
- **Cost.** Baking one tree's atlas takes at most 50 ms on the local GPU. Drawing 100,000 Impostors at 1440p costs at most 0.5 ms on the local GPU.
- **Answers:** hemi-octahedral 12 × 12 against a billboard cloud for tall conifers; the atlas size and channels; whether depth-based parallax is worth its cost.

**Result:** keep hemi-octahedral 12 × 12 views at 2048 px in two BC7 textures (sRGB albedo with coverage; object-space normal with depth; 10.67 MiB per species with mips; AO dropped until measured). The bake dilates empty texels and keeps leaf coverage in the mips (Castaño). The renderer blends the 3 nearest views, each with one parallax step from its depth, and writes no `gl_FragDepth` (it tripled the cost). Level 3 hands over at about 100 px of tree height at 1080p, with a 0.25 s dithered fade. Measured on the RTX 5090 (driver 617.14), with an 8 m broadleaf and an 18 m conifer as procedural meshes; Levels 2 and 3 were stand-ins that drop and enlarge leaf cards.

- **Quality: passes.** At 100 px the Impostor's median SSIM against Level 0 was 0.81 (broadleaf) and 0.94 (conifer), above the Level 2 stand-ins' 0.68 and 0.90. The Level 3 to Impostor swap (0.61, 0.73) was no larger than the Level 2 to 3 swap (0.62, 0.75). The Impostor stayed closer to Level 0 than Level 2 did up to 200 px.
- **Parallax: passes, and is worth its cost.** The three blended views lay 0.66 and 0.30 px apart (median; 95th percentile 0.79 and 0.56). Without parallax they were 0.95 and 0.93 px apart (95th percentile 1.18 and 2.33), and the 5th-percentile SSIM fell from 0.76 to 0.60 and from 0.91 to 0.78. One view scores as well when still but, when orbiting, snaps by 3.5 to 4 times the mesh's own frame-to-frame change.
- **Draw cost: passes.** 100k Impostors at 1440p took 0.305 to 0.310 ms over three runs, against 3.6 to 4.0 ms for Level 3 meshes.
- **Bake cost: half passes.** The GPU drew 144 views at 2x supersampling in 2.7 to 3.3 ms, but the spike's CPU resolve, dilation and mips took 0.3 to 0.6 s. Slice 18 moves them to compute and measures the 50 ms bar there.
- **Transition.** The 0.25 s fade's largest frame-to-frame step was a twelfth of an instant swap's.
- **Answers.** Hemi-octahedral 12 × 12 holds for the tall conifer: a 5th-percentile SSIM of 0.91 at 100 px, where even the mesh at 1 sample per pixel scores 0.76 against its supersampled reference. So no billboard cloud is needed; mesh Levels draw it above about 200 px. 2048 px is the knee: 1024 lost 0.07 SSIM and 4096 gained 0.01 at 100 px.
- **Lavapipe** (Mesa 26.2.4) ran the quick modes under validation with zero errors and agreed within 0.01 SSIM.
- **Not measured:** BC7 error on the normal and depth texture, AO, shadow proxies, wind, TAA and alpha to coverage, real Generator Levels, a billboard cloud, the compute bake, and AMD or Intel GPUs. Other sessions shared the GPU; at 1080p and 4K the draw times varied up to 2x between runs, while at 1440p they agreed within 2 %.

The spike code was never merged; it lives on branch `spike/m3-impostors`. Slice 18 builds the result.

### 1b. Spike: GPU Scatter of 1M+ instances

Done in `spikes/m3-scatter/` (branch `spike/m3-scatter`), with its research write-up [gpu-scatter.md](../research/gpu-scatter.md) and a result paragraph in [procedural.md](../design/procedural-content.md#scatter). Pass bars that later slices rely on:

- **Cost.** Placing 1,000,000 visual-only instances per Frame, or once per Surface Chunk and kept, then culling and drawing them, costs at most 1 ms GPU at 1440p on the local GPU, culling alone under 0.5 ms (the [rendering.md](../design/rendering.md#gpu-driven-pipeline) budget).
- **Parity.** The GPU places the same instances as a CPU mirror of the same integer hash: identical integer cells and priorities, positions within float rounding.
- **Answers:** place per Frame against once per Surface Chunk; how instance memory grows with density; what lavapipe can run.

Slice 19 builds the result.

**Result:** GPU Scatter fits the forest budget, and placement can match the CPU bit for bit. Placement per Surface Chunk in compute, with the engine's `Seed.At` in 64-bit integers (`shaderInt64`) and only `precise` float adds and multiplies, gave its C# twin's bits on the RTX 5090 and on lavapipe: 0 mismatches over 1M to 2M candidates per run, which beats the parity bar's "within float rounding". `pcg3d` placed 23 % faster on the GPU but ran 1.4 to 1.9x slower on the CPU. On the 5090, placement took 0.05 ms per 1M candidates; the chunk and instance cull into indirect draws per species and Detail Level, drawn by one `vkCmdDrawIndexedIndirectCount`, stayed under 0.03 ms at 10M, and record plus submit took 14 to 60 us at any count. At 1440p, 1M grass instances (4.4M candidates) cost 0.30 to 0.33 ms in all even when placed every Frame (place 0.22, cull 0.019, draw 0.06 to 0.09 ms), under the 1 ms bar, and the cull is far under 0.5 ms. Place once per Surface Chunk and keep the result anyway: per Frame it would cost about 1.5 ms on a mid-range card. Instance memory is 16 B per survivor (15 to 23 % of candidates), relative to the chunk under a hi/lo chunk offset (at most 2e-4 px); the spike sized buffers per candidate. Lavapipe (Mesa 26.2.4) runs everything with zero validation errors. Drawing dominates: the forest walk (0.82M instances, trees to 2.3 km, grass to 100 m) drew 11.3M proxy triangles in 0.78 ms at 1080p and 0.76 ms at 1440p, an estimated 5.5 ms on an RTX 4060 (4.7 ms with Hi-Z). Details: [gpu-scatter.md](../research/gpu-scatter.md#5-spike-results-run-2026-12-14). Not measured: a real mid-range, AMD or Intel GPU; mesh shaders; occlusion with a moving camera; shadows, leaf cards and wind. The spike code lives on branch `spike/m3-scatter`.
