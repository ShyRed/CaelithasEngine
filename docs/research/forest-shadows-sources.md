# Forest shadows: sources behind slice 20 (CaelithasEngine) - 2026-12

Date: 2026-12-15. Legend as in [forest-shadows.md](forest-shadows.md): [V] = fetched and checked this session (URL given); [S] = secondary source; [M] = from memory, re-verify; [calc] = our arithmetic; [A] = analysis.

Scope: the five points [forest-shadows.md](forest-shadows.md) left open before slice 20 built the sun's shadows. These are stable cascades and texel snapping, PCF and bias, foliage and alpha-tested casters, cached far cascades, and far forest shadows from Impostors. What slice 20 measured is in [m3-results-light.md](../plans/m3-results-light.md#20-sun-shadows).

## 1. Stable cascades and texel snapping

**Findings**
- [S] Valient's ShaderX6 chapter ("Stable Rendering of Cascaded Shadow Maps", 2008) is not online in any form we could fetch; only listings. https://www.introgamedev.com/resource_shaderx6.html
- [S] A design note that read Valient's Develop 2007 slides describes them as a bounding sphere per slice, snapped to the nearest shadow texel corner, with no rounding of the radius. https://github.com/HarrisonTotty/hyperion/issues/52
- [V] MJP: the sphere fit keeps the projection's size fixed as the camera turns, and snapping moves it in whole texels, "provided that your cascade partitions never change". A change of field of view or of the near and far planes breaks it. https://mynameismjp.wordpress.com/2013/09/10/shadow-maps/
- [V] A worked recipe: texel = 2r / resolution, the sphere's centre in light space, and the box's corner floored to whole texels. Its code states no licence, so we take the method only. https://longforgottenblog.blogspot.com/2014/12/rendering-post-stable-cascaded-shadow.html
- [S] A snap origin far from the map loses float precision (forum answer, search summary only). https://community.khronos.org/t/how-can-i-fix-shadow-edge-swimming-in-csm/64997

**For us**
- [A] The splits are fixed per Shadow Quality, never from the live near plane. The field of view is the camera's, so a zoom changes the texel. This is accepted: zooms are rare and short.
- [A] Round the texel up to a whole number of 1/4096 m. It is then a binary fraction, so cell × texel is exact in double, and a window resize that barely changes the radius keeps the same texel. The texel is fitted to size − 1 texels, so a centre rounded to the nearest texel still keeps the sphere inside the map.
- [A] Snap the centre in double on the light-axis grid through the frame's origin, and hand the GPU only offsets from the cascade's centre. This avoids the precision trap above at any distance from the origin.

## 2. Filtering and bias

**Findings**
- [V] Castaño (The Witness): a 5×5 kernel takes 9 bilinear hardware-compare taps, with rough Gaussian weights from 1, 3 and 4 normalised by 144. A 3×3 takes 4 taps. He scales the normal offset with the sine of the light angle and the slope bias with its tangent, clamped. He turned off receiver-plane depth bias, because hardware PCF compares four texels against one reference. http://the-witness.net/news/2013/09/shadow-mapping-summary-part-1/
- [V] MJP's Shadows sample implements Castaño's filter as "OptimizedPCF". The sample is MIT, Copyright (c) 2016 MJP, so its weights may be used with the notice. https://github.com/TheRealMJP/Shadows
- [V] MJP: a bias in normalised depth means a different distance in each cascade, so the bias has to scale per cascade. His starting values are a bias of about 0.0015 and a normal-offset scale of 1 to 2. Same MJP URL as in section 1.
- [V] Vulkan's depth bias is constantFactor × r + slopeFactor × m. For a floating-point depth format, r = 2^(e − n), where e is the largest exponent of z over the primitive. With D32_SFLOAT the constant factor therefore scales with depth's magnitude. VK_EXT_depth_bias_control's float representation sets r = 1. https://docs.vulkan.org/spec/latest/chapters/primsrast.html

**For us**
- [A] Castaño's filter as MJP wrote it: one tap (2×2) on Minimal and Low, 4 taps (3×3) on Medium, 9 taps (5×5) on High. It is cheaper than a gathered disc at the same footprint. The notice is `notices/MJP-Shadows-LICENSE.txt`.
- [A] No receiver-plane bias, for Castaño's reason. The constant bias is in the receiver's shader, half a texel of the cascade in metres converted to that cascade's depth, so it does not depend on depth's magnitude. The caster keeps only a hardware slope bias, negative for reversed-Z. The normal offset is 1.5 texels of the cascade the sample comes from.

## 3. Foliage and alpha-tested casters

