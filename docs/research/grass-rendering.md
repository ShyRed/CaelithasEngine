# Grass rendering research (M3 slice 19)

Date: 2026-12-15. Legend: [V] checked at the source this session (URL given); [S] secondary source or search summary (named); [M] memory or judgement, re-verify; [calc] our arithmetic; [V spike] measured by the slice 1b spike ([gpu-scatter.md](gpu-scatter.md)).

Scope: what the spike left open for GPU Scatter of grass **Clumps**: parity with the CPU twin, density and fade by distance, wind in the vertex shader, and cost at forest density. Clump design: [small-flora.md](small-flora.md). Wind Word: [flora-wind.md](flora-wind.md). Float parity: [gpu-noise.md](gpu-noise.md). CPU placement: [cpu-scatter.md](cpu-scatter.md).

Fetch record: the Ghost of Tsushima and Horizon slides are over the fetch limit, as before. Their numbers stay [S]. The Epic pages were read through search summaries.

## 1. GPU placement parity with a CPU twin

**Findings**
- [V] `shaderInt64` is an optional Vulkan feature, off unless enabled at device creation. The spec says nothing about its speed. https://docs.vulkan.org/spec/latest/chapters/features.html
- [S] Device share: 96 % of Windows and 95 % of Linux devices reported in the last year, 51 % of Android, through a table in a third-party issue citing gpuinfo (column labels guessed). An Intel UHD 600 report lacks it, an RTX 2070 has it. https://github.com/scarletnx/ScarletNX/issues/1709
- [V spike] Lavapipe (Mesa 26.2.4) and the RTX 5090 both ran `Seed.At` (SplitMix64) with `shaderInt64`: 0 mismatches over 1M to 2M candidates on the 5090 and in six lavapipe runs. Not measured: a real AMD, Intel or mid-range NVIDIA GPU.
- [S] NVIDIA has no native 64-bit integer multiply. Add, logic and compare take two 32-bit ops, a multiply about four IMADs. https://forums.developer.nvidia.com/t/estimate-64bit-integer-instruction-throughput/65643 (forum posts, not the CUDA guide).
- [V spike] Cost does not show: placing 4.4M candidates took 0.22 ms with SplitMix64 on the 5090, and pcg3d (32-bit only) only 23 % faster. Hash cost is small next to the height lookup and thinning.
- [A] A 64x64 to 128-bit product with 32-bit limbs: `a = a1:a0`, `b = b1:b0`. Take the four partial products `a0*b0`, `a0*b1`, `a1*b0`, `a1*b1`, each as lo and hi words (SPIR-V `OpUMulExtended`, GLSL `umulExtended`). Add the middle terms into word 1 and 2 with carry (`carry = sum < addend`). Compare the high 64 bits, then the low. About 4 multiplies and 10 adds. [M] for the instruction names in Slang; check the SPIR-V.
- [V] Float parity, `NoContraction`, `-fp-mode precise` and the lavapipe caveat: see [gpu-noise.md](gpu-noise.md) section 2 (https://github.com/gpu-bitexact/gpu-bitexact). A pass on lavapipe does not prove a pass on every GPU.
- [V] Append order: compaction by wave ballot plus one atomic per wave, "ordered output rarely worth it" (Frostbite, via gpu-scatter.md).

**For us** [A]: require `shaderInt64`; keep every placement step integer or fixed point, the 128-bit clearance compare in 32-bit limbs, and float steps to `+`, `-`, `*` under `NoContraction`; compare GPU and CPU as sets sorted by candidate key, since the append order is nondeterministic.

## 2. Density and fade by distance

**Findings**
- [S] Ghost of Tsushima (Wohllaib, GDC 2021): 15 vertices near, 7 far; larger tiles with the same count, so 3 of 4 blades are dropped per step; blades widen as they thin. One write-up gives `blades = lerp(32, 2, pow(d / (1.05 end), 0.75))` and `width *= 32 / blades`; tile size and distances are in no source I could read. Far terrain is tinted toward the grass tip colour. https://jairsantana.com/posts/grass/ , search summary of https://gdcvault.com/play/1027033/Advanced-Graphics-Summit-Procedural-Grass
- [S] Horizon (Sanders, GDC 2018): three grass LODs of 20 to 36, 10 to 18 and 10 to 18 triangles; animation scaled down with distance; vertices pushed toward the ground by a share of the object's height, which hides the pop (see small-flora.md).
- [S] Unreal landscape grass: density is instances per 10 m^2 (UI cap 1000), multiplied by the layer weight; each variety has a start and an end cull distance, and the start fade needs a `PerInstanceFadeAmount` node in the material; presets scale density through `grass.DensityScale`, and a type may opt out. Typical meadow values are 8,000 and 20,000 cm [S: a guide]. https://forums.unrealengine.com/t/landscape-grass-type-scalability/408949 , https://docs.unrealengine.com/5.1/en-US/API/Runtime/Landscape/ULandscapeGrassType/bEnableDensityScaling/
- [A] All three thin by distance and compensate the survivors' size. None uses a per-instance random threshold in the sources I read, but Ghost's "every fourth blade" is the same idea with a fixed pattern.

**For us** [A, with [calc]]
- **Density function.** `f(d) = min(1, r0 / d)` for `d <= end`, else 0: density halves as distance doubles. Instances in a disc to `end`: `rho (pi r0^2 + 2 pi r0 (end - r0))`, linear in `end`. With rho = 16 per m^2, r0 = 15 m, end = 100 m: 139,500 [calc]. That is near small-flora's 133,000 example.
- **Roll threshold.** Keep an instance while a per-instance hash `roll < f(d)`: stateless, and a far survivor is also a near one, so nothing flickers as the camera moves.
- **Compensate by widening.** Scale the clump's horizontal radius by `min(1 / sqrt(f), 2.5)` and not its height. Area coverage is kept (spacing grows by `1 / sqrt(f)`); Ghost's per-blade `1 / f` is for blades, not discs [calc]. Past the cap, grass thins visibly, so set `end` where `f` reaches the cap's inverse (0.16, d about 6.25 r0).
- **Fade without `discard`.** Over the last 15 % of `end`, drop height by `s = smoothstep(0.85, 1.0, d / end)`: `y = y_root + (y - y_root) * (1 - s)`, and also lower the root by `s * 0.15 m`. Blades sink into the terrain's depth, as Horizon does, and then the cull drops the instance. Opaque geometry keeps early depth. Match Level 3's base colour to the terrain colour so the last pixels do not pop.
- **Presets** (rho kept at 16 per m^2; `r0`, `end`, instances [calc]): Low 8 m, 50 m, 37,000; Medium 12 m, 75 m, 83,000; High 15 m, 100 m, 139,500; Ultra 20 m, 130 m, 241,000. A density scale (Unreal's `DensityScale`) multiplies `rho` and so the roll threshold, not the lattice.

## 3. Wind in the vertex shader

**Findings**
- [V] Crysis (Sousa, GPU Gems 3 ch. 16): main bend is `vNewPos.xy += vWind.xy * fBF` with `fBF = height * bendScale` (a commented-out `fBF = (fBF + 1)^2` is the smoothing), then `normalize(vNewPos) * fLength` keeps the distance to the centre. Detail bend sums four smoothed triangle waves; the object phase is `dot(worldPos, 1)`, the vertex phase `dot(vPos, detailPhase + branchPhase)`; vertex colour R is edge stiffness, G phase, B leaf stiffness, A AO. https://developer.nvidia.com/gpugems/gpugems3/part-iii-rendering/chapter-16-vegetation-procedural-animation-and-shading-crysis
- [S] Ghost: wind is 2D noise over time, shared with cloth and particles (small-flora.md section 1). A hobby write-up squares the height fraction (https://csarko.sh/research/grass-and-trail-realism).
- [V] Epic: wind offsets inflate bounds and so raise overdraw (https://dev.epicgames.com/documentation/en-us/unreal-engine/nanite-foliage). SimpleGrassWind in Unreal: [M], not read.

**For us** [A] (slice 17 builds wind; slice 19 leaves it out)
- Per instance phase from a position hash plus G, not Crysis's `dot(worldPos, 1)`, which changes when the origin shifts. `lever = R^2`; `disp = D * lever * strength * height * (0.6 gust + 0.4 osc)`, horizontal, `osc` slower for tall growth (A); B adds a small fast flutter at the tip.
- Keep the length with Crysis's `p = root + normalize(rel + disp) * length(rel)`. The cull sphere grows by the worst displacement, `strengthMax * height`; scale strength down with distance so far grass costs no extra radius.

## 4. Cost at forest density

**Findings**
- [S] A triangle touching one pixel of a 2x2 quad still shades four: 75 % waste; helper lanes cost 25 to 75 % on edge quads. https://www.gamedeveloper.com/programming/gpu-performance-for-game-artists , Fatahalian et al., "Reducing Shading on GPUs using Quad-Fragment Merging" https://graphics.stanford.edu/papers/fragmerging/shade_sig10.pdf . Humus: very thin triangles may also be rasterised slowly (comments page https://humus.name/index.php?ID=228&page=Comments).
- [S] Shipped scale: Ghost about 83,000 blades on screen at 2.5 ms, so about 1M triangles [calc: 15 or 7 vertices]; Day Hike 0.97M triangles of clutter; Horizon 10 to 36 triangles per whole clump (small-flora.md).
- [V spike] The 5090 drew 10.5M to 11.4M proxy triangles of the forest in 0.56 to 0.84 ms at 1080p, about 1.25 ns per impostor quad instance, with big triangles and no wind. Chunk and instance cull cost 0.02 ms. Grass placement cost 0.22 ms per 4.4M candidates, paid when chunks stream in, not per Frame.

**Estimate** [calc]
- Our example ring plan (small-flora section 4) has 20,100 / 30,200 / 60,300 / 22,600 instances for Levels 0 to 3. At 80, 48, 16 and 6 triangles: 1.61M + 1.45M + 0.96M + 0.14M = **4.2M triangles** for 133,000 Clumps. That is four times Ghost's or Day Hike's total.
- At the spike's rate (about 16M triangles per ms on the 5090: 11M in 0.7 ms) this is 0.26 ms. Thin triangles in 2x2 quads cost 2 to 4 times more per triangle than the spike's large ones, so budget **0.5 to 1.1 ms on the 5090** at 1080p. 1440p has 1.8 times the pixels; grass at distance is pixel-bound only in the near ring, so assume x1.3: **0.7 to 1.4 ms**.
- RTX 4060: the spike scaled draw by FP32 (6.9x). Triangle setup and raster scale less well (fewer raster engines [M]). Range **3 to 8 ms** at 1440p, against a 6 ms Scatter budget that already holds the forest. That fails with trees; grass alone passes only at the low end.

**For us** [A]: default the 4060 class to Medium (about 0.6 of High's triangles), cut triangles before instances, and measure a mid-range card before fixing the presets.

## Design and results (slice 19)

Built as above, with these changes ([procedural-content.md](../design/procedural-content.md#gpu-scatter), [gpu-culling.md](../design/gpu-culling.md)):

- **One layer list.** A GPU layer is a `ScatterLayer` with `Gpu` set, after every CPU layer, so `SurfaceScatter.PlaceMirror` is its CPU twin and `WriteGpuInput` packs the shader's input: the 3 × 3 Nodes' folds, heights and the CPU layers' windows. `shaderInt64` is required of every device, not a fallback: 96 % of desktop devices have it.
- **No stored roll.** The cull hashes the instance's position bits instead, so the 32 B record keeps its layout. The fade shrinks height only (no root drop) over the last 15 % of the density above the roll and of `end`.
- **Appends go straight into the instance pool**, one run of cells² slots per Node; per-variant counts come back after the Frames in flight, then the Node's Instance Group joins the draw and the run's tail is freed. Counts live in device memory and are copied back: atomics on host memory made placement ten times slower.
- **Culled in the foliage phase** by a fourth cull mode over the Scatter groups' slices, so grass never feeds a pyramid and wind (slice 17) needs no change there.
- **Parity:** on 19 Nodes around a face edge and a cube corner, the GPU's keys, priorities and variants equal the mirror's, sorted by key (RTX 5090; lavapipe in the nightly).
- **Measured** (RTX 5090, driver 617.14, Release, idle GPU; 25 Nodes, 0.25 m spacing, 513,000 Clumps placed; medians of 120 Frames; small passes vary up to 2× between runs): grass adds 0.41 to 0.47 ms to the `views` pass at 1080p and 0.41 to 0.67 ms at 1440p across Low to Ultra; looking away it adds nothing measurable. Placing 4 Nodes a Frame (about 120,000 candidates each) costs 0.08 to 0.23 ms median of the `cull` pass, p95 0.25 to 0.49: 0.17 to 0.48 ms per 1M candidates, 3 to 10 times the spike's 0.05, which had no clearance, masks over nine chunks or pool appends. Writing a Node's input takes 0.04 to 0.13 ms on the main thread. Scaled by the spike's 6.9× [calc], grass would cost 2.8 to 4.6 ms on an RTX 4060 at 1440p.
- **Open:** Ghost's and Horizon's distances, `shaderInt64` speed on AMD and Intel Arc, a mid-range GPU run, and CPU record and submit on the engine's path.
