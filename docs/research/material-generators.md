# Material Generators research (CaelithasEngine) - 2026-12

Date: 2026-12-14. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: M3 texture and material **Generators**: the Texture graph op set, exact tiling, CPU against GPU execution, block compression of generated maps, resolution **Detail Levels** and mips, alpha cutout atlases, cost and API shape. Already settled, not repeated: sRGB and normal mips, BC7/BC5 encoder licences and cook flags ([texture-import.md](texture-import.md), [asset-import-toolchain.md](asset-import-toolchain.md)); determinism rules ([deterministic-maths.md](deterministic-maths.md)); the Asset Cache and streaming ([rendering-materials-and-streaming.md](rendering-materials-and-streaming.md), [asset-cache.md](asset-cache.md)). Design: [procedural.md](../design/procedural.md) "Texture graph" and "Materials and textures".

## 1. How shipped tools structure graphs

**Findings**
- [V] Substance Designer has about 28 atomic nodes. Every other library node is a graph of them. The list includes Blend, Blur, Curve, Directional blur, Directional warp, Distance, Emboss, FX-Map, Gradient map, Levels, Normal, Pixel processor, Sharpen, Transformation 2D, Warp. https://experienceleague.adobe.com/en/docs/substance-3d-designer/using/substance-graphs/nodes-reference-for-substance-graphs/atomic-nodes/atomic-nodes
- [V] Blur HQ and Slope Blur are library graphs, not atomic. Blur HQ is a better Gaussian, slower than the atomic Blur. https://helpx.adobe.com/substance-3d-designer/substance-compositing-graphs/nodes-reference-for-substance-compositing-graphs/node-library/filters/blurs.html
- [V] Houdini Copernicus runs on the GPU (OpenCL). It has Height to Normal (signed or offset output, a height scale) and Height to Ambient Occlusion (a sphere per pixel against its surroundings). https://www.sidefx.com/docs/houdini/nodes/cop/heighttonormal.html , https://www.sidefx.com/docs/houdini/nodes/cop/heighttoambientocclusion.html
- [V] Houdini's Cellular Noise is Worley noise with a Tile Size parameter. The noise repeats at that size, and when tiling is on, other parameters are rounded or clamped so it stays tileable. Grid or hex lattice; Euclidean, Manhattan or Chebyshev metric. https://www.sidefx.com/docs/houdini/nodes/cop/cellularnoise.html
- [V] Material Maker (MIT, Godot, copyright Suescun and contributors) is a node editor over Godot's GraphEdit. https://github.com/RodZill4/material-maker , licence https://raw.githubusercontent.com/RodZill4/material-maker/master/LICENSE.md
- [S] Its itch.io page says most nodes are GLSL snippets, and connected nodes are merged into one shader, not one pass per node (via search summary). https://rodzilla.itch.io/material-maker

**For us**
- [A] The common shape is a small atom set, with composites built from it. Our fixed list in procedural.md matches: it needs only Gradient map and Pixel-processor-like maths added as `Map` ops. FX-Map (scatter a pattern many times) is the one big atom we lack; leaves and pebbles need it, so add a `Splat` op: N stamps by hash, tiled wrap.

## 2. Minimal op set for bark, leaves, rock, moss, soil, grass

**Findings**
- [A] Each material in the list is a height field plus a colour ramp: bark (stretched ridged noise, warp), rock (Worley edges plus fBm, curvature for edge wear), soil (fBm plus pebble splats), moss (high-frequency fBm, mask from AO), grass and leaf (a base gradient, vein lines, noise tint). The ops below build all of them.
- [A] Ops over float tiles (1 or 3 channels): `Noise` (value, gradient, ridged, all periodic), `Worley` (F1, F2, F2-F1), `Gradient` (linear, radial), `Splat`, `Blend` (add, mul, min, max, lerp by mask), `Warp`, `Blur` (separable, box and Gaussian), `Levels` and `Curve`, `Map` (ramp to colour), `HeightToNormal`, `Curvature`, `HeightToAO`, `Channels`. Twelve ops.

**For us**
- [A] Output set per material: albedo (RGB), normal (RG, Z rebuilt, per [texture-import.md](texture-import.md) section 2), and one packed map for roughness, AO and metallic (R, G, B) plus height in a fourth map for POM. Four textures, not six.

