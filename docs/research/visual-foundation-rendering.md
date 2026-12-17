# Visual foundation: temporal AA, lighting and the frame's structure

Date: 2026-12-17. Part of [visual-foundation.md](visual-foundation.md). Question 2's rendering gaps: temporal anti-aliasing and upscaling, lighting and sky, and whether the architecture can carry dense foliage at budget.

Tags: [V] read at the source or in the repository this session, [S] a secondary source (named), [M] memory, [calc] our arithmetic, [A] analysis. Classes: **(F)** foundation, fix before M4; **(P)** polish in a named later phase; **(R)** a roadmap change.

## 1. Temporal anti-aliasing and upscaling: (F)

### What we have

[V] We have no TAA. MSAA 4× costs 1.0 to 1.7 ms of GPU time on the RTX 5090 at 1080p in slice 23's walk, and 2× costs as much. So High and Medium ship with MSAA off, and foliage aliasing is a known gap ([foliage.md](../design/foliage.md), slice 23's hand-over). Without MSAA:

- cut-outs and Detail Level fades dither in screen space;
- GTAO runs at half resolution with nothing to accumulate it;
- the forest review traced the "pixelated" leaves to that unaveraged dither ([forest-review-foliage.md](forest-review-foliage.md)).

### Why it is the foundation