**Findings**
- [V] Horizon Zero Dawn (GDC 2018) draws the sun in four cascades. A 1024² cascade covers only the player, cascade 0 is 2048² to 8 m, cascade 1 is 2048² to 80 m, and a 1536² height-field cascade covers 1.5 km. It crossfades between cascades with alpha. Vegetation has its own shadow-casting meshes, all depth-only. In cascades 0 and 1, S1 is the visual LOD3, alpha-tested and animated. S2 has even fewer triangles and is neither alpha-tested nor animated. The PDF is 14 MB, so we downloaded it and extracted the text locally. https://media.gdcvault.com/gdc2018/presentations/gilbert_sanders_between_tech_and.pdf
- [V] The same slides say nothing about shadow caching or a wind cut-off distance. The claim in [forest-shadows.md](forest-shadows.md) section 5 came from a blog. It is not supported and is withdrawn.

**For us**
- [A] HZD's S2 is our Level 3, depth-only and not animated, in every cascade. HZD's S1 is our High Level 2, alpha-tested, in cascade 0 only. Our cascade 0 reaches about 50 m, against HZD's 8 m, so Level 2's cost there is measured before High keeps it.
- [A] Cut-out casters run the material's own coverage test, so a shadow has the holes its surface has. Solid casters run no fragment shader.
- [A] The 10% band blends cascades as HZD's crossfade does.

## 4. Cached and rarely updated far cascades

**Findings**
- [V] Unreal can reuse cascade depth across Frames. It is off by default, re-renders periodically, has separate intervals for far cascades and movable objects, and has a per-light "Force Cached Shadows for Movable Primitives". Past Dynamic Shadow Distance only objects marked Far Shadow draw into the far cascades. https://dev.epicgames.com/documentation/unreal-engine/directional-lights-in-unreal-engine
- [V] Unity HDRP's cached shadows refresh on light translation and angle thresholds, and On Demand can refresh one cascade at a time. Unity says to update directional cascades often, as they follow the view. https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.0/manual/shadow-update-mode.html
- [S] Far Cry 5 cached far shadows, reportedly over 500 m and refreshed rarely. We could not fetch the chapter. http://gpuzen.blogspot.com/2019/05/gpu-zen-2-parallax-corrected-cached.html

**For us**
- [A] Both engines refresh on thresholds, as slice 20 does. Cascades 0 and 1 draw every Frame. Cascades 2 and 3 take alternate Frames, and redraw only when their snapped cell steps, the sun turns 0.05°, or what casts changes. A cheap stamp of MeshInstances, groups, meshes and the terrain's selection stands for "what casts". A forced refresh every 240 Frames catches anything the stamp misses.
- [A] Wind is the usual invalidator. There is no wind before slice 17, so the rule "wind only in cascades 0 and 1" waits for it.

## 5. Far forest shadows from Impostors

**Findings**
- [V] Epic's Impostor Baker has an "Impostor Casts Shadows" option, but it only affects the preview. https://dev.epicgames.com/documentation/en-us/unreal-engine/impostor-baker-plugin-in-unreal-engine
- [S] Small open-source projects draw an Impostor's card facing the sun, cut out by the baked frame nearest the sun, in the last cascade only. These are single-author sources, and we found no primary one. https://github.com/vvanghelue/mini-cry/pull/11
- [V] HZD's far tier is a height field, not a mesh cascade (section 3).

**For us**
- [A] Cascade 3 draws a mesh's Impostor where it is ready. Its card turns to the sun as to an orthographic eye, using the frame nearest the sun, with the same coverage test as the View's card. There is no primary precedent, so the golden scene judges it.
- [A] Beyond 1 km a shadow-height pass per Surface Chunk, as HZD's height field, covers relief and canopy. It stays a slice of its own, as [forest-shadows.md](forest-shadows.md) section 6 planned.

## Choices this drives

- **Snap:** texel a whole number of 1/4096 m, fitted to size − 1 texels; centre snapped in double on the light-axis grid.
- **Filter:** Castaño's weights through MJP's sample (MIT, notice shipped): 1, 4 or 9 hardware-compare taps.
- **Bias:** half a texel in the receiver's shader, plus a slope bias on casters and a normal offset of 1.5 texels; no constant hardware bias with D32_SFLOAT.
- **Casters:** Level 3 depth-only everywhere; High's Level 2 cut-outs in cascade 0; Impostors in cascade 3.
- **Refresh:** a threshold redraw for cascades 2 and 3, with a content stamp and a 240-Frame forced refresh.
- **Corrections to [forest-shadows.md](forest-shadows.md):** the HZD caching and wind claim is withdrawn; the "gathered disc" becomes Castaño's taps.
