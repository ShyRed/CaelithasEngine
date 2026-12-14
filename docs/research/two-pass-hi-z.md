# Two-pass Hi-Z and Detail Level fades (M3 slice 12)

Date: 2026-12-14. Legend: [V] fetched and checked at the source this session (URL given); [S] secondary named source; [M] memory or judgement, re-verify; [calc] our arithmetic; [A] analysis. Deepens sections 1, 2, 5, 6 of [gpu-driven-culling.md](gpu-driven-culling.md). Sources are paraphrased.

## 1. Two-phase occlusion as shipped

**Findings**
- [V] Haar and Aaltonen (SIGGRAPH 2015), Aaltonen's RedLynx half: phase 1 culls objects and clusters against last frame's depth pyramid and draws the survivors. Phase 2 refreshes the pyramid from that depth, retests what phase 1 culled and draws the false negatives. Pyramid from the HTILE min/max, one gather4 per test. Xbox One, 1080p, 250,000 objects: object cull 0.28 + 0.26 ms, cluster cull 0.09 + 0.04, pyramid 0.06, total 2.3 with the 1.60 draw. https://advances.realtimerendering.com/s2015/aaltonenhaar_siggraph2015_combined_final_footer_220dpi.pdf
- [V] The Assassin's Creed Unity half of that deck is not two-phase: 300 best occluders, downsampled to 512x256, merged with a reprojection of last depth.
- [V] Nanite (Karis, SIGGRAPH 2021) does not track a visible set (LOD and streaming change it). It tests the current selection against last frame's HZB with last frame's transforms, draws survivors, builds an HZB, retests the occluded with current transforms, draws the disoccluded; the final HZB serves the next frame. Frustum and LOD run once. At about 2496x1404: cluster cull 406 us, build HZB 99, post cluster cull 102. Test at the lowest mip where the rect is at most 4x4 texels. https://advances.realtimerendering.com/s2021/Karis_Nanite_SIGGRAPH_Advances_2021_final.pdf
- [A] Both are exact: phase 2 renders every false negative. Waste: phase 1 draws things now hidden (their real depth keeps the pyramid conservative); after a camera cut phase 2 draws everything.

**For us**
- [A] The intent is niagara's and needs no previous transforms. A bit per instance is sound because the instance list is stable; Nanite avoids it because clusters are reselected each frame.

## 2. Pyramid build and test

**Findings**
- [V] Wihlidal (GDC 2016): pyramid starts at depth resolution, min or max per 2x2 to one texel; mip `min(ceil(log2(max(longestEdge, 1))), levels - 1)`, one texel read. Small-primitive cull (box snapped to pixel corners, dropped if min equals max on an axis) is conservative. https://archive.org/stream/GDC2016Wihlidal/GDC2016-Wihlidal_djvu.txt
- [V] niagara: `previousPow2` of the swapchain (1920x1080 gives 1024x1024), commented as keeping every reduction at most 2x2. Level 0 reads the depth with a LINEAR MIN-reduction sampler at the texel centre; the no-minmax fallback gathers with dilation. https://raw.githubusercontent.com/zeux/niagara/master/src/niagara.cpp , .../src/shaders/depthreduce.comp.glsl
- [V] niagara `getOcclusionMip`: `ceil(log2(max(w*pyW, h*pyH)))`, one finer when the box still touches at most 2 texels per axis; one `textureLod` with the MIN sampler at the box centre; visible if `depthSphere > depth`. .../src/shaders/math.h , .../drawcull.comp.glsl
- [A] The mip choice is conservative for a pyramid that is exact: a box spanning at most 2 cells per axis lies inside the 2x2 footprint at its centre. Level 0 is weak: a round-down texel covers 1.875 depth texels in x, but its 2x2 footprint is centred on it, so a depth texel it only clips is missed (centre at depth 1.5: region 0.56 to 2.44, footprint texels 1 and 2). Not strictly conservative.

