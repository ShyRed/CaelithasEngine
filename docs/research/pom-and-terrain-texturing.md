# POM cost and terrain texturing research (CaelithasEngine) - 2026-12

Date: 2026-12-15. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: extends sections 4 and 5 of [pbr-pom-and-presets.md](pbr-pom-and-presets.md#4-parallax-occlusion-mapping). It adds the cost evidence behind the POM settings, how shipped games blend and break up terrain layers, and a fetch budget. The seam fix and the BRDF are not repeated.

## 1. POM cost and quality

**Findings**
- [V] Tatarchuk: `nNumSteps = lerp(nMaxSamples, nMinSamples, dot(V, N))`, bounds 8 to 50 in the demo. The height fetches use `tex2Dgrad`, with `ddx`/`ddy` taken once before the loop. https://advances.realtimerendering.com/s2006/Chapter5-Parallax_Occlusion_Mapping_for_detailed_surface_rendering.pdf (PDF text extracted).
- [V] Same paper, LOD: the mip level is computed in the shader. Above a threshold only bump mapping runs, and near it the two results blend by the fraction of the mip. Her threshold is mip 4; the earlier note said 3 from a search summary. Mip filtering alone does not cut shader cost, which is why the test is in the shader.
- [V] Same paper, refinement: relief mapping's binary search needs dependent fetches whose latency no ALU work hides. POM intersects a piecewise-linear profile through the last two samples. Linear search with no refinement stair-steps even at a high rate. She advises low-frequency height maps: fewer steps, fewer missed features.
- [V] Same paper, silhouettes: POM has none. Artists hid the edge with border geometry. Soft shadows cost 8 extra height samples along the light ray, run only below the LOD threshold.
- [V] Unity's Shader Graph POM node has Steps (linear search), a LOD Threshold equal to HDRP's "Fading Mip Level Start", and a Pixel Depth Offset output for the Depth Offset input, so shadows and SSAO see the displaced depth. https://github.com/Unity-Technologies/Graphics/blob/master/Packages/com.unity.shadergraph/Documentation~/Parallax-Occlusion-Mapping-Node.md. HDRP's Lit pixel displacement has minimum and maximum steps and an optional depth offset (a translation of the HDRP doc: https://github.com/shenzhou05/SRP-Chinese-Translation/blob/master/Displacement-and-Tessellation.md).
- [S] Unreal's POM node has Min and Max Steps. Community guides give 8 to 16 low, 16 to 32 medium, 32 to 64 high (unrealcommunity.wiki/parallax-occlusion-mapping-kj0xwja3, via search). Epic's docs page for the Pixel Depth Offset input is silent on cost: https://dev.epicgames.com/documentation/en-us/unreal-engine/material-inputs-in-unreal-engine [V].
- [S] A forum post quotes `MaterialTemplate.ush` (UE 5.3): offset depth is clamped to move away from the camera only, and on PS4 the depth test runs before and after the pixel shader. https://forums.unrealengine.com/t/pixel-depth-offset/93380 [V] that the quote is there; a community reading, not Epic docs.
- [V] A depth-writing shader normally forces the depth test after the shader. `ARB_conservative_depth` lets it promise a direction so early testing can stay. https://developer.download.nvidia.com/opengl/specs/GL_ARB_conservative_depth.txt. [S] Forum posts say drivers differ: one benchmark saw NVIDIA break the spec, an Adreno report lost LRZ.
- [S] McGuire and McGuire's steep parallax mapping is a linear march; later code lerps 60 steps at grazing to 10 head-on. http://graphics.cs.brown.edu/games/SteepParallax/index.html (search summary).

**For us**
- [A] Keep 8 to 32 steps by `N.V`. Take UV gradients once before the loop and use `SampleGrad` for every height fetch: implicit derivatives are undefined when pixels in a quad run different trip counts. Refine with the last two samples; no binary search.
- [A] Fade on the height mip inside the shader (2 to 3), plus off beyond about 15 m. Tatarchuk's 4 suits her 4-mip demo; we keep ours because terrain is seen at grazing angles.
- [A] No depth write. The fragment keeps early-Z and Hi-Z. The cost: depth, SSAO and decals see the flat surface. A `depth_greater` write might keep early rejection, but drivers differ, so do not rely on it.
- [A] No silhouette fix, no self-shadowing. Shipped POM hides edges with geometry, and the soft shadow is 8 fetches per light.

## 2. Splat weights and height blending

**Findings**
- [V] Frostbite (Andersson 2007): Battlefield 2 had up to six tiling detail maps per 256 m patch under one or two masks. The new system masks materials by height and slope with a linear ramp, and adds mask detail with tiled grey textures and an Overlay blend, chosen for few fetches. https://advances.realtimerendering.com/s2007/Andersson-TerrainRendering(Siggraph07)-CourseNotes.pdf
- [V] Battlefield 3 (Widmark 2012): shader splatting does not scale with view distance, so it splats into a virtual texture and adds detail splatting up close. https://media.gdcvault.com/gdc2012/slides/Programming%20Track/Widmark_Mattias_Terrain_in_Battlefield3a.pdf
- [V] Witcher 3 (Gollent 2014): a background and an overlay material per pixel from a 16-bit control map (two 5-bit indices, 3-bit UV scale, 3-bit slope threshold). The background normal's slope sets overlay visibility; blend sharpness is per material. https://archive.org/stream/GDC2014Gollent/GDC2014-Gollent_djvu.txt (OCR, slides read through noise).
- [V] Mishkinis (2013): per layer, height plus opacity; the largest sum `ma`; weight `b_i = max(h_i + a_i - ma, 0)` with a window of 0.2, then normalise. Plain "higher wins" shows edge artefacts. https://www.gamedeveloper.com/programming/advanced-terrain-texture-splatting
- [V] Unreal `LandscapeLayerBlend`: Weight, Alpha and Height modes. With several Height layers, black spots and (0,0,0) normals appear where no layer has weight; Epic's fix is one alpha-blended layer. It recommends about three layers on mobile (16 samplers). https://dev.epicgames.com/documentation/unreal-engine/landscape-materials-in-unreal-engine?lang=en-US
- [V] HDRP Layered Lit: up to four layers, Height Based Blend and Height Transition. https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@12.0/manual/Layered-Lit-Shader.html
- [S] Far Cry 5: an 8-bit splat map indexes 256 materials; blending four neighbouring texels directly takes 16 texture samples per pixel, so the result is cached in a virtual texture and read with 4. Full triplanar cliffs would take 48 samples (96 with tiling variation); stochastic blending cut that to 8 and 12. https://wolfand11.github.io/blogs/graphics/TerrainRenderingInFarCry5.html (a blog's notes; slides not fetched).

**For us**
- [A] Our weights come from rules, not paint. Compute raw weights from height above sea level and slope (smoothsteps), then height-blend: `w_i = max(h_i + raw_i - max_j(h_j + raw_j) + 0.2, 0)`, normalised. The 0.2 is Mishkinis's; make it a Preset constant.
- [A] If all `w_i` are 0, fall back to the largest raw weight (Unreal's black spot). Pin it with one test.
- [A] At most two layers per pixel, as the Witcher: keep the two largest weights, renormalise. Sample the cheap height (BC5 R) first and skip the other fetches of a layer under about 1/32 by branch.
- [A] No terrain virtual texture in M3. Far Cry 5 and Battlefield 3 needed it for scale; revisit if profiling asks.

## 3. Triplanar cost and normal blending

**Findings**
- [V] Witcher 3: triplanar on the background material only; it picks which planes contribute and prefers branching to fetching. Weights are `abs(n) - tighten`, clamped, with tighten values 0.3 and 0.576 shown. Same Gollent source.
- [V] Quilez, biplanar: two fetches not three. The two planes best aligned with the normal are kept, weights are remapped so the dropped plane's weight is zero where the choice switches, then raised to a power from `k`. Explicit gradients are needed because the choice jumps. It differs from triplanar only near the eight (+-1,+-1,+-1) directions. https://iquilezles.org/articles/biplanar/
- [V] Golus's repository has shaders for UDN, whiteout, RNM, GPU Gems 3 and a plain swizzle. His comments: the plain swizzle is not advised; whiteout balances cost and look; RNM costs more. Whiteout adds the tangent normal's xy to the world normal's plane components, scales z by the axis component, swizzles back, weights and normalises. The sign fix flips U and the normal's x by an axis sign that is never zero. https://github.com/bgolus/Normal-Mapping-for-a-Triplanar-Shader/blob/master/TriplanarWhiteout.shader (via fetch summary). The Medium article gave 403 and the archive copy was refused.
- [calc] Four textures per material (albedo, normal, height, ORM). Triplanar: 12 fetches per layer; biplanar 8; one plane 4. Two layers: 24, 16, 8.

**For us**
- [A] Biplanar in the mid and far range; three planes only when all weights exceed 0.1 and within about 100 m. Branch on weights; take gradients once outside the branch.
- [A] POM on the dominant plane only, as decided. Fade its offset out as that plane's weight falls under 0.6, so the plane switch shows no ridge.
- [A] Normals: whiteout in body-fixed axes with Golus's sign fix. CPU test: one tilted normal map gives the same world normal on opposite faces.
- [A] Triplanar everywhere with tight weights is what the shipped examples do; the branch gives a one-plane path on flat ground anyway.

## 4. Breaking up tiling

**Findings**
- [V] Mikkelsen, hex-tiling (JCGT 2022): three fetches per texture, one per hex tile with a random offset and optional rotation, blended with a contrast ramp that needs no precompute. Needs `SampleGrad`. Rotation is possible for normal maps only without histogram preservation. https://jcgt.org/published/0011/03/05/paper-lowres.pdf
- [V] Heitz and Neyret (2018) use a histogram transform and its inverse as extra textures, the route Mikkelsen avoids (as the Mikkelsen paper describes it).
- [V] Quilez: per-tile transforms take 4 fetches, a Voronoi blend 9, virtual pattern offsets 2 plus a cheap lookup; all use `textureGrad`. https://iquilezles.org/articles/texturerepetition/
- [S] The hex-tiling demo code's licence is disputed in two GitHub threads (MIT, or none). Write our own.

**For us**
- [A] Default: the quarter-turn macro sample plus a low-frequency noise tint, hash-based and bit-exact. A 4x coarser repeat beyond about 60 m.
- [A] Hex-tiling triples fetches (36 per layer on three planes). Use it only on the dominant layer's albedo and normal within about 30 m, behind a quality flag. It pays on steep rock, as Far Cry 5's 8 and 12 samples suggest.

## Choices this drives

- **POM loop:** 8 to 32 steps by `N.V`, `SampleGrad` with gradients before the loop, last-two-samples refinement, no binary search.
- **POM fade:** in-shader on height mip 2 to 3, off beyond about 15 m. Tatarchuk's own threshold is mip 4, correcting the earlier note's 3.
- **POM scope:** no depth write, no self-shadowing, no silhouette fix, dominant triplanar plane only.
- **Layer blend:** rule weights, then height blend with a 0.2 window, normalised, all-zero guard, two layers per pixel.
- **Triplanar:** biplanar mid and far; three planes only close with weights over 0.1; branch out small planes.
- **Normals:** whiteout in body-fixed axes with Golus's sign fix, one CPU test.
- **Tiling:** macro sample plus tint everywhere; hex-tiling only on the dominant layer within about 30 m, flagged; own code.
- **No terrain virtual texture** in M3.
- **Presets:** both share the weights; Anime may quantise after the height blend.
- **Docs:** the POM fade and the terrain layers are recorded in [materials.md](../design/materials.md#parallax) and [terrain-materials.md](../design/terrain-materials.md).
