# Shading Presets research (CaelithasEngine) - 2026-12

Date: 2026-12-15. Scope: M3 slice 15, the Anime **Shading Preset** beside Photoreal. Section 6 of [pbr-pom-and-presets.md](pbr-pom-and-presets.md) already has the Slang interface idea and the Guilty Gear Xrd summary (Motomura, GDC 2015); the AgX tonemap and paper white are in [hdr-output.md](../design/hdr-output.md); Anime bloom is in [bloom-and-night-vision.md](bloom-and-night-vision.md). Not repeated here. Legend: [V] fetched and read this session (URL given); [S] secondary; [M] not read; [A] our analysis; [calc] our arithmetic.

## 1. What toon shading adds to PBR inputs

**Findings**
- [V] Roystan's tutorial (Unity, a teaching shader): two bands from `NdotL > 0`, softened as `smoothstep(0, 0.01, NdotL * shadow)`. Specular is `pow(NdotH * light, g*g)` with g = 32 (exponent 1024) through `smoothstep(0.005, 0.01, s)`, colour 0.9 grey. Rim is `1 - dot(V, N)` times `NdotL` (rim only when lit), `smoothstep(amount - 0.01, amount + 0.01, rim)`, amount 0.716. Ambient is one flat colour (0.4 grey), added regardless of `NdotL`. A ramp texture is the alternative: `uv.x = 1 - (NdotL * 0.5 + 0.5)`. https://roystan.net/articles/toon-shader/
- [S] Unity Toon Shader (UTS2/3) shader source: `_BaseColor_Step` 0.5, `_BaseShade_Feather` 0.0001 (range 0.0001 to 1), same for the second shade. So the default is a hard step at `N.L` (mapped to 0..1) = 0.5, with a feather of one texel. Each shade is a second texture or colour, not a darkening. https://docs.unity3d.com/Packages/com.unity.toonshader@0.6/manual/instruction.html (read through a search result, not the page)
- [V/S] Hi-Fi RUSH (Tango, GDC 2024; notes by a third party): deferred lighting plus a toon post pass chosen by post-process volumes; lights are stepped; characters ignore environment lighting; shadow tint per area from a volume; ambient from a cubemap volume. The GDC page itself was not read. https://www.foth.top/article/gdc-2024-hifirush-toonrendering-notes/
- [S] Genshin: reported as deferred world plus forward characters, a face shadow mask texture and "stylised PBR" unified by colour correction. No miHoYo primary source found. [M] numbers for band count, rim and specular.

**For us**
- [A] Numbers to start from: one hard-ish step, `smoothstep(0.5 - w, 0.5 + w, N.L * 0.5 + 0.5)` with w = 0.01 (UTS feather in our units; widen to 0.05 for the second ramp stop). Two stops (lit, core shade), not more: the sources use two. A 256x1 ramp texture per Material is only for characters that ask.
- [A] Shade colour is a tint, not a darkening: `shade = albedo * shadeTint`, default tint = albedo hue pushed to cool and saturated (0.7, 0.75, 0.95) times 0.85. Shadow-map visibility enters before the step (`N.L * visibility`), as in Roystan.
- [A] Specular: threshold on `pow(N.H, 1 / max(a^2, 0.01))` with `smoothstep(0.005, 0.01, .)` (Roystan widths); `a` from glTF roughness. Metals: tint by base colour, as PBR does, but the spec stays binary; dielectrics get white at 0.9. Rough (>0.7) surfaces drop specular, since the threshold would clip a huge area.
- [A] Rim: `1 - N.V` thresholded at 0.7 with width 0.02, times `saturate(N.L_sun + 0.25)`, so it also shows slightly in shade. Colour = sun colour.
- [A] Ambient: flat per hemisphere pair (sky above, ground below) via `N.y`, no per-direction detail. Photoreal's sky ambient SH is read as its average colour, so the sky preset's mood still shows. Emission: unchanged, added after the step, so it survives the tonemap and bloom.

## 2. Tonemapping and grading

