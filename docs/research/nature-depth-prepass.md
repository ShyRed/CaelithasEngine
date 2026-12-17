# Nature N1a: the depth pre-pass, `EQUAL` shading and invariance

Date: 2026-12-17. Part of the [nature foundation index](index-nature-foundation.md). Extends [visual-foundation-pipeline.md](visual-foundation-pipeline.md) (the thin G-buffer decision) and [visual-foundation-rendering.md](visual-foundation-rendering.md) (TAA); not repeated here.

Tags: [V] read at the cited source this session, [S] a secondary source, [M] memory, unverified, [calc] our arithmetic, [A] our assessment. The plan: depth D32S8 reversed-Z `GREATER`, an octahedral normal target, an RG8 roughness and material byte; shading with `EQUAL`, depth writes off, no `discard`; cut-outs and dithered fades discard only in the pre-pass; MSAA cut-outs write their own `SV_Coverage`.

## 1. What other engines put in the pre-pass

| Engine | Pre-pass fragment | Reported gain |
| --- | --- | --- |
| Horizon Zero Dawn | "Simple shader reads alpha texture and discards"; the geometry pass has no alpha test and a depth-equal test, so a foliage pixel reaches the G-buffer once [V, McLaren 2022]. "Very cheap depth only shader", "zero percent overdraw" [V, Sanders 2018] | Not given |
| Forbidden West | A 32-bit visibility pre-pass instead, because the second geometry pass transforms everything twice, starves the GPU and suffers quad overdraw [V, McLaren 2022] | 0.2 to 0.6 ms (PS4 base); 1.4 ms on PS5 at 4K, 2.5 ms on PS4 when overlapped with shadows [V] |
| Doom Eternal | Depth-only start; the pre-pass also writes a velocity colour target [S, Coenen] | Not given |
| Godot 4 Forward+ | The `normal_roughness` pre-pass runs the **full material fragment**: normal maps applied (`NORMAL_MAP_USED`), material roughness, alpha scissor and hash discard [V, `scene_forward_clustered.glsl`] | Not given |
| Bevy | Normals "will have normal map textures already applied" [V, docs]. The PBR prepass fragment samples colour for the alpha discard and applies the normal map [V, `pbr_prepass.wesl`]; the generic shader writes the vertex normal only [V, `prepass.wesl`] | Not given |
| Unity HDRP | Forward always runs a pre-pass that "outputs a depth and a normal buffer" [V, docs]; roughness and alpha handling not stated | Not given |

- [A] A cut-out's pre-pass fragment needs one alpha fetch and the discard. Engines that apply normal maps there do so for shading-normal effects.

## 2. Cut-outs, coverage and `EQUAL`

- [V] Vulkan ANDs a shader's `SampleMask` into the coverage mask, then applies the sample-mask, alpha-to-coverage, stencil and depth tests per sample. Hardware alpha-to-coverage reads the alpha of the fragment's **first colour output**, so a hardware path needs a four-component target 0 in the pre-pass.
- [A] **The shading pass needs neither `SV_Coverage` nor `discard`.** A sample the pre-pass did not cover keeps an older, farther depth, so the shading triangle's depth at that sample fails `EQUAL` and the sample is left alone. The per-sample test reproduces the coverage exactly, provided the depth is bit-identical (section 3).
- [A] **`GREATER_OR_EQUAL` fails.** A discarded cut-out fragment is nearer than the stored depth, so under reversed-Z it passes `>=` and the hole shows leaf colour. Only `EQUAL` works for cut-outs and fades.
- [A] **Crossfading LODs:** both LODs run `GREATER` in the pre-pass, so an equal-depth fragment loses and the first wins. Complementary dither masks (A keeps `t >= d`, B keeps `t < d`) make exactly one survive per sample **in the pre-pass**. The shading draws never discard, so where both LODs have bit-identical triangles both pass `EQUAL` and both shade, the last winning, over a G-buffer from the first. That costs time, not looks; avoiding it needs the dither test in shading, which is a `discard` again, or a stencil bit per level.
- [V] HZD's depth-equal pass still shades helper lanes: a 2x2 quad with one visible pixel pays for four (McLaren 2022). [A] Our shading pass keeps this cost.

## 3. Invariance for `EQUAL`