## 3. Exact tiling

**Findings**
- [V] Wrap the integer lattice coordinates modulo the period before hashing or gradient lookup. The same holds for Worley: wrap the neighbour cell index. https://www.ronja-tutorials.com/2018/10/06/tiling-noise.html [S] (tutorial), and Houdini's Tile Size above.
- [S] Each fBm octave doubles the period, so every octave stays seamless only with whole-number lacunarity. Simplex does not wrap this way; noisetoy uses a 4D torus for it. https://github.com/verekia/noisetoy (via search summary)
- [A] The period must be an integer count of cells per tile, and `Warp`, `Blur`, `Curvature` and `HeightToAO` must read with wrap-around addressing. Then the whole graph is tileable, by construction.

**For us**
- [A] Counter-based hashes of `(seed, x mod P, y mod P)` give exact tiling with no seam blend. Reject simplex and non-integer lacunarity in the tiling ops. The tile edge test is cheap: pixel 0 and pixel N differ by one step of the same function.
- [A] The existing gradient noise in `Procedural.Noise` needs a `period` argument (an int pair) added to its 2D form. Cell count per octave is `period * 2^octave`.

## 4. CPU reference against GPU compute

**Findings**
- [V] .NET gives IEEE `+ - * /` and `Sqrt` the same value on every platform, but not `Math.Sin` and relatives; fused multiply-add is never implicit. [deterministic-maths.md](deterministic-maths.md) section 2. A GPU shader compiler may fuse and reorder, and Vulkan float rules vary by vendor [M], so GPU output cannot match CPU bits.

**For us**
- [A] CPU is authoritative. The golden hash and the cache key are of CPU float maps only. Editor preview and live Recipe tweaking run the same TextureGraph on the GPU, labelled "preview, not exact". A parity probe compares GPU against CPU with a tolerance (max absolute error 1/512 on a 256 tile), not a hash.
- [A] Shipped games use the CPU path, then compress and cache. That keeps replication and cache keys exact (ADR 0006).

## 5. Run-time block compression

**Findings**
- [V] Betsy: MIT, GLSL compute, BC1, BC3, BC4, BC5 and BC6H, ETC1/2, EAC. No BC7. Compute required, no CPU path, output not bit-exact with the originals. Third-party parts are public domain, zlib, MIT or BSD. https://github.com/darksylinc/betsy , https://raw.githubusercontent.com/darksylinc/betsy/master/LICENSE.md
- [V] Compressonator has `bc7_encode_kernel.hlsl`: AMD (2020-2024) and Microsoft MIT notices, `numthreads(64,1,1)`, 4 blocks per group, a run-time `g_quality`. It is mid-refactor: several backends commented out, one HLSL build takes about 38 s. No ms figures. https://raw.githubusercontent.com/GPUOpen-Tools/compressonator/master/cmp_core/shaders/bc7_encode_kernel.hlsl
- [S] shaderjp/BC7AnalyticalEncoder: D3D12 HLSL SM 6.6 port of Basis Universal bc7f, all eight modes, partly DirectXTex code (MIT). No timings. https://github.com/shaderjp/BC7AnalyticalEncoder
- [V] Ludicon Spark covers BC4, BC5, BC7 and ASTC on the GPU, but its shaders are under an EULA, and full source is for licensees only. https://ludicon.com/spark/ (via search summary [S])
- [V] bc7enc_rdo: bc7e (ISPC, all modes) has a determinism fix; `-u4 -ze` are the fast switches. https://github.com/richgel999/bc7enc_rdo . CPU numbers on 1k maps are in [asset-import-toolchain.md](asset-import-toolchain.md) section 3 (bc7enc_rdo `-u4`, about 250, 46.5 dB).

**For us**
- [A] No licensed GPU BC7 encoder is ready to drop in. Betsy's BC5 and BC4 are MIT and small enough to port to Slang. BC7 on the GPU needs a port of the Compressonator or bc7f kernels and a quality check, a spike.
- [A] v1 compresses on the Generation worker with our pinned bc7enc_rdo build, then stores BC output in the Asset Cache keyed by Recipe hash and encoder version. The BC bytes are not hashed. A cache hit skips generation and compression.