**Findings**
- [V] Khronos PBR Neutral: `K_s = 0.8 - F90 = 0.76`, `K_d = 0.15`. Below the start, output is `c - f` (identity apart from a toe offset); above it, `p_n = 1 - (1 - K_s)^2 / (p + 1 - 2 K_s)` rescales the colour by `p_n / p` (no hue shift) and blends to white by `g = 1 / (K_d (p - p_n) + 1)`. Goal: base colours reproduce under white light. https://github.com/KhronosGroup/ToneMapping/blob/main/PBR_Neutral/README.md
- [V] Blender manual: Standard does no look transform and is "often used" for non-photoreal results; PBR Neutral keeps sRGB base colour; AgX desaturates highly exposed colours, 16.5 stops. The PBR Neutral PR calls it an improvement for people who disable tonemapping, not an AgX rival. https://docs.blender.org/manual/en/5.2/render/color_management/displays_views.html and https://projects.blender.org/blender/blender/pulls/118936

**For us**
- [A] Anime curve, "flat-safe shoulder": per pixel `p = max(r, g, b)` of the exposed linear colour; `K = 0.8`; if `p <= K` leave the colour alone; else `p_n = 1 - (1 - K)^2 / (p + 1 - 2K)` and `c *= p_n / p`. This is Neutral's shoulder with `F90 = 0` (no toe), `K_d = 0` (no desaturation to white), so hue and saturation stay. Continuous in value and slope at K (p_n(K) = K). Then `c = luma + (c - luma) * 1.1` (saturation 1.1, luma Rec. 709 on the encoded value) and sRGB encode. Flat albedo times a lit step up to 0.8 passes untouched, so flat colours stay flat; the sun-lit step is exposed to land under K.

## 3. Outlines

**Findings**
- [V] Ameye: inverted hull extrudes along the normal; the clip-space variant scales by `w` and screen size so the width is constant in pixels; cull front faces of the copy. Gaps appear on hard-edged meshes (fix: smoothed normals baked into vertex colour) and where normals are wrong, "the most important downside". Edge detection takes depth, normal and colour sources, scales the depth threshold with depth, and uses a grazing-angle mask from Fresnel to cut false edges. No costs given. https://ameye.dev/notes/rendering-outlines/
- [S] Golus (the page returned 403; figures from a summary): clip-space extrusion times 2 for one pixel (NDC spans 2); Roberts cross 4 taps, Sobel 9 taps per pixel; edge detection needs tuning. [M] his page itself. https://bgolus.medium.com/the-quest-for-very-wide-outlines-ba82ed442cd9

**For us**
- [A] Hull: second draw of the same mesh with `cull front`, extrusion `n_clip.xy * width_px * 2 / viewport * clip.w`, where `n_clip` is the smoothed normal (second vertex stream, baked at import) transformed to clip space. Width 1.5 px at 1440p, scaled by `1/clip.w` clamp to [0.5, 3] px, as the vertex colour R multiplies. Vertex work and draws double for Characters only; terrain and foliage get no hull.
- [A] Edge pass: full screen, Roberts cross (4 taps) on linearised depth and on octahedral normals, written by the opaque pass. Depth: reversed-Z, `z_view = near / d` (infinite far plane), edge when `|dz| > 0.02 * z_view`-relative, so distance scales; normal: edge when `1 - dot(n1, n2) > 0.3`, ignored where `N.V < 0.2`. Skip pixels whose Material is alpha-tested or foliage (a flag in the normal target), because flicker from cutouts and wind cannot be thresholded away.
- [A] The pass draws inner lines only; silhouettes belong to the hull, so the two do not double.

## 4. Switching shading models in shipped engines