- [V] Vulkan's Invariance appendix guarantees only that **identical pipelines** (identical SPIR-V and state) repeat their results (Rule 4), and that depth, stencil, blend and write-mask changes do not alter fragment generation (Rule 2, Corollary 1). It guarantees nothing between two different shaders computing the same position. Rule 5 covers only fragment shaders assigning `FragCoord.z` to `FragDepth`.
- [V] SPIR-V: `Invariant` "indicate[s] that expressions computing its value be computed invariantly with respect to other shaders computing the same expressions", on a variable or a member of a block-decorated structure. On Input it has no effect (VUID-StandaloneSpirv-Invariant-04677).
- [V] GLSL 4.60 section 4.8.1 adds conditions: `invariant` in both shaders; the same input values; the same operations in the same order and associativity, with the same control flow; all of it in one compilation unit.
- [V] `NoContraction` is different: it stops fusing and reassociation of one arithmetic instruction, not two shaders disagreeing.
- [A] **Both** vertex shaders need `Invariant` and the same maths (transform order, wind, morph, instance fetch).
- **Slang:** [V] `[vk::invariant]` exists on Slang's `master` in `core.meta.slang` ("Mark a shader output, such as `SV_Position`, as invariant. Emits the SPIR-V `Invariant` decoration"). It came with pull request 15222 on 2026-12-16 ("Fixes #14772", whose motivation is a pre-pass followed by an `EQUAL` shading pass). Release v2026.24.1 (2026-12-15) does **not** contain it (the attribute is absent from its `core.meta.slang`). Before it, Slang had no way: `precise` maps only to `NoContraction`, and `spirv_asm` could not reach the position variable [S, issue 14772's triage comment].
- **DXC:** [V] Its SPIR-V back end has no `Decoration::Invariant` anywhere we grepped on `main`. `precise` becomes `NoContraction` on arithmetic only.
- **Known failures:** [S] An NVIDIA GTX 660 (driver 397.93) showed z-fighting between a depth pre-pass and a main pass, both with `invariant gl_Position` and identical code; the poster concluded the driver ignored it, and only outputting the same intermediate in both shaders helped (Khronos forum, "Depth prepass causes z-fighting"). [S] An old Adreno driver did the same with identical vertex shaders (PPSSPP issue 18357). We found **no AMD report**, and no current NVIDIA one.
- [A] **Plan:** keep the SPIR-V post-pass that adds `NoContraction`, and add `Invariant` the same way: on the variable decorated `BuiltIn Position`, or `OpMemberDecorate ... Invariant` on the `gl_PerVertex` member 0 when Slang emits a block. Use `[vk::invariant]` once a release has it. Test that both modules carry the decoration, and that an `EQUAL` re-draw of a wind-animated, instanced mesh covers every pixel on the three test GPUs below. Keep viewport, depth range, bias and cull state identical.

## 4. Does `EQUAL` keep early-Z and Hi-Z?

- [V] AMD's RDNA performance guide: "Use depth test equal to skip pixels that were discarded in a Z pre-pass, instead of calling discard". It says nothing on Hi-Z and `EQUAL`.
- [V] AMD's old "Depth in Depth": Hi-Z could not run with `EQUAL` on X850 and earlier; "On the X1xxx generation hardware this limitation no longer exists". Nothing newer was found for GCN or RDNA. [A] So Hi-Z on `EQUAL` is unproven for RDNA: measure it.
- [V] NVIDIA: a changed comparison **direction** disables Z-cull, and a `discard` or conditional z-write disables early-Z. Neither names `EQUAL`. [A] Our shading pass has no `discard`, no depth export, no depth write and a constant direction, which is the case these rules protect.
- [V] MJP: with depth writes off, early-Z is "totally compatible with shader discard"; `SV_Coverage` export has "exactly the same implications" as `discard`. [A] So the **pre-pass** is the costly place: cut-outs with a discard and depth writes lose early depth write, and our hand-made coverage does too. Draw opaques before cut-outs.
- [V] NVIDIA's G80 guide: double-speed Z needs colour writes off and no discard, yet a pre-pass still pays for alpha-tested geometry. It is old; [M] the modern rate is unverified. [A] A thin G-buffer pre-pass writes colour, so it is not a Z-only pass.
- [A] **Opaque, non-discarding geometry** cannot have a null fragment shader, because the pre-pass must write normal and material. It gets a minimal one: interpolants to the targets, no texture fetch. Only cut-outs fetch alpha. Measure before changing it.

## 5. XeGTAO and normals