**For us**
- [A] Our pyramid (section 3) is exact; this supersedes "rounded down to a power of two" in gpu-driven-culling.md section 2.
- [A] Test in pixel space: smallest `k` where `floor(p / 2^(k+1))` differs by at most 1 across the box on both axes; `texelFetch` up to four texels, take the min. No sampler or UV rescale at test time.

## 3. Odd sizes

**Findings**
- [V] Turitzin, "Hierarchical Depth Buffers": for an odd parent a floor-sized child takes the min of parent texels 2i, 2i+1, 2i+2 (neighbours share one), keeping normalised coordinates exact; a cheaper variant widens only the last texel and loses that. https://miketuritzin.com/post/hierarchical-depth-buffers/
- [V] AMD FidelityFX SPD leaves non-power-of-two borders to the caller. https://github.com/GPUOpen-Effects/FidelityFX-SPD/blob/master/ffx-spd/ffx_spd.h
- [A] Fixes: (a) power-of-two mip 0 (niagara); (b) floor halves plus a third row or column (Turitzin); (c) ceil halves with edge clamp.
- [A] Only (c) makes "level k texel j covers parent texels 2j and 2j+1, clamped" exact. By induction level k texel j is the min of depth pixels `[j*2^(k+1), (j+1)*2^(k+1))` clipped to the image, so pixel `p` maps to texel `floor(p / 2^(k+1))` (mip 0 at half size). The last odd texel is narrower; harmless in pixel indices.

**For us**
- [A] Choose (c). Build with four integer loads, the second row and column clamped to the parent's last texel, and the View's area clamped too, so Views sharing a target never read each other's depth. Never use normalised UV in the cull. Test odd sizes against a brute-force min.

## 4. Vulkan reduction rules

**Findings**
- [V] MIN is the component-wise minimum of the footprint values "with non-zero weights"; repeated for each filter mode. https://docs.vulkan.org/refpages/latest/refpages/source/VkSamplerReductionMode.html , https://raw.githubusercontent.com/KhronosGroup/Vulkan-Docs/main/chapters/textures.adoc
- [V] Gather returns four texels of the view's base level (no reduction; per-mip views needed).
- [V] Core 1.2 feature `samplerFilterMinmax` (`VkPhysicalDeviceVulkan12Features`), plus the per-format bit `VK_FORMAT_FEATURE_SAMPLED_IMAGE_FILTER_MINMAX_BIT` (`..._2_...` in format properties 3), only with `SAMPLED_IMAGE_BIT`; the sampler takes `VkSamplerReductionModeCreateInfo`. https://raw.githubusercontent.com/KhronosGroup/Vulkan-Docs/main/chapters/features.adoc , .../formats.adoc

**For us**
- [A] Pyramid format `R32_SFLOAT`. The integer-load build and test need neither the feature nor the format bit.

## 5. Projected sphere bounds

**Findings**
- [V] Mara and McGuire (JCGT 2013): rotate the direction to the centre by the cone half-angle (`t = sqrt(|c|^2 - r^2)`, `cos = t/|c|`, `sin = r/|c|`) for the tangent points in a plane; none exists if `|c|^2 < r^2`. A sphere wholly in front of the near plane has no bounds; a clipped tangent point is replaced by where the circle meets the plane, so a 90-degree tangent needs no special case there. Text is CC BY-ND 3.0; the code's licence is not stated in the paper (not checked). https://jcgt.org/published/0002/02/05/paper.pdf
- [M] One axis, sphere wholly beyond the near plane (`c.z - r > znear`): `x/z = (c.x*c.z -/+ r*sqrt(c.x^2 + c.z^2 - r^2)) / (c.z^2 - r^2)`.

**For us**
- [A] Write our own, with the near-plane guard (not wholly beyond it counts as visible).

## 6. Dither fades

