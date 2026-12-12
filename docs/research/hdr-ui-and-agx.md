# UI composite and AgX for HDR peaks (CaelithasEngine) - 2026-12

Date: 2026-12-12, for M1 slice 7. Legend: [V] = fetched and read this session; [M] = search snippet only, re-verify; [A] = our analysis, not a source's claim.

Extends [hdr-output.md](hdr-output.md) sections 4 and 5. Two questions: does the UI composite into the FP16 Scene Target before the encode, or after it at paper white? Which AgX parameters suit peaks of 400 to 4000 nits?

## 1. Where the UI composites

**Findings**
- Windows composes HDR in FP16 scRGB, and ST.2084 "is not well suited for many rendering and composition (blending) operations". An app that mixes SDR and HDR content itself must scale SDR by `SdrWhiteLevelInNits / 80` in linear space. [V] [Microsoft, Using DirectX with high dynamic range displays](https://learn.microsoft.com/en-us/windows/win32/direct3darticles/high-dynamic-range)
- Microsoft's D3D12HDR sample (MIT): the scene is linear Rec. 709 and the UI is drawn by Direct2D into a separate gamma target. The present shader mixes `lerp(scene, SRGBToLinear(ui.rgb), ui.a)` in linear, then applies the sRGB curve, or Rec. 709 to Rec. 2020 with `standardNits / 10000` and PQ, or passes linear through. Scene and UI share one unit and one encode. [V] [presentPS.hlsl](https://github.com/microsoft/DirectX-Graphics-Samples/blob/master/Samples/Desktop/D3D12HDR/src/presentPS.hlsl)
- NVIDIA, UHD Color for Games (2016), "UI Compositing": UI is authored output-referred in sRGB and can be blended straight over the tonemapped scene in scRGB. UI at peak would be "uncomfortable"; a UI brightness scale is suggested. Heavily transparent UI should be composited as one plane, since highlights glow through. [V] [UHDColorForGames.pdf](https://developer.download.nvidia.com/assets/gameworks/downloads/regular/HDRDisplaySample/UHDColorForGames.pdf)
- Unreal 5: `r.HDR.UI.CompositeMode=1` "attempts to preserve LDR visuals and blending"; `r.HDR.UI.Level` scales UI brightness. [V] [Unreal HDR display output](https://dev.epicgames.com/documentation/en-us/unreal-engine/high-dynamic-range-display-output-in-unreal-engine). The UI has its own buffer, composited in one pass, simple alpha only. [M]
- Unity HDRP: UI brightness in HDR follows paper white; white UI is paper white. [V] [HDRP HDR-Output.md](https://github.com/Unity-Technologies/Graphics/blob/master/Packages/com.unity.render-pipelines.high-definition/Documentation~/HDR-Output.md)

**Answer**: neither before the tonemap nor after the encode. The UI gets its own target, composited in the final pass in linear light at paper white, after the tonemap and before the one encode (the D3D12HDR shape).
- UI target `R8G8B8A8_UNORM`, holding sRGB-encoded values with premultiplied alpha, cleared to transparent. The UI blends in sRGB space, so text antialiasing looks as authored. [A]
- Final pass: `display = tonemap(scene)` (1.0 = paper white); `display = display * (1 - a) + srgbToLinear(ui.rgb / a) * a`; then one encode. The UI is never tonemapped, and UI white lands at exactly paper white.
- Skip the target and its read when no pass draws UI.
- Why not the FP16 target: it needs a separate tonemap pass, then the UI, then an encode pass. That is an extra full-screen FP16 write and read, and linear blending changes how text looks. [A]
- Why not after the encode: fine for sRGB and scRGB, wrong for PQ, which Microsoft calls poor for blending. It would also need three code paths. [A]
- Cost: one RGBA8 target (about 14.7 MB at 1440p) and one more texture read in the final pass. [A]
- Gotcha: Dear ImGui's default blend is straight alpha. On a transparent target that gives the wrong alpha, so slice 8 blends alpha with (One, OneMinusSrcAlpha) and treats the target as premultiplied. [A]

## 2. AgX for peaks of 400 to 4000 nits

**Findings**
- Original AgX (Sobotka): inset matrix, log2 encoding, sigmoid, outset. The sigmoid "was originally authored by Jed Smith" and can be replaced. The repository has no licence the GitHub API detects. [V] [sobotka/AgX-S2O3](https://github.com/sobotka/AgX-S2O3)
- three.js (MIT), SDR only: inset matrix, log2 range -12.47 to +4.03 EV around 0.18, a sextic fit of the sigmoid. That fit targets a [0, 1] output, so it cannot reach an HDR peak. [V] [ToneMappingFunctions.js](https://github.com/mrdoob/three.js/blob/dev/src/nodes/display/ToneMappingFunctions.js)
- Blender 5.0 "AgX HDR" (GPL, text read, no code taken): one baked LUT for a 1000-nit peak with 100-nit reference white, a stronger shoulder, and a purity mix. No formula for other peaks is published. [V] [Blender PR 142758](https://projects.blender.org/blender/blender/pulls/142758)
- Godot 4 (MIT) matches Blender's SDR AgX with Allen Pestaluky's curve instead of log plus sigmoid. The steps: clamp to non-negative, Rec. 709 to Rec. 2020 plus inset, the per-channel curve, a clip at the output maximum, outset, back to Rec. 709. Its defaults are white 16.29 and contrast 1.25. [V] [tonemap.glsl](https://github.com/godotengine/godot/blob/master/servers/rendering/renderer_rd/shaders/effects/tonemap.glsl)
- The allenwp curve (MIT, 2025) is the only published curve with a peak parameter. With headroom M = peak / paper white: the toe for x < x0 is `x^c / (x^c + a)`, with `a = (1/x0 - 1) * x0^c`, so x0 = 0.18 stays at 0.18. Above x0, a shoulder joins with the toe's slope and saturates at M, with its white point H = 16.29 * M. The toe does not depend on the peak, so SDR and HDR share midtones. [V] [allenwp tonemapping curve](https://allenwp.com/blog/2025/05/29/allenwp-tonemapping-curve/)

**Answer**: the Godot structure with the allenwp curve, written from the published description. Matrices are three.js's, Rec. 709 to Rec. 2020 is BT.2087's. Parameters: contrast c = 1.25, x0 = 0.18, H = 16.29 * M, clip at M, M = max(1, peak / paper white). One curve covers every peak:

| Peak (nits) | M at 203 | M at 100 | M at 80 |
| --- | --- | --- | --- |
| 400 | 1.97 | 4.0 | 5.0 |
| 1000 | 4.93 | 10.0 | 12.5 |
| 4000 | 19.7 | 40.0 | 50.0 |

The fit holds across the range: `OutputColorTests` checks for peaks of 400 to 4000 nits and paper white of 80 to 400 nits that the curve keeps 0.18 at 0.18, reaches M at H, stays within [0, M], never falls, and keeps grey neutral through the matrices. So AgX stays the default. Blender's darkening and purity mix are tuned only at 1000/100 nits; add them only if highlights look oversaturated on a real panel. [A]

**Gotchas**
- Clip at M before the outset: without the clip, Godot sees a cyan cast from very bright input. [V]
- Clamp the input to non-negative before the inset. [V]
- Exposure and bloom go before the tonemapper, in paper-white units.
- Blender's HDR LUT assumes 1.0 = 100 nits; scRGB's 1.0 is 80 nits. Do not reuse its numbers without rescaling. [V]
- PQ: outset, then Rec. 709 to Rec. 2020, then times paper white in nits, then the PQ curve.

**Licences**: allenwp curve MIT (Copyright (c) 2025 Allen Pestaluky), Godot MIT, three.js MIT, credited in the source comments. Blender is GPL: description only. Sobotka's and EaryChow's repositories have no licence the GitHub API detects, so only published numbers and descriptions are used, with credit.