- [V] XeGTAO takes depth and "(optional) screen space normals"; "It is always advisable to provide screen space normals to the effect", and its depth-to-normal pass is the fallback. A 16-bit float depth is incompatible with that fallback. Its reference ray tracer integrates over "a hemisphere defined by a given point and geometry normal".
- [A] The README never says geometric or shading normal, but its ground truth is the geometry normal, and normal-mapped detail is not occluder geometry. **Write the geometric (vertex) normal**, view space, from the pre-pass. Godot and Bevy write mapped normals because their effects (SSR, lighting) share the target.
- [A] SSR and denoisers may want the mapped normal later; revisit then.

## 6. MSAA and resolving the G-buffer

- [V] Vulkan, `VkRenderingAttachmentInfo`: a colour view with a non-integer format may use `AVERAGE`, `NONE` (or custom or Android modes only), VUID-VkRenderingAttachmentInfo-imageView-06129; an integer format may use `SAMPLE_ZERO`, VUID-...-06130. The same split applies to `vkCmdResolveImage2`: VUID-VkResolveImageInfo2-srcImage-10984 and -10985.
- [A] So an RG8 unorm target can only **average** in a render pass, which corrupts an octahedral normal or a material byte at silhouettes. Resolve in compute instead.
- [V] Godot's `resolve.glsl` averages depth for plain resolves, but for the normal-roughness pass it picks one sample (the least frequent depth) and reads depth and normal from it, so they stay consistent.
- [A] **Our resolve:** a compute pass picks the nearest sample (largest reversed-Z depth) and writes depth, normal and material from it.
- [A] **What N1a built instead:** integer targets (`R16G16_UINT`, `R8G8_UINT`), which the render pass may resolve to sample 0 (06130) with no extra pass. Where the device resolves depth to the nearest sample, an edge pixel's normal and depth may then come from different surfaces. N1b, GTAO's first reader, decides whether that needs the compute resolve.

## Recommendation for N1a [A]

1. Pre-pass fragments: opaque minimal, no texture fetch; cut-outs and fades one alpha fetch plus `discard` and, under MSAA, their own `SV_Coverage`. Opaques first.
2. Shading: `EQUAL`, writes off, no `discard`, no `SV_Coverage`, `EarlyFragmentTests` (cheap insurance, [A]). Never `GREATER_OR_EQUAL`.
3. Invariance: decorate the position `Invariant` in every vertex shader of both passes (post-pass now, `[vk::invariant]` after the next Slang release). Complementary dither masks for crossfades.
4. Targets: geometric normal, the material's roughness. Keep the sample count shared and resolve in compute from the nearest sample (N1a resolves integer targets to sample 0 instead; section 6).
5. Measure `EQUAL` Hi-Z and the pre-pass cost against the shading saving on an RTX 5090, a laptop RTX 3070 (115 W) and an AMD integrated GPU (RDNA).

## Sources

- McLaren, GDC 2022: https://media.gdcvault.com/GDC+2022/Speaker+Slides/AdventuresWithDeferred_McLaren_James.pdf
- Sanders, GDC 2018: https://www.gdcvault.com/play/mediaProxy.php?sid=1025530
- Coenen, Doom Eternal study: https://simoncoenen.com/blog/programming/graphics/DoomEternalStudy
- Godot, Bevy, DXC, Slang source: https://github.com/godotengine/godot, https://github.com/bevyengine/bevy, https://github.com/microsoft/DirectXShaderCompiler, https://github.com/shader-slang/slang (issue 14772, pull request 15222, release v2026.24.1); Bevy docs https://docs.rs/bevy/latest/bevy/core_pipeline/prepass/index.html
- HDRP: https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.0/manual/Forward-And-Deferred-Rendering.html
- Specs: Vulkan https://registry.khronos.org/vulkan/specs/latest/html/vkspec.html; SPIR-V https://registry.khronos.org/SPIR-V/specs/unified1/SPIRV.html; GLSL https://registry.khronos.org/OpenGL/specs/gl/GLSLangSpec.4.60.html
- AMD: https://gpuopen.com/learn/rdna-performance-guide/, "Depth in Depth" (http://download.swiborg.com/dev/pdf/(amd)-depth-in-depth.pdf)
- NVIDIA: https://developer.nvidia.com/blog/vulkan-dos-donts/, https://developer.nvidia.com/blog/advanced-api-performance-shaders/, G80 guide https://developer.download.nvidia.com/GPU_Programming_Guide/GPU_Programming_Guide_G80.pdf; MJP: https://therealmjp.github.io/posts/to-earlyz-or-not-to-earlyz/
- XeGTAO: https://github.com/GameTechDev/XeGTAO
