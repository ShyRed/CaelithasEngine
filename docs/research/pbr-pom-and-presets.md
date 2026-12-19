# PBR, POM and Shading Presets research (CaelithasEngine) - 2026-12

Date: 2026-12-14. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: the shading model to ship first, the material data and its bindless layout, foliage shading, parallax occlusion mapping (POM), triplanar terrain and the ground-texture seam on cube-face edges, and the Shading Preset interface with an Anime preset. Decisions already taken are in [rendering.md](../design/rendering-scene.md#materials) and [terrain-rendering.md](../design/terrain-rendering.md#ground-textures). Format lists and streaming are in [rendering-materials-and-streaming.md](rendering-materials-and-streaming.md); HDR and exposure units in [rendering-hdr-and-lighting.md](rendering-hdr-and-lighting.md). Not repeated here.

## 1. The first shading model

**Findings**
- [V] Filament (Apache-2.0) uses GGX for D, the height-correlated Smith visibility `V = 0.5 / (NoL sqrt(NoV^2 (1-a^2) + a^2) + NoV sqrt(NoL^2 (1-a^2) + a^2))`, and Schlick Fresnel with f90 = 1. https://google.github.io/filament/Filament.md.html
- [V] Filament's diffuse is Lambert. It says Disney/Burley's grazing retro-reflection is not worth its cost and complicates image-based and SH lighting. Same URL. Our design says Burley ([rendering.md](../design/rendering-scene.md#shading-presets)); this contradicts it.
- [V] Multiscatter compensation (Kulla-Conty, simplified by Lagarde and Golubev): `Fr *= 1 + f0 (1/r - 1)`, with `r` from a DFG lookup table. Same URL.
- [V] Perceptual roughness is clamped to 0.089 for half-float. Dielectric f0 is 4 percent (`f0 = 0.16 reflectance^2`, reflectance 0.5). Same URL.
- [V] The page has no specular anti-aliasing section (only a TODO). The method is Tokuyoshi and Kaplanyan, I3D 2019: `alpha^2 += min(2 s2 (|dFdx n|^2 + |dFdy n|^2), kappa)`, s2 = 0.15 [S, search summaries and a GitHub issue]. https://www.jp.square-enix.com/tech/library/pdf/ImprovedGeometricSpecularAA.pdf

**For us**
- [A] Ship GGX, height-correlated Smith, Schlick, Lambert and Kulla-Conty compensation. Lambert keeps sky SH ambient exact. Burley costs ALU for little change at our light counts.
- [A] Specular AA matters here: forest bark and rock normals shimmer without it. Apply it in the preset-independent surface step, so every preset gets stable roughness.

## 2. Material data and bindless access

**Findings**
- [V] glTF 2.0 metallic-roughness: ORM texture has occlusion in R, roughness in G, metallic in B; normal in tangent space; `alphaMode` OPAQUE, MASK (cutoff 0.5) or BLEND; `doubleSided` flips the back-face normal. Details in section 8. https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html
- [M] Vulkan 1.2 descriptor indexing gives a runtime array of sampled images, update-after-bind. A per-draw index that varies within a wave needs a non-uniform wrapper (`NonUniformResourceIndex` in Slang, `nonuniformEXT` in GLSL). The Slang spelling is checked in section 8.
- [V] BC5 for normals and BC7 for colour and ORM are in [the materials note](rendering-materials-and-streaming.md#4-materials-and-shading-presets).

**For us**
- [A] Pack ORM so occlusion, roughness and metallic share one BC7 fetch. Store the normal as BC5 xy, rebuilding z. Height goes in the normal map's spare BC7 channel only if normals are BC7; otherwise a BC4 texture. Prefer BC5 normal plus BC4 height: POM then samples one cheap one-channel texture.
- [A] A draw record holds a material index only. The fragment shader reads the 64-byte record from one storage buffer. Texture indices are `uint16`, with 0xFFFF meaning "constant only".

## 3. Foliage

**Findings**
- [V] Unreal's Two Sided Foliage model passes light through the surface. Its subsurface colour sets how much. Default Lit leaves undersides nearly black. The page gives no cost. https://dev.epicgames.com/documentation/en-us/unreal-engine/shading-models-in-unreal-engine
- [V] Ghost of Tsushima grass lists translucency and AO as constants. The deck gave no BRDF formula. https://archive.thedatadungeon.com/ghost_of_tsushima_2020/documents/gdc_2021/gdc_2021_procedural_grass_in_got.pdf (via search snippet [S]; the PDF was too large to fetch).

**For us**
- [A] Foliage is a material flag, not a preset. Flip the back-face normal (glTF `doubleSided`), add a transmission term `thickness colour * max(dot(-N, L), 0)` wrapped by 0.5, and use the shadow map as-is. One extra dot per light.
- [A] Masked leaves use a blue-noise dither with the temporal resolve (alpha-to-coverage [M] if a View is multisampled). Detail Level fades use the same dither.
- [A] POM stays off on foliage, as the design says.

## 4. Parallax occlusion mapping

**Findings**
- [S] Tatarchuk's sample sets the step count from the view angle: `nSteps = lerp(nMax, nMin, dot(V, N))`, so grazing rays use more. It is a linear search followed by a piecewise-linear intersection. The demo used 8 to 50 samples. https://advances.realtimerendering.com/s2006/Chapter5-Parallax_Occlusion_Mapping_for_detailed_surface_rendering.pdf (via search summary; the PDFs would not decode here).
- [S] A mip-level test fades POM to normal mapping: the sample code's threshold is mip 3, with a fractional blend. Same source. The abstract also adds approximate soft shadows. https://dl.acm.org/doi/10.1145/1111411.1111423
- [A] POM writes no depth, so silhouettes and intersections with other geometry show the flat surface. It is a flat-surface effect; at grazing angles the displaced texels slide past the edge of the mesh.

**For us**
- [A] Settings: 8 to 32 steps by `dot(V, N)` (as in the design), height scale 0.02 to 0.05 of the repeat, fade over mip 2 to 3 of the height texture, off beyond about 15 m. Cost goes to ground within arm's reach only.
- [A] Do not write depth. Contact shadows from POM are skipped; decals use the flat surface.
- [A] On triplanar terrain run POM per axis only for the dominant axis (weight above 0.6) and blend its offset-free result for the rest. Three POM loops per pixel are too dear.

## 5. Triplanar terrain and the seam

**Findings**
- [S] Golus compares UDN, whiteout and reoriented normal mapping for triplanar. Whiteout is "a good balance" and RNM costs more but looks best; the swizzle is wrong in places. https://github.com/bgolus/Normal-Mapping-for-a-Triplanar-Shader (the article gave HTTP 403: https://bgolus.medium.com/normal-mapping-for-a-triplanar-shader-10bf39dca05a).
- [M] Quilez's biplanar mapping needs two fetches instead of three. https://iquilezles.org/articles/biplanar/ (named in the materials note, not re-fetched).
- [V] Our terrain today samples along each cube face's own grid axes, with a per-Node origin kept small ([terrain-rendering.md](../design/terrain-rendering.md#ground-textures)). Faces meet with directions turned, so a seam shows.
- [A] The seam is a mismatch of axes, not of origin. Any mapping that depends on the face's own (u, v) differs across the edge. A mapping that depends only on the body-fixed point does not.

**For us**
- [A] Seam fix: triplanar in body-fixed axes. Per Node the CPU, in double, takes the Node centre `c` in body-fixed metres, reduces it by whole multiples of the macro period (`4 m x MacroRepeats`, as now) to `c'`, and sends `c'`. The vertex shader gets a float offset `d` = vertex minus `c` in body-fixed axes (a 3x3 from the Node's frame, uploaded per Node). The texture position is `c' + d`; weights come from the body-fixed normal. Two Nodes on either side of an edge describe the same point with the same lattice residue, so they agree. No planet-scale float appears.
- [A] The quarter-turn macro sample stays valid (a quarter turn keeps lattice points on lattice points). Within a Node's span the float step is as now.
- [A] Use whiteout blending for normals; take height-blend weights `w_i = max(h_i + b_i - max(h + b) + depth, 0)` with depth about 0.2 [M, common practice].

## 6. Shading Presets in Slang

**Findings**
- [V] Interfaces and generics are checked before specialisation. Where the compiler knows the concrete type, interface code compiles like generics; dynamic dispatch (for example returning an interface) may cost, and cannot hold resources. https://shader-slang.org/slang/user-guide/interfaces-generics.html
- [V] Link-time specialisation: a module declares `extern struct Model : IShadingModel;` and another exports it (`export struct Model : IShadingModel = Photoreal;`). Each module is precompiled once; a variant pays only link and code generation. https://shader-slang.org/slang/user-guide/link-time-specialization.html
- [V] Guilty Gear Xrd (Motomura, GDC 2015): a per-vertex threshold (0 always shaded to 1 always lit) compared with `N.L`; no normal maps; hand-edited normals; two textures (base and shade tint); inverted-hull outlines widened by camera distance with vertex colour controlling width; inner lines need another method. https://www.ggxrd.com/Motomura_Junya_GuiltyGearXrd.pdf and https://videohighlight.com/v/yhGjCzxJV3E [S] for the summary.

**For us**
- [A] Interface `IShadingModel`: `float3 shade(SurfaceData s, LightSample l, ViewData v)`, `float3 ambient(SurfaceData s, AmbientSample a)`, `float shadow(float visibility, SurfaceData s)` (toon thresholds it). `SurfaceData` is the glTF data after specular AA and the foliage flip. One `extern struct Model` per entry module; a (preset x vertex kind x alpha mode) variant is a link, not a recompile.
- [A] Anime: ramp texture indexed by `N.L * shadow`, rim from `1 - N.V`, a tight stylised specular, the Xrd threshold from vertex colour where present (default 0.5), smoothed normals in a second stream. Outlines: inverted hull in a second draw (cull front, width times camera distance), plus a screen-space edge pass on depth and normal for inner lines.

## 7. Tests

- [A] White-furnace on the CPU mirror: integrate `BRDF x cos` over the hemisphere with f0 = 1 and a white environment. Single scatter loses energy at high roughness; with compensation the result is within 2 percent of 1 for roughness 0 to 1. A property test, with the mirror matching the shader's constants.
- [A] Seam: a CPU property test that the texture position of one body-fixed point, computed from each of the six faces' Nodes at their shared edge, agrees modulo the macro period. One `Gpu` golden on lavapipe of a Node pair across an edge.
- [A] Goldens on lavapipe for one sphere per preset (Photoreal, Anime) and a POM slab at three angles; tolerance as the existing screenshot tests.

## 8. Slice 14's open items (2026-12)

**Findings**
- [V] glTF: `metallicRoughnessTexture` has roughness in G and metalness in B (linear). `occlusionTexture` is R, so one ORM texture may serve both. Normal map: RGB maps to XYZ, XY times `scale`, then normalise; the spec fixes no green-channel direction in the text read. Bitangent = cross(N, T.xyz) * T.w. https://raw.githubusercontent.com/KhronosGroup/glTF/main/specification/2.0/Specification.adoc
- [V] glTF: base colour RGB is sRGB, alpha linear; `COLOR_0` (linear) multiplies base colour. OPAQUE ignores alpha. MASK keeps alpha >= `alphaCutoff` (default 0.5). `doubleSided` off culls back faces; on negates their normals. Defaults: metallic 1.0, roughness 1.0, emissive 0,0,0 (schema at the same repo, `material*.schema.json`). `KHR_materials_emissive_strength` multiplies emission, default 1.0. https://raw.githubusercontent.com/KhronosGroup/glTF/main/extensions/2.0/Khronos/KHR_materials_emissive_strength/README.md
- [V] Slang: `NonUniformResourceIndex(index)` is the spelling. Direct SPIR-V output decorates `NonUniform` and emits `ShaderNonUniform` and `*ArrayNonUniformIndexing`. Its tests show `RuntimeDescriptorArray` for unsized arrays [S]. https://raw.githubusercontent.com/shader-slang/slang/master/source/slang/hlsl.meta.slang and its tests/spirv/nonuniform-arithmetic-index.slang
- [V] Filament source (`shaders/src/surface_lighting.fs`): `kernel = min(2 * 0.15 * (|dFdx n|^2 + |dFdy n|^2), 0.2)`; then `a^2 = saturate(a^2 + kernel)`. Defaults 0.15 and 0.2 are in `libs/filamat/include/filamat/MaterialBuilder.h`. https://github.com/google/filament
- [V] Filament DFG LUT (`libs/ibl/src/CubemapIBL.cpp`, `filament/src/DFG.h`): 128x128 RGB half, built offline with 1024 Hammersley samples. Row is `sqrt(linear roughness)`, column is NoV. `x = sum Fc V NoL VoH/NoH`, `y = sum V NoL VoH/NoH` (both times 4/N, Fc = (1-VoH)^5). Specular term = `mix(x, y, f0)`. `energyCompensation = 1 + f0 (1/y - 1)` (`surface_shading_lit.fs`).
- [V] Filament roughness floors: `MIN_PERCEPTUAL_ROUGHNESS` is 0.089 on mobile only, 0.045 on desktop (`surface_material.fs`). Diffuse is `baseColor (1 - metallic)` times Lambert, with no (1 - F) factor.
- [V] Karis 2013: `a = Roughness^2`; `Phi = 2 pi Xi.x`; `CosTheta = sqrt((1-Xi.y)/(1+(a*a-1) Xi.y))`; 1024 samples; `G_Vis = G VoH/(NoH NoV)`; `A += (1-Fc) G_Vis`, `B += Fc G_Vis`. https://cdn2.unrealengine.com/Resources/files/2013SiggraphPresentationsNotes-26915738.pdf
- [V] Vulkan: a binding with UPDATE_AFTER_BIND or UPDATE_UNUSED_WHILE_PENDING may be updated while a command buffer using it is pending (VUID-vkUpdateDescriptorSets-None-03047). https://raw.githubusercontent.com/KhronosGroup/Vulkan-Docs/main/chapters/descriptorsets.adoc
- [M] Lavapipe limits and features: not read. GitLab blocked automated fetches.

**For us**
- [A] Floor: 0.089 in section 1 is Filament's mobile value. We shade in fp32, so slice 14 floors perceptual roughness at 0.045, as Filament's desktop path, after specular AA.
- [A] Specular AA: Filament's form with 0.15 and 0.2, applied to `a^2` before the floor.
- [A] DFG table: 64 x 64 nodes of (x, y) as Filament defines them, built on the CPU at start-up by the BRDF mirror with Karis's loop (1024 samples), read bilinearly from a storage buffer. 32 x 32 left a 1.2% gain at n·v = 0.05 and roughness 0.089 in the furnace test; 64 x 64 passes it.
- [A] Diffuse: Lambert times `(1 - E)`, where `E` is the compensated specular albedo from the table. Filament has no such factor; ours keeps a white dielectric from returning more light than it receives at grazing angles. It is view-dependent, so only the single-scattering lobes are reciprocal.
- [A] Bindless: `NonUniformResourceIndex` on every material fetch, as one multi-draw mixes materials in a wave. Update-after-bind would let one set change while frames are in flight, but a descriptor a pending frame reads must not change under it; one set per frame slot, rewritten before that slot records, avoids the question. Capacity is clamped to the device's update-after-bind sampled-image limit, since lavapipe's was not read.

## Choices this drives

- **Model:** GGX, height-correlated Smith, Schlick, Lambert, Kulla-Conty compensation, specular AA (kappa and 0.15 variance), roughness floor 0.089 (0.045 since slice 14, section 8). Amend the Burley mention in [rendering.md](../design/rendering-scene.md#shading-presets) (Photoreal row) to Lambert, with a short ADR note.
- **Material:** 64-byte record in a bindless storage buffer; texture indices `uint16`; ORM BC7, normal BC5, height BC4; foliage flag, `doubleSided`, alpha mode, transmission colour inside the record. Wrap indices non-uniformly only on mixed draws.
- **Preset interface:** `IShadingModel` with `shade`, `ambient`, `shadow`; one linked variant per (preset x vertex kind x alpha mode) through link-time `extern struct`.
- **POM:** 8 to 32 steps by `N.V`, fade at mip 2 to 3, off beyond about 15 m, dominant triplanar axis only, no depth write.
- **Terrain seam:** body-fixed triplanar from a per-Node double-reduced centre plus a float body-fixed offset. Change to [terrain-rendering.md](../design/terrain-rendering.md#ground-textures): replace the face-axes sentence and the "seam along a face's edge" caveat, and update `TerrainDraw.TextureOrigin` to three components.
- **Tests:** furnace property test, seam property test, preset and POM goldens on lavapipe.