**Findings**
- [V] Unreal: material flag "Dithered LOD Transition", one line of docs, both LODs draw. https://dev.epicgames.com/documentation/en-us/unreal-engine/unreal-engine-material-properties
- [V] Cesium for Unreal: old and new tiles share one dither threshold ramped over time, the fading-in one inverted, so they are complementary; default 0.5 s; TAA blends it. https://cesium.com/blog/2022/10/20/smoother-lod-transitions-in-cesium-for-unreal/
- [S] Interleaved gradient noise (Jimenez, "Next Generation Post Processing in Call of Duty: Advanced Warfare", SIGGRAPH 2014): `fract(52.9829189 * fract(0.06711056 x + 0.00583715 y))`, integer pixel x, y. https://blog.demofox.org/2022/01/01/interleaved-gradient-noise-a-different-kind-of-low-discrepancy-sequence/
- [M] R2 (Roberts, 2018, extremelearning.com.au): `fract(a1 x + a2 y)`, `a1 = 0.7548776662466927`, `a2 = 0.5698402909980532` (1/g and 1/g^2, `g = 1.3247179572`); site unreachable here, constants from search.
- [V] momentsingraphics.de blue-noise textures: CC0, 16^2 to 1024^2, with a patent note on void-and-cluster (he believes it expired in 2013). https://momentsingraphics.de/BlueNoise.html

**For us**
- [A] One noise `n` in [0, 1) and one `t` per instance: the finer level keeps `n < t`, the coarser `n >= t`. Same rule in depth and shadow passes, or holes open.
- [A] Use R2 from pixel coordinates (no texture), in 32-bit fixed point so CPU and GPU agree bit for bit; a CC0 blue-noise texture only if a look test needs it.
- [calc] R2 as `(x*3242174889 + y*2447445414) >> 25` (0..127): every 8x8 block keeps the finer level within 3/64 of its share for each of the 127 thresholds (property test, 20,000 random blocks).

## 7. Band width

**Findings**
- [V] Unity: Fade Transition Width is a fraction (0 to 1) of the LOD's range (0.4 = 40%) (no seconds given). https://docs.unity.com/en-us/engine/current/manual/analysis/graphics-performance-profiling/lod/lod-group/class-lodgroup
- [calc] `h = f r / d`, so `(dh/dt)/h = v/d` and a band of relative width `w` takes `t = w d / v` seconds:

| d (m) | walk 1.4 m/s, w = 0.05 / 0.1 / 0.2 | run 6 m/s, w = 0.05 / 0.1 / 0.2 |
| --- | --- | --- |
| 10 | 0.36 / 0.71 / 1.43 | 0.08 / 0.17 / 0.33 |
| 30 | 1.07 / 2.14 / 4.29 | 0.25 / 0.50 / 1.00 |
| 100 | 3.57 / 7.14 / 14.3 | 0.83 / 1.67 / 3.33 |

- [calc] Band on screen sizes `[s, s(1+w)]` means distances `D/(1+w)` to `D`. For instances uniform on a plane, the share of those within `D` that draw twice is `1 - (1+w)^-2`, about `2w`: 0.093, 0.174, 0.306. Per switch; the doubled copies are the cheaper pair.

**For us**
- [A] `w = 0.1`: 0.17 s running at 10 m, 0.5 s at 30 m, about 17% extra instances per switch. Raise to 0.2 if near pops show.

## Choices this drives

1. Pass order of gpu-driven-culling.md section 6 stands.
2. Pyramid `R32_SFLOAT`, mip 0 = `ceil(depth/2)`, levels `ceil(parent/2)`, 2x2 min with clamp; supersedes the round-down line in gpu-driven-culling.md section 2.
3. Cull test in pixel space, four integer loads, level from integer spans. Property tests: odd-size pyramid against brute force; a visible box is never culled.
4. Build from four clamped integer loads per texel; no `samplerFilterMinmax`.
5. Sphere bounds: our own code.
6. Fade: stateless band `w = 0.1`, complementary dither, R2 in fixed point, same in all passes.
7. Fix gpu-driven-culling.md section 1: two-phase is the RedLynx half of the 2015 deck, and Nanite tests the current selection against last frame's HZB with previous transforms, not a last-visible set.