## 6. Detail Levels and mips

**Findings**
- [A] Maps at 1024, 512, 256 and 64 are one Recipe at four `Size` values. Because the graph works in tile coordinates (period in cells), a lower size is the same pattern, sampled coarser. It is not a separate mip: level k is not equal to mip k of level 0, since `Blur` radius and `HeightToNormal` scale are in tile units.

**For us**
- [A] Generate the highest requested level, then build lower mips by the rules in [texture-import.md](texture-import.md) sections 1 and 2. Generate 512 and below directly when the near level is never shown.

## 7. Leaf and bark cutouts

**Findings**
- [V] Castaño: coverage is `Sum(a_i > A_r)/N`. For each mip find by bisection a reference `a_r` giving the level-0 coverage, then scale alpha by `A_r/a_r`. NVTT has `alphaTestCoverage` and `scaleAlphaToCoverage`. http://the-witness.net/news/2010/09/computing-alpha-mipmaps/
- [M] Alpha to coverage needs MSAA. The renderer's target set is in [rendering.md](../design/rendering.md); check before relying on it.

**For us**
- [A] The leaf Generator draws the leaf shape as an SDF into alpha, so coverage is known by construction. Bake coverage-scaled alpha per mip in the same pass as the box mips. Store the scale per mip in the bundle so a GPU mip pass can reuse it.
- [A] Dilate colour into transparent texels (edge padding of a few texels per mip) so filtered fringes keep the leaf colour. Leaves are atlased as several leaf cells in one tile, with padding at least `2^mipCount` texels apart or colour bleeds at coarse mips.

## 8. Cost estimate, 1024 squared, CPU, exact maths

- [calc] One thread, scalar double, no SIMD: gradient fBm at 6 octaves about 60-100 ns per texel; Worley F1 with 9 cells about 40 ns; blur radius 8 about 20 ns per pass; `HeightToAO` at 16 directions and 8 steps about 130 taps, 200-300 ns.
- [calc] A rock set (2 fBm, 1 Worley, 1 warp with 2 noise reads, 2 blurs, curvature, AO, normal, ramp) is about 0.6 s of noise and filters plus 0.3 s of AO: roughly 1 s per 1024 set, 0.25 s at 512, 0.06 s at 256. Unmeasured; a Bench slice must replace this.
- [calc] Four BC encodes plus mips add about 0.3 to 1.5 s per set at bc7enc `-u4` ([asset-import-toolchain.md](asset-import-toolchain.md) section 3, 16 threads).
- [A] So a 1024 set is a background job of 1 to 3 s, never inline (procedural.md limit: about 0.5 ms inline). Show 256 until the 1024 lands.

## Choices this drives

- **TextureGraph** is an immutable C# value: `TextureGraph.Create(size, period)` returns a builder over the twelve ops of section 2, each a node record with an input list and parameters. `Write(ref RecipeWriter)` serialises nodes and parameters in topological order, so the graph is part of the Recipe hash. No reflection.
- **MaterialRecipe** (`IRecipe`): `Seed`, graph or a named template id plus parameters, `Size`, `Alpha` options. `MaterialGenerator : Generator<MaterialRecipe, MaterialBundle>`; bumping its `Version` marks output changes.
- **MaterialBundle**: four float tiles (albedo RGB, normal RG, packed R/G/B roughness/AO/metallic plus height), the tile `Size`, the alpha coverage scales, and a hash per map. The Asset Cache holds the BC output, not the bundle.
- **Tests**: one golden hash per map per template (bark, leaf, rock, moss, soil, grass) at 128 squared, on both OSes; one tiling property test (edge columns differ by one step, any period); one Castaño test (coverage of every mip within one texel of level 0).
- **Execution**: CPU is authoritative; the GPU graph is Editor preview only; the Preview tool shows the CPU hash beside it.
- **Compression**: v1 CPU bc7enc_rdo on the worker, cached. Spike a Slang BC5 (Betsy, MIT) and BC7 (Compressonator or bc7f, licence checked) encoder only if profiling shows the worker is too slow.
- **Design change**: [procedural.md](../design/procedural.md) "Materials and textures" says the GPU encoder is "to verify". Replace it with the plan above, add `Splat` and `Map` to "Texture graph", and move the GPU-graph open question to "Editor preview only, CPU authoritative".

