# Impostor research (M3 spike 1a)

Date: 2026-12-14. Legend: [V] checked at the source this session; [S] secondary source; [M] from memory, re-verify; "meas" = measured by the spike.

Extends [rendering.md](rendering.md) section 3. Answers the Impostor questions in [procedural.md](../design/procedural.md#open-questions) and [rendering.md](../design/rendering-scene.md#detail-levels-and-impostors), including: does hemi-octahedral at 12x12 hold up for tall conifers, or does a billboard cloud beat it at mid range?

## 1. Representations

- Octahedral map: project the unit vector onto an octahedron by its L1 norm, fold the lower half out, remap to a square. Hemi-octahedral maps only the upper hemisphere to the whole square. [S] [Knarkowicz](https://knarkowicz.wordpress.com/2014/04/16/octahedron-normal-vector-encoding/), citing [Cigolle et al. 2014](https://jcgt.org/published/0003/02/01/) (the paper did not load).
- Epic's ImpostorBaker offers Full Sphere, Upper Hemisphere and Traditional Billboards (3x3 = 9 views). Fortnite uses 12x12 (144 frames) at 2048 px for distant foliage, Upper Hemisphere for all trees when Nanite is off. Capture is orthographic. Most Impostors need only BaseColor and Normal; scalar maps such as Depth pack into spare channels. [V] [Epic docs](https://dev.epicgames.com/documentation/en-us/unreal-engine/impostor-baker-plugin-in-unreal-engine)
- The octahedral layout "makes more optimal use of the available texture space" than the older grid. [V] [Brucks, 80.lv](https://80.lv/articles/impostor-baker-for-ue4). His shaderbits.com post renders no text to a fetch, so its numbers are unchecked.
- ProcThreeTree (MIT) uses 5x5 views at 128 px for woody plants (colour, normal, depth); presets run from 3x3 at 96 px to 9x9 at 384 px. It warns that thin leaves vanish at some angles. [V] [forest.md](https://raw.githubusercontent.com/SamG-Coder/ProcThreeTree/main/docs/forest.md), [impostors.md](https://raw.githubusercontent.com/SamG-Coder/ProcThreeTree/main/docs/impostors.md)
- VRAM (calc): BC7 is 1 byte per texel, so a 2048 texture is 4 MiB, 5.33 MiB with mips. 12x12 at 2048 gives about 170 px per view.

## 2. Runtime

- Epic blends the three captured frames nearest the camera; mobile uses one. Parallax modes: none, single sample, iterative. [V] Epic docs. Brucks shares one parallax offset across the three frames; about 8x8 views clip at grazing angles. [S] [yummers.dev](https://yummers.dev/hemi-octahedral-impostors.html)
- Pixel depth offset improves intersections but can smear under TAA. [V] Brucks, 80.lv. ProcThreeTree reprojects per frame with depth: a 4-frame blend with 4 steps is 40 texture reads. [V] its impostors.md.
- One Impostor card is 8 triangles against 72 for an 8-card billboard set; the Impostor pays in pixel shading, the billboards in overdraw. Stored normals let the renderer relight. [V] Epic docs.

## 3. Shipped practice

| Game or engine | Scheme | Size or distance | Source |
| --- | --- | --- | --- |
| Fortnite | Octahedral, Upper Hemisphere, 12x12, 2048 px | Not given | [V] Epic docs |
| SpeedTree | 6 to 10 vertical billboards plus one horizontal, normal maps; fades by LOD state 1 to -1 | Per tree | [S] [docs](https://docs.speedtree.com/doku.php?id=compiler_billboards) (403) |
| ProcThreeTree | 5x5 at 128 px, hard switch with a 15 % margin | Beyond 240 trees | [V] forest.md |
| Unity LOD Group | Dithered cross-fade, transition width 0.4 in the example | Screen-height share | [V] [Unity](https://docs.unity.com/en-us/engine/current/manual/analysis/graphics-performance-profiling/lod/lod-group/class-lodgroup) |

Horizon Zero Dawn and Ghost of Tsushima talks did not load or did not describe their far-tree scheme. [S]

## 4. Transition and filtering

- Billboard clouds fit textured planes to a mesh under a geometric error bound, between decimation and image Impostors. [S] [Décoret et al. 2003](https://maverick.inria.fr/Publications/2003/DDSD03/)
- Unity fades over a share of the LOD range or a fixed time. [V] Unity. ProcThreeTree uses 15 % hysteresis; ours is 10 %.
- Mips thin out alpha-tested leaves. Castaño keeps coverage by scaling each mip's alpha so the share passing the test matches level 0, found by bisection. [V] [Castaño](http://the-witness.net/news/2010/09/computing-alpha-mipmaps/)

## 5. Spike plan

`spikes/m3-impostors/` on branch `spike/m3-impostors`: offscreen Vulkan 1.3 on BRUTAL (the engine has no textured path yet). Two procedural trees: a broadleaf (8.1 m, 5,176 triangles, sparse alpha-tested leaf cards) and a conifer (18 m, 3,758 triangles, three times taller than wide). Level 2 and 3 stand-ins drop and enlarge cards (1,422 and 304; 976 and 228 triangles).

- **Bake:** full or hemi; 8x8, 12x12, 16x16; 1024, 2048, 4096 px. 2x supersampled orthographic views into two RGBA8 textures (albedo and coverage; object-space normal and depth), dilation, box mips with Castaño's alpha.
- **Runtime:** 1 or 3 frames (Brucks' grid triangle), one parallax step per frame or none, `gl_FragDepth` or not. Relit like the reference.
- **Error:** both at 4x4 supersampling, trees 50 to 400 px tall (1080p, 60°), 7 elevations (−15° to 89°) by 8 azimuths. SSIM on sRGB luma over the tree's box; coverage error Σ|Δα|/Σα. Floor: the mesh at 1 spp against its reference. Ghosting: silhouette displacement between the three blended frames.
- **Transition:** at the switch size, 1 spp: instant swaps against 8, 15 and 30-frame dithered fades; a 0.25° per frame orbit. Pop = largest frame step of blurred luma (σ 1 px, 0 to 255).
- **Cost:** 100k Impostors, front to back, from the switch distance to 2.4 km, at 1080p, 1440p and 4K; 3 runs.
- **Bars:** 5th-percentile SSIM ≥ 0.90 and coverage error ≤ 10 % at 0° to 60° at the switch size; the M3 plan's bars (Impostor no further from the mesh than the Level 2 to 3 swap, ghosting < 1 px, bake ≤ 50 ms, 100k ≤ 0.5 ms at 1440p); fade pop ≤ ¼ of a swap; ≤ 12 MiB per species.

## 6. Results (slice 1a)

RTX 5090, driver 617.14, Windows; other sessions shared the GPU. SSIM cells are 5th percentiles over 0° to 60° unless marked. The spike stored RGBA8; BC7 sizes are calc.

- **Parallax is the largest lever** (meas). Broadleaf, hemi 12x12, 2048, 100 px: 0.758 with a parallax step, 0.600 without; conifer 0.913 against 0.776. With parallax, 1 and 3 frames score alike when static.
- **Layout and count** (meas, conifer at 100 px, 2048). Hemi 12x12 0.913, full 0.891; at 70° to 89° 0.906 against 0.782. At −15° hemi drops to 0.866 (full 0.889). 8x8 reaches 0.875 and 0.738 from above; 16x16 0.929.
- **Atlas size** (meas, broadleaf 12x12, 100 px): 1024 0.693, 2048 0.758, 4096 0.767; 4096 pays only from 200 px. Castaño's alpha adds 0.03 at 50 px and nothing from 100 px.
- **The absolute bar.** The conifer passes to 100 px (0.913; coverage error 6.0 % median, 7.6 % p95). The broadleaf never does (best 0.81 at 50 px), but the mesh itself at 1 spp scores only 0.80 and 0.76 against its reference, so 0.90 is not a reachable absolute. Rendering without lighting gains 0.015: the broadleaf's error is its sparse, layered crown, which one depth layer cannot hold.
- **Against Levels** (meas, medians, 32 views). At 100 px the Impostor scores 0.812 (broadleaf) and 0.935 (conifer) against Level 0; the Level 2 stand-ins 0.678 and 0.904, Level 3 0.608 and 0.729. The Impostor stays closer to Level 0 than Level 2 does up to 200 px; at 400 px the conifer's Level 2 wins (0.782 against 0.743). The Level 3 to Impostor swap (0.611, 0.728) is no larger than Level 2 to 3 (0.618, 0.753): the plan's bar passes, against stand-in Levels.
- **Ghosting** (meas, 100 px). Parallax: 0.66 px median, 0.79 p95 (broadleaf); 0.30 and 0.56 (conifer). None: 0.95 and 1.18; 0.93 and 2.33. The p95 stays under 1 px to 150 px (broadleaf) and 200 px (conifer).
- **Transition** (meas, 100 px). Instant Level 3 to Impostor swaps step 11.1 and 9.3; Level 2 to 3 steps 9.9 and 6.7. A 15-frame fade's largest step is 0.96 and 0.80 (8 frames 1.7 and 1.4; 30 frames 0.5): a twelfth, passing. Orbiting, 3 frames step at most 0.25 and 0.05, below the mesh's own 0.79 and 0.33; 1 frame snaps to 3.0 and 1.3 when the frame changes.
- **Cost** (meas, 100k, three runs). 1440p, 3 frames + parallax: 0.305 to 0.310 ms (passes 0.5); without parallax 0.23; 1 frame 0.10 to 0.11; adding `gl_FragDepth` 0.94 (3x, early-Z lost). Level 3 meshes for the same trees: 3.6 to 4.0 ms. 1080p ran 0.23 to 0.45 ms and 4K 0.55 to 0.93 ms as the GPU's load changed between runs.
- **Bake** (meas, hemi 12x12, 2048). GPU raster of 144 views at 2x: 2.7 to 3.3 ms (16x16 at 4096: 5 ms). The CPU resolve, dilation and mips took 0.3 to 0.6 s (1.2 to 1.7 s at 4096); a compute port is needed to meet 50 ms and was not measured.
- **VRAM** (calc): two 2048 BC7 textures with mips, 10.67 MiB per species; AO as a third texture would make 16 MiB.
- **Lavapipe** (meas; Mesa 26.2.4, llvmpipe on LLVM 22.1.2, GitHub `ubuntu-latest`): the quick quality, Levels and transition modes ran under validation with zero errors and matched the RTX 5090 within 0.01 SSIM, 0.02 px of ghosting and 0.15 of a step. Its timings are not meaningful.

**Recommendation:** hemi-octahedral 12x12 at 2048 px; two BC7 textures (sRGB albedo with coverage; object-space normal with depth); dilation and Castaño alpha mips; 3 frames, each with one parallax step; no `gl_FragDepth`; switch from Level 3 at about 100 px of tree height at 1080p (about 76 m for an 8 m tree; scale with vertical resolution); 0.25 s dithered fade. Full octahedral only for content often seen from below. The conifer needs no billboard cloud: mid range (above about 200 px) stays with mesh Levels.

**Not measured:** BC7 error on the normal and depth texture, AO, shadow proxies, wind, TAA and alpha to coverage, iterative parallax, conservative depth (`depth_less` with the quad at the sphere's front), real Generator Levels, a billboard cloud, Hi-Z and GPU culling, compute-shader bake cost, and AMD or Intel GPUs.