**Findings**
- [V] Unreal: Shading Model is a per-material drop-down (Default Lit, Subsurface, Hair, ... plus "From Material Expression" for per pixel). The page does not mention the GBuffer ID or Toon. https://dev.epicgames.com/documentation/en-us/unreal-engine/shading-models-in-unreal-engine [M] the GBuffer ShadingModelID.
- [V] Unity: variants are static branches, one program per keyword combination. `multi_compile` builds all, `shader_feature` only the ones materials use; the count multiplies per keyword set (10 on/off sets = 1024). More variants mean more build time, memory and load stalls. https://docs.unity.com/en-us/engine/current/manual/materials-and-shaders/shaders/shader-troubleshooting/shader-reducing/shader-variants/shader-variants
- [V] Godot: `render_mode diffuse_toon, specular_toon;` per shader. [M] Filament: the Materials page only redirected; its model is chosen per material at material-build time.
- [V] Slang link-time specialisation, exact syntax (https://shader-slang.org/slang/user-guide/link-time-specialization.html):
  ```slang
  // common.slang:  interface ISampler { ... }  struct FooSampler : ISampler { ... }
  // main.slang
  import common;
  extern struct Sampler : ISampler;
  // sampler.slang
  import common;
  export struct Sampler : ISampler = FooSampler;
  ```
  Constants: `extern static const int kSampleCount;` and `export static const int kSampleCount = 2;`; `extern static const int k = 2;` gives a default if nothing exports. The name and conformance clause "must match exactly" between export and extern. Types may be generic. Link: `slangc a.slang-module main.slang-module -target ... -entry main`. The page shows only `import`, never `#include`, and says nothing about `include`; serialising a module excludes what it imports.

**For us**
- [A] Contrast: Unreal and Godot pick the model per material, which would force a re-author to swap style. We pick it per **View** at record time: the shading-model module is the `export` (`Photoreal`, `Anime`), the entry module is precompiled once with `extern struct Model : IShadingModel`, and a pipeline = link of (entry, model) + vertex kind + alpha mode. No GBuffer ID, no per-material variants; two Views with different presets in one frame use two pipeline sets.
- [A] Constraints to hold: the interface lives in one module that both sides `import` (no textual include); both models declare identical name and conformance; the model modules must not be generic over resources. Verify with a build test that links both models into every entry.
- [A] Variant count is (presets 2) x (vertex kinds) x (alpha modes) x (hull draw 2) at most; Unity's multiplication warning applies, so hull is a separate entry point, not a keyword.

## 5. Cost

**Findings**
- [M] No published GPU timings for toon against GGX fragments, hull outlines or edge passes were found; the nearest anchor is the 0.72 ms bloom chain in [bloom-and-night-vision.md](bloom-and-night-vision.md).

**For us**
- [calc] Fragment: a toon fragment drops the DFG fetch, Kulla-Conty and environment specular: roughly 40 to 60 percent fewer ALU than GGX, but the same texture fetches. Expect it to be bandwidth-bound, so no big win; the Anime preset is not a performance preset.
- [calc] Hull: vertex shader and rasteriser work double for hulled meshes, fragment work is a flat colour (cheap, but overdraw at silhouettes). Budget by mesh count: Characters only.
- [calc] Edge pass at 2560x1440 (3.7 M pixels): Roberts, 4 depth + 4 normal taps = about 30 M fetches, mostly cache hits; a bloom-like pass scaled by pixels (1.78x), against a 0.4 ms bloom budget, gives about 0.1 to 0.2 ms. [A] Must be measured by the GPU timing harness in slice 15; the estimate is unverified.

## Choices this drives

- **Shading model:** per View, linked: `export struct Model : IShadingModel = Photoreal | Anime;` with `extern struct Model : IShadingModel;` in the entry module and `import` of one shared interface module. No per-material variants and no GBuffer ID.
- **Anime diffuse:** hard step at `N.L * visibility` (0.5 centre, 0.01 feather), shade as a tint (cool, 0.85), optional ramp texture; flat hemisphere ambient; emission added after the step.
- **Anime specular and rim:** binary threshold at 0.005 to 0.01 smoothstep, off above roughness 0.7; rim at `1 - N.V` > 0.7, width 0.02, lit-weighted.
- **Tone curve:** Anime = Neutral-shape shoulder, K = 0.8, no toe, no desaturation, saturation 1.1; Photoreal = AgX.
- **Outlines:** hull for Characters (1.5 px, clip-space, smoothed normals in a second stream) plus a Roberts-cross edge pass for inner lines, with foliage and cutouts excluded and reversed-Z depth linearised first.
- **Budget:** edge pass 0.2 ms at 1440p until measured; hull is a separate entry point, not a keyword.
- **Built (slice 15):** shade tint 0.6 rather than 0.85, as flat ambient adds to it; hull on every solid mesh and the edge pass on depth only, with silhouettes, since there are no smoothed normals or normal target ([shading-presets.md](../design/shading-presets.md)).
- **Open [M]:** Xrd PDF, Hi-Fi RUSH talk, Genshin primary, Golus's page, Filament's page, published costs, anime grading numbers.