## 9. Shipping the encoder, and the leaf atlas (slice 5)

Researched 2026-12-14 for M3 slice 5's "Research first".

**Findings: NativeAOT-linked or beside the game**
- [V] Linking a native library into a NativeAOT binary takes a `DirectPInvoke` item and a `NativeLibrary` item naming the `.lib` or `.a`. Its own dependencies each need a `NativeLibrary` item, and extra flags go in `LinkerArg`. A directly bound library must be present at start-up, or the binary does not start. https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/interop
- [V] On Windows, NativeAOT links the release UCRT dynamically (`/NODEFAULTLIB:libucrt.lib /DEFAULTLIB:ucrt.lib`) and the VC runtime statically. https://raw.githubusercontent.com/dotnet/runtime/main/src/coreclr/nativeaot/BuildIntegration/Microsoft.NETCore.Native.Windows.targets . A maintainer gives the reason: the UCRT ships in Windows and vcruntime does not. https://github.com/dotnet/runtime/discussions/96911
- [V] A static library built with another CRT than the AOT link warns LNK4098 (defaultlib conflict). https://github.com/chrisdill/raylib-cs/issues/258
- [V] On Linux, NativeAOT links `libstdc++compat.a`, not `-lstdc++`, unless `LinkStandardCPlusPlusLibrary` is set. https://raw.githubusercontent.com/dotnet/runtime/main/src/coreclr/nativeaot/BuildIntegration/Microsoft.NETCore.Native.Unix.targets
- [V] NuGet copies `runtimes/{rid}/native/` into the output on build and on publish for a RID. https://learn.microsoft.com/en-us/nuget/create-packages/native-files-in-net-packages . Static libraries in packages for NativeAOT consumers have no official guidance. https://github.com/dotnet/runtime/issues/77951

**For us**
- [A] Keep `caelithas_texenc` a shared library in `runtimes/<rid>/native/` of `CaelithasEngine.Procedural`, as meshoptimizer ships. A static build would differ in three ways. It would need `/MD` on Windows, not the `/MT` the reproducible build uses. It would make every game add libstdc++ to its Linux link. And JIT runs (tests, `dotnet run`, the Editor) would still need the shared build, so we would maintain two binaries per OS with no proof they agree. Revisit only if a single-file game becomes a goal.
- [A] Verify that the sample's NativeAOT publish places the library beside the executable, and that a missing library gives a clear error.

**Findings: the leaf atlas**
- [V] Castaño rescales alpha per mip so the share of texels above the reference `A_r` matches level 0. Bisection finds each mip's `a_r`, and alpha is scaled by `A_r / a_r`. The page does not cover atlases or padding. http://the-witness.net/news/2010/09/computing-alpha-mipmaps/
- [S] NVIDIA's atlas whitepaper (WP-01387-001, 2004; the PDF did not fetch, so this is from search summaries) makes two points. Texels of separate tiles never mix in the mips while the tiles are powers of two aligned to their size. Only the levels below the tile size mix. https://developer.download.nvidia.com/assets/tools/files/Texture_Atlas_Whitepaper.pdf
- [S] SpeedTree (docs returned 403; search summaries) guards atlases with a margin, streaks opaque colour into transparent texels, and boosts mip alpha for alpha to coverage.
- [A] Each texel of a 2 × 2 box mip `k` covers an aligned block of `2^k` texels, so no texel mixes cells while the cell is at least `2^k` wide. Bilinear sampling at mip `k` also reads one neighbour texel there, that is `2^k` level-0 texels. A gutter of `2^k` texels keeps mips 0 to `k` clean.

**For us**
- [A] A leaf material is an atlas of 2 × 2 cells, aligned to the cell size, one leaf per cell, so a 1024 map has four 512 cells. Each leaf lies inside its cell with a gutter of 1/64 of the cell on every side (8 texels at 512), which keeps mips 0 to 3 clean. Alpha is 0 in the gutter, and colour is dilated across it.
- [A] Coverage alpha goes in the albedo's A channel (BC7). Each mip is rescaled by Castaño with `A_r` = 0.5, the cut-off the shader uses. The full chain is built, and the renderer may clamp a leaf's sampled mip to 4.
