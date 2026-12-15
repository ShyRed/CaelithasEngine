# Impostor baking research (M3 slice 18)

Date: 2026-12-15. Legend: [V] checked at the source this session; [S] secondary source or small project; [M] from memory, re-verify; [calc] our arithmetic; [meas] from [impostors.md](impostors.md) section 6.

Answers the spike's "Not measured" list. Format, layout and counts are settled there.

## 1. Baking without stalling a Frame

- Every shipped tool found bakes in the editor: Epic's ImpostorBaker, [Godot Octahedral Impostors](https://github.com/wojtekpil/Godot-Octahedral-Impostors) (MIT, editor button or batch tool) and [Amplify Impostors](https://wiki.amplify.pt/index.php?title=Unity_Products:Amplify_Impostors/Manual) (runtime baking only "planned"). [V] None publishes a per-view cost. Epic advises a capture at least 2x each final view. [V] [Epic](https://dev.epicgames.com/documentation/en-us/unreal-engine/impostor-baker-plugin-in-unreal-engine)
- Run-time bakes exist only in small projects. One WebGL renderer renders 4 cells per Frame and the atlas fills over a few Frames. [S] [streaming-gltf](https://github.com/lanmower/streaming-gltf). A Rust engine renders all views of a 12x12 grid in one start-up bake (about 4 ms CPU, no GPU figure). [V] [kansei PR 52](https://github.com/Siroko/kansei/pull/52)
- Spike: 144 views at 2x took 2.7 to 3.3 ms on an RTX 5090 (about 20 us a view, 3.8k to 5.2k triangles). [meas] Cost scales with triangles and GPU, so budget a Frame in time, not views.
- Readback: a 2048 pair is 42.7 MiB as RGBA8 with mips, about 3 to 4 ms at 13 GB/s. [calc] Staying on the GPU needs a GPU BC7 encoder (section 3).

## 2. Post-processing the atlas

- Resolve: a 2x2 box, alpha-weighted so empty texels do not darken colour (kansei does the same [S]); normals renormalise, depth averages covered texels only. [M]
- Dilation: fill empty texels from the nearest covered one. Jump flooding (Rong and Tan) approximates Voronoi and distance transforms in a few passes over the image instead of a pass per pixel of radius; it is approximate. [V] [JFA page](https://www.comp.nus.edu.sg/~tants/jfa.html), i3D 2006 pp. 109 to 116. A border of 8 to 16 px takes about 4 to 5 passes against 8 to 16 ring-growth passes. [M] Clamp every JFA read to its own cell so seeds never cross cells.
- Border: Amplify's Pixel Padding grows each shot's edge pixels so mipmapping does not bleed, 32 px in its example. [V] FireAlt keeps each view in its own array slice, with an 8 px border by default. [V] [FireAlt](https://github.com/Fire-Aalt/com.firealt.impostors) A 170 px cell with a 2^k px border stays clean to mip k. [calc]
- Mips: build a chain per cell (alpha-weighted, border-aware), never from the whole atlas, so cell n never mixes with cell n+1; stop at about 8 px per cell . [S] [XoDot](https://github.com/CryDot42/XoDot/pull/15) limits cells to 8 px.
- Coverage: Castaño bisects a threshold per mip so the share of texels passing the alpha test matches level 0, then scales alpha by the old cut-off over that value. It also serves alpha to coverage. [V] [the-witness](https://www.the-witness.net/news/2010/09/computing-alpha-mipmaps/) The spike found it gains 0.03 SSIM at 50 px and nothing from 100 px.
- Compute: resolve, JFA and per-cell mips are image-to-image passes with no scatter, so they suit compute. Castaño's bisection needs a per-cell histogram per level. [M] A pass reads about 32 MB (4 Mpx, 8 B), 0.05 ms at 600 GB/s [calc]; the CPU took 0.3 to 0.6 s. [meas]

## 3. BC7 at run time

| Encoder | Licence | Fit |
| --- | --- | --- |
| bc7enc_rdo scalar `-u4` | MIT or Unlicense | Pinned in `caelithas_texenc`; 1k colour 250 ms, 46.5 dB; normal (RG) 33 dB [meas, [asset-import-toolchain.md](asset-import-toolchain.md)] |
| bc7e (ISPC) | Apache-2.0 | SIMD, one thread; 2 to 3x faster than ISPC TC, no figures. [V] [bc7e](https://github.com/BinomialLLC/bc7e) |
| ISPC Texture Compressor | MIT, archived by Intel | Kodak, one thread, Apple M5 Max: `ultra_fast` 42.4 dB, `fast` 45.3 dB, `slow` 45.6 dB; 4096^2: `fast` 1.42 s, `basic` 3.04 s [S] [PR 51](https://github.com/Traverse-Research/intel-tex-rs-2/pull/51); [V] [repo](https://github.com/GameTechDev/ISPCTextureCompressor) |
| DirectXTex GPU BC7 | MIT | D3D11 DirectCompute only; no D3D12, Linux or WSL. [V] [wiki](https://github.com/microsoft/DirectXTex/wiki/Compress). Unusable on Vulkan |
| Compressonator | MIT notices on the kernel | HLSL kernel mid-refactor, no ms figures [V, [material-generators.md](material-generators.md)] |
| Betsy | MIT | No BC7 (BC1 to BC6H, ETC, EAC). [V] [repo](https://github.com/darksylinc/betsy) |

- No licence-clean GPU BC7 encoder for Vulkan exists; one would be a port. No GPU timings are published for any. Not verified.
- CPU on a worker: the atlas pair is 2 x 5.6 Mpx with mips. At the material estimate of 0.3 s a Mpx (16 threads), that is 1.7 s a texture and 3.4 s for both, over the 1 to 3 s hope. [calc] A single thread of ISPC `fast` at about 12 Mpx/s needs about 0.5 s a texture, 1 s for both, if the Apple figure transfers to x64 AVX2. [calc, unmeasured] So 1 to 3 s is realistic only with an SIMD encoder or several threads, on a low-priority pool.
- Normal and depth: BC7's weak spot is a correlated 3-channel normal (33 dB measured on RG against 46 dB for colour). FireAlt stores octahedral normal, AO and smoothness in one linear BC7 array and depth in a separate half-resolution BC4 array. [V] kansei keeps depth in the normal atlas alpha, as RGBA8 only. [V] Whether depth in BC7 alpha survives parallax is untested: BC7 modes 4 and 5 code alpha separately [M], and DirectXTex has an `alphaWeight` [V]. Measure ghosting after BC7.

## 4. Frame blending and parallax

- Brucks blends the three nearest frames, each with its own projection and one shared parallax offset. [S] [yummers.dev](https://yummers.dev/hemi-octahedral-impostors.html) Epic offers none, single or iterative parallax, the latter picking the best ray result per pixel across frames. [V] Epic
- One step against two, measured on a tree card: IoU 0.944 against 0.954, for 3 more reads on 9. [S] [octahedralimpostors](https://github.com/grapefruitlips/octahedralimpostors). It weights colour by coverage so transparent edges do not darken the blend. [S] Matches the spike: one step is enough.
- Border sampling: clamp the sampled UV into the cell's interior (half a texel in from its edge) after the parallax shift; the border from section 2 covers the filter footprint. Pass gradients from the unshifted card UV to `SampleGrad`, so the clamp never breaks derivatives. [M]
- Mips across frames: no engine documents it. Amplify and Godot give no rules. [V] Pick one mip from the card UV derivatives for all three frames. [M]

## 5. Lighting with PBR

- Epic stores BaseColor and Normal, with Specular, Roughness, Metallic and Depth as packed masks, baked through the GBuffer. [V] Godot: albedo, depth, normal, optional ORM. [V]
- Object-space normals must be rotated by the instance's rotation per instance (ours, from spike practice). [M]
- Constants against stored: one source stores reflectance as a BC7 array "or one constant if every texel matches". [V] FireAlt. Roughness and metallic barely vary within a tree. [M]
- Specular aliasing: mips shorten a normal; derive roughness variance from its length, Toksvig-style, before renormalising ([texture-import.md](texture-import.md), [M]).
- Self-shadow: FireAlt fades to a baked self-shadow volume near the shadow distance. [V] Spike: unlit gained 0.015 SSIM.

## 6. Cross-fade from the last mesh level

- The existing Fade Band draws both levels in the band with an R2 dither, the impostor on the inverted threshold ([gpu-culling.md](../design/gpu-culling.md)). FireAlt keeps cross-fading impostors in the opaque pass; a pair casts shadows from one representation. [V] FireAlt
- Depth: writing surface depth cost 3x (0.94 against 0.31 ms) [meas]; in kansei it made impostors slower than meshes (12.3 against 9.9 ms). [V]
- Conservative depth: `depth_less` / `depth_greater` promise the shader only moves depth one way, so the early test may run first; a violation gives an undefined test result. [V] [ARB_conservative_depth](https://registry.khronos.org/OpenGL/extensions/ARB/ARB_conservative_depth.txt) With reversed-Z a surface behind the card has a smaller value, so the card at the sphere's front plus `depth_less` is the safe pairing (SPIR-V `DepthLess` and Slang's syntax: [M]). FireAlt says its Vulkan path keeps early-Z with per-pixel depth. [V] The early test uses the front plane, so it culls only fully hidden cards.
- Alpha to coverage under MSAA: use it on the impostor's coverage with Castaño's threshold near 1 [V] (unmeasured). TAA smears pixel depth offset. [V] [Brucks, 80.lv](https://80.lv/articles/impostor-baker-for-ue4)

## 7. Cost at forest density, far proxies

- Spike: 100k at 1440p cost 0.31 ms, so 1M is about 3 ms if linear. [calc] No published 100k to 1M figures found. [V] kansei: 8.2 against 14.1 ms for a scene, Apple GPU.
- Tiny cards: quads shade 2x2 blocks, so waste grows as the card shrinks. [M]
- HLOD: Epic's World Partition HLOD has Instancing (impostor instances, "ideal" for foliage), Merged Mesh and Simplified Mesh layers; guidance says a heavy proxy can cost more than what it replaces, and non-Nanite foliage in approximated HLODs gives shadow artifacts. [S] [Epic](https://dev.epicgames.com/documentation/en-us/unreal-engine/world-partition---hierarchical-level-of-detail-in-unreal-engine) (contents list only; details from search summaries). Fortnite's impostor HLODs halved a standard HLOD's 13k triangles, at about 6.8 MB a tree. [S] [Unity forum](https://discussions.unity.com/t/hlod-streaming-octahedral-impostors-using-megacity-subscenes/742223)
- Horizon and Ghost of Tsushima: neither deck describes a far-tree proxy; Tsushima's covers grass, far tiles spaced twice as wide. [S] [Sanders 2018](https://media.gdcvault.com/gdc2018/presentations/gilbert_sanders_between_tech_and.pdf), [Wohllaib 2021](https://archive.thedatadungeon.com/ghost_of_tsushima_2020/documents/gdc_2021/gdc_2021_procedural_grass_in_got.pdf)
- A per-chunk proxy pays only once instance count, not pixels, is the bottleneck (cull and vertex cost above about 1 ms) and the forest is seen as colour, not shape. [M]

## 8. Recommendations for slice 18

1. **Bake schedule:** record views on the graphics queue, a time budget (about 0.5 ms) a Frame, at least 1 view; 144 views then finish in a few Frames on a mid GPU. Draw the Level 3 mesh until the Impostor is ready (no pop: it is the fallback).
2. **Post-process:** compute on the same queue after the last view: alpha-weighted resolve, per-cell JFA clamped to the cell, per-cell mips with Castaño.
3. **BC7:** not in the first slice's draw path. Bake RGBA8, draw it, then read back, encode on a low-priority worker with an SIMD encoder (or bc7enc_rdo on several threads), swap the BC7 in, and key it in the Asset Cache by Recipe hash. RGBA8 is 42.7 MiB with mips against the 12 MiB bar.
4. **Blend and parallax:** 3 frames, one step, coverage-weighted; UV clamped into the cell, `SampleGrad` with unshifted gradients, one mip for all three frames, floor at about 8 px a cell.
5. **PBR inputs:** albedo plus coverage, object-space normal plus depth; constant roughness and metallic per species from the Recipe; per-instance normal rotation; Toksvig roughness from the mip. AO as a later third texture.
6. **Fade depth:** card at the sphere's front, `depth_less` under reversed-Z, no per-pixel `gl_FragDepth` otherwise. (`gl_FragDepth` cost 3x.)
7. **Far proxies:** none in M3; revisit in M4 if the cull and vertex cost of 1M cards passes about 1 ms.
8. **Spikes to add:** depth through BC7, `depth_less` early-Z on AMD and Intel, GPU bake time on a mid GPU.

## Not loaded or not checked

- Brucks' shaderbits.com article (no text); Epic's HLOD page (contents only); the Unity thread, XoDot, streaming-gltf (summaries).
- No source found for SpeedTree or ProcThreeTree run-time baking, per-view raster cost, GPU BC7 timing or async-compute baking.