- [V] Karis: the input is "horrifically aliased", mostly by sub-pixel features and shading. MSAA does not touch shading aliasing, and spatial filters are not stable over time (https://de45xmedrsdbp.cloudfront.net/Resources/files/TemporalAA_small-59732822.pdf).
- [V] Wyman and McGuire: alpha-tested edges alias in texture space, so "only post-process antialiasing addresses this". Hashed alpha adds 0.1 to 0.3 ms at 1080p and is designed for TAA to average its sub-pixel noise. Without TAA, a per-frame seed gives severe flicker (https://casual-effects.com/research/Wyman2017Hashed/Wyman2017Hashed.pdf).
- [S] Unreal's `DitherTemporalAA` and its dithered LOD fades require TAA or TSR. Unreal defaults to TSR, and offers MSAA only on its forward path (https://dev.epicgames.com/documentation/unreal-engine/anti-aliasing-and-upscaling-in-unreal-engine).
- [V] Horizon: a depth pre-pass, then shading with an `EQUAL` depth test ("zero percent overdraw"), coverage-preserving alpha mips. It still says it "needs really good anti-aliasing" (https://www.gdcvault.com/play/mediaProxy.php?sid=1025530).
- [A] Several later features need an accumulated history: contact shadows, clouds and a cheaper GTAO all lean on it ([visual-foundation-look.md](visual-foundation-look.md)).
- [A] M4 adds skinned characters, Vehicles and Mounts. Each new vertex path must write motion from its first day, or be retrofitted later. That is the main reason this is **F**.

### What it requires

From Karis, Salvi (https://developer.download.nvidia.com/gameworks/events/GDC2016/msalvi_temporal_supersampling.pdf), Unreal's TSR page (https://dev.epicgames.com/documentation/en-us/unreal-engine/temporal-super-resolution-in-unreal-engine) and FSR 2's inputs (https://github.com/GPUOpen-Effects/FidelityFX-FSR2) [V]:

| Input | What it means here [A] |
| --- | --- |
| Jittered projection | A Halton (2, 3) sequence of 8 to 16 phases, added to each View's projection. Shadow cascades and Hi-Z use an unjittered matrix |
| Motion vectors for everything | **Camera:** last Frame's View constants. **Instances:** the previous transform. The instance pool keeps none today ([gpu-culling.md](../design/gpu-culling.md)): Scatter instances are static, but MeshInstances, and M4's bodies, need one. **Wind:** `wind.slang` is a pure function of the clock, so the vertex shader evaluates it again at the previous time (Karis lists procedural animation as the hard case). **Skinning:** the previous pose (M4). **Terrain:** the previous morph factor. **Impostors:** camera-facing cards need the centre's motion and the frame blend |
| History | RGBA16F at output resolution, clipped by variance (μ ± γσ, γ ≈ 1) in YCoCg, weighted by `1/(1 + luma)` |
| Rejection | Disocclusion by depth and velocity. A reset on camera cuts and on Zone or Reference Frame changes |
| Masks | A reactive mask for what has no reliable motion: particles later, the Anime lines, the sky's moving sun disc |
| Texture mip bias | About `−log2(upscale)`, so upscaled frames keep texel detail |
| Order | TAA as a "firewall": bloom, Glare and local exposure after it. The exposure histogram reads the result. The UI composites after |

Interactions [A]:

- **Dither and fades:** make the screen-space dither temporal (a per-frame offset into a blue-noise or hashed threshold), only when TAA is on. Without TAA, threshold at one sample, as the forest review's (b) item says.
- **MSAA:** off whenever TAA is on. Combining them needs a resolve that hands TAA the colour range and velocity [S, http://www.borealorienteering.com/tech_oit_and_aa].
- **GTAO:** a temporal accumulation of its half-resolution result through the same reprojection, instead of a spatial denoise only.
- **Anime:** flat tones and lines tolerate TAA, but lines should be drawn after the resolve or flagged reactive, to stay crisp.

### Upscaling

- [V] **FSR 2:** MIT-licensed, with Vulkan. Its upper bounds at 1080p output are under 0.3, 0.5 and 0.6 ms on an RX 6800 XT, 6700 XT and 5700 XT, and under 0.6 to 1.1 ms at 1440p (https://gpuopen.com/fidelityfx-super-resolution-2/). FSR 3.1 sits in the FidelityFX SDK under MIT (https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK).
- [V] **FSR 4:** runs on RX 6000 to 9000 through prebuilt signed DLLs, and its page states no licence (https://gpuopen.com/amd-fsr-sdk/).
- [V] **XeSS:** closed but redistributable binaries. Its Vulkan path needs two extra features on other vendors (https://github.com/intel/xess/blob/main/doc/xess_sr_developer_guide_english.md).
- [V] **DLSS:** a proprietary SDK that runs only on NVIDIA GPUs. It needs notice before release, credit in the game, and no open-source redistribution (https://github.com/NVIDIA/DLSS/blob/main/LICENSE.txt).
- [V] Every one of them takes the TAA inputs above: colour, depth, motion, jitter and exposure, plus a reactive mask.

**Proposal** [A]:

- **Our own TAA, upscale-capable (TAAU).** The Views render at a **Render Scale** (50 to 100%) and TAA resolves to output resolution. That keeps an AOT-clean path with no native dependency, and it works on lavapipe for goldens.
- **An upscaler seam** whose inputs are exactly the table above.
- **FSR 3.1 (MIT) as the first plug-in. (P)**
- **DLSS and XeSS as optional packages a game opts into, with their notices. (P)**
- **Render Scale touches every target's size:** Hi-Z, GTAO, bloom's first level, the exposure histogram and the cascades' first-View fit. It is cheaper to add now, while there are about a dozen passes, than after M4 to M7 add more. This is **F**.

**Cost** [S/calc]:

- Decima's TAA added about 0.55 ms over FXAA on a PS4 at 1080p (https://www.dualshockers.com/guerrilla-lighting-tech-horizon-zero-dawn-2160-checkerboard/). Scaled by compute (1.8 against 12.7 TFLOPS), that is about 0.1 ms on a 3060 class GPU.
- Budget **0.3 ms on a 3060 at 1080p output**, under 0.1 ms on the RTX 5090.
- At a 67% Render Scale, per-pixel work falls to 44%. Today that work is the foliage draw (1.5 ms p50), GTAO and terrain shading.

**Effort:** 2 to 3 weeks for motion vectors everywhere, jitter, TAAU and the dither change; 1 week for the FSR plug-in.

## 2. The frame's structure

**Doc drift** [V]:

- [rendering.md](../design/rendering.md) says "clustered forward, depth pre-pass".
- The code says "the renderer shades forward with no depth pre-pass" (`AmbientOcclusion.cs`), so GTAO uses the previous Frame's occlusion.
- Slice 18 measured the 100k-Impostor bar failing on fragment work near the camera. It named "a coarse front-to-back order or a depth pre-pass" as the next lever ([m3-results-forest.md](../plans/m3-results-forest.md)).

**Proposal (F)** [A]: a **depth and motion pre-pass**, which [visual-foundation-pipeline.md](visual-foundation-pipeline.md) widens to a thin G-buffer (normal and roughness too).

1. A depth-only draw of solid and cut-out geometry. Cut-outs run only the alpha fetch.
2. The pre-pass writes the motion target at the same time.
3. Shading then draws with depth `EQUAL` and no `discard`, so every pixel is shaded once: Horizon's scheme.
4. The pre-pass gives GTAO and contact shadows this Frame's depth, and TAA its motion.

The Hi-Z pyramid builds from it as it does now. This changes the order of the Views pass, which is why it belongs before M4 adds draw paths.

**Expected gain:** the foliage draw is fragment-bound, and leaf-cluster crowns at 40 to 60% coverage overdraw heavily. Measure it.

### Visibility buffer, meshlets and Nanite-style foliage: not now

- [V] Forbidden West moved to a visibility-buffer pre-pass because artists wanted denser foliage. The reference's engine uses a visibility buffer with meshlets and voxel patch proxies. Unreal's Nanite foliage replaces cards with geometry, skinning and voxels (https://media.gdcvault.com/GDC+2022/Speaker+Slides/AdventuresWithDeferred_McLaren_James.pdf; the look write-up).
- [V] The engine already culls on the GPU, two-pass Hi-Z per instance and Node, and draws indirect. 1M Impostor cards cull and raster in under 1 ms on the 5090 ([m3-results-forest.md](../plans/m3-results-forest.md)). Doom Eternal ships forward at 60 fps, with up to 5 ms saved by triangle culling (https://advances.realtimerendering.com/s2020/RenderingDoomEternal.pdf).
- [A] Our measured costs are fragment work, MSAA and shadow redraws, not vertex or culling work. A pre-pass and TAAU address those. A visibility buffer pays off once foliage becomes real geometry at millions of triangles per tree. That is a later rendering milestone, with meshlets, which the M3 plan already lists under "later rendering". **(P)**
- **Keep the seam:** cull output per instance and Detail Level stays the unit, so a meshlet stage can slot in under it.

**Verdict:** forward, plus Impostors, plus GPU culling, is a sound base. It needs a pre-pass, motion vectors and a Render Scale, not a new architecture.

## 3. Shadows: (P)

[V] Slice 23 measured shadows at 1.4 ms p95, with cascades 0 and 1 redrawn each Frame with swaying casters ([sun-shadows.md](../design/sun-shadows.md)). Shipped answers:

- Horizon uses cheap caster meshes (not alpha-tested, not animated) in near cascades, and a 1.5 km height-field cascade [V, Sanders].
- Doom Eternal caches static shadow maps and redraws only what moves [S, https://simoncoenen.com/blog/programming/graphics/DoomEternalStudy].
- Unreal's virtual shadow maps cache pages, but wind invalidates them [V, https://dev.epicgames.com/documentation/en-us/unreal-engine/virtual-shadow-maps-in-unreal-engine].

**Proposal** [A]:

- Caster Detail Levels: an opaque, still, coarser leaf mass for cascade 1.
- Scrolling reuse of cascade 1's static part.
- Contact shadows after TAA, for grass and leaf contact.

Virtual shadow maps wait for a measured need.

## 4. Lighting and sky: (P)

**Have** [V]: Hillaire's atmosphere, L2 sky ambient per View, the specular sky, XeGTAO with bent normals and multi-bounce, the Canopy map, sun and moon, bloom, local exposure, AgX ([sky-ambient.md](../design/sky-ambient.md)).

**The reference adds** [A]:

- **Cumulus clouds,** and their shadows travelling over the hills. Volumetric clouds cost about 2 ms on a PS4 with a quarter-resolution update of 1 pixel in 16 plus reprojection [V, Schneider 2015]. That is about 0.3 ms on a 3060 [calc], and it depends on TAA's history. A cloud shadow map can modulate the sun on the terrain and in the sky ambient.
- **Softer daylight in the forest:** the Canopy map already shades forest floors. Leaf specular occlusion and a leaf-specific ambient occlusion byte are missing ([foliage.md](../design/foliage.md)).
- **Global illumination:** outdoors by day, sky SH plus GTAO plus the Canopy map is close to what Horizon and Ghost shipped. Lumen's budget is 4 ms at 1080p for 60 fps on consoles [V, https://dev.epicgames.com/documentation/en-us/unreal-engine/lumen-performance-guide-for-unreal-engine], beyond our target. **(R):** probe GI with M7's villages and interiors.

Clouds are **(P)**: the nature phase's last slice, or a later sky milestone.
