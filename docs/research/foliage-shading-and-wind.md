# Foliage shading and wind research (CaelithasEngine) - 2026-12

Date: 2026-12-16. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source or search summary (named); [M] = from memory, re-verify; [calc] = our arithmetic; [A] = analysis.

Scope: M3 slice 17's leaf shading, wind motion and the shadows of moving foliage. The wind data layout (the 4-byte Wind Word) is settled in [flora-wind.md](flora-wind.md); caster levels and cascade caching in [forest-shadows.md](forest-shadows.md) and [forest-shadows-sources.md](forest-shadows-sources.md); the foliage material flag in [pbr-pom-and-presets.md](pbr-pom-and-presets.md#3-foliage). Alpha cards and MSAA are in [foliage-msaa-and-cards.md](foliage-msaa-and-cards.md). Not repeated here.

## 1. Two-sided leaves and translucency

**Findings**
- [V] Unreal's Two Sided Foliage model (an older UE4 mirror of `ShadingModels`, the official repo URL gave 404) adds a transmission term. The normal is negated against the light and wrapped by a fixed 0.5: `saturate((-N.L + 0.5) / 1.5^2)`, an energy-aware wrap. A GGX-shaped forward-scatter lobe is read at the angle between the view and the light's travel direction, with a fixed width. Transmission is wrap times lobe times the subsurface colour times light and shadow. https://raw.githubusercontent.com/raysjoshua/UnrealEngine/master/Engine/Shaders/ShadingModels.usf (the mirror gave the structure; constants confirmed by a search summary, https://zhuanlan.zhihu.com/p/605161372).
- [calc] If that lobe's argument is a squared width of 0.36, its peak is `1 / (pi * 0.36) = 0.88` and the wrap peaks at `1.5 / 2.25 = 0.67`. So the term is at most about 0.59 times the colour times the light: bounded by construction, and the colour is the only knob.
- [V] Crysis (GPU Gems 3 ch. 16): leaves are two-sided and alpha-tested. Translucency is computed per vertex from the normal-to-light and eye-to-light relation and multiplied by an artist thickness map. The back face takes a wrapped diffuse with a view-dependent blend, tinted by a back-diffuse colour. The front face is plain diffuse plus Phong. Baked AO (vertex alpha) is multiplied in last. https://developer.nvidia.com/gpugems/gpugems3/part-iii-rendering/chapter-16-vegetation-procedural-animation-and-shading-crysis
- [S] Ghost of Tsushima's grass writes a constant translucency and a constant AO to its G-buffer. The slides give no back-lighting formula. https://archive.thedatadungeon.com/ghost_of_tsushima_2020/documents/gdc_2021/gdc_2021_procedural_grass_in_got.pdf (search summary).
- [M] Barré-Brisebois and Bouchard (GDC 2011) bend the light vector by the normal, then `pow(saturate(dot(V, -(L + N * distortion))), power) * scale * thickness`. It has no wrap and no bound except the artist's scale. Not fetched; slides gave 404.
- [V] Filament's cloth model wraps diffuse as `saturate((n.l + w) / (1 + w)^2)` with `w = 0.5`, the same normalised wrap. Filament's subsurface model is a placeholder with no transmission. https://google.github.io/filament/Filament.md.html
- [M] glTF `doubleSided` says to shade a back face with the reversed normal. Slang exposes the face as `SV_IsFrontFace`. Not fetched.

**For us**
- [A] Flip `N` (and the tangent frame) when the face is a back face, then shade as usual. The back side then gets the normal front-lit diffuse and specular from its own side, so one path serves both faces.
- [A] Transmission uses the flipped `N`: `T = Tcol * wrap(-n.l) * lobe(-v.l) * light * shadow`. `wrap(x) = saturate((x + 0.5) / 2.25)` and `lobe` is a GGX D with a squared width near 0.36 divided by its peak, so it lies in 0 to 1. Inputs are `n, l, v` and one translucency colour; no thickness map in M3 (the AO and `Tcol` carry it).
- [A] Bound the energy at import: luminance of `Tcol` plus luminance of the albedo is at most 1. Real leaves reflect and transmit about equal small shares, so authored `Tcol` near the albedo hue and at or below it is safe.
- [A] Use the cascade shadow as is, as [pbr-pom-and-presets.md](pbr-pom-and-presets.md#3-foliage) says. Under the Anime preset the term feeds the thin-surface path, not a second lobe.

## 2. Specular occlusion for leaves

**Findings**
- [V] Filament's simple specular AO from visibility `v` is `saturate(pow(NoV + v, exp2(-16 r - 1)) - 1 + v)`. Rough surfaces return `v`; smooth ones lose less at normal incidence and more at grazing. Its cone variant needs a bent normal. https://raw.githubusercontent.com/google/filament/main/shaders/src/surface_ambient_occlusion.fs
- [S] The formula is Lagarde and de Rousiers 2014 ("Moving Frostbite to PBR"); the roughness convention (perceptual or squared) differs between ports. The EA page for the slides gave 404. https://seblagarde.wordpress.com/2015/07/14/siggraph-2014-moving-frostbite-to-physically-based-rendering/
- [V] Crysis keeps AO in the vertex alpha, baked, and applies it last (section 1 URL). Our Wind Word is the colour channel; AO is in the other 4 bytes ([flora-wind.md](flora-wind.md#5-the-wind-word-as-built-slice-7)).

**For us**
- [A] Apply Lagarde's term to the specular IBL and sky-ambient only, with the vertex or baked AO as `v`, and clamp `r` to at least 0.3 for leaves. Leaves are rough, so the term mostly equals `v`; it costs a `pow`.
- [A] Check the roughness convention against our BRDF's `perceptualRoughness` in a unit test of the formula's two end cases (`r = 1` returns `v`).

## 3. Wind from per-vertex weights

**Findings**
- [V] Crysis main bend: a per-instance wind vector, scaled by height, with each vertex pushed back onto a sphere about the mesh centre. This keeps the bend bounded and stops stretching. https://developer.nvidia.com/gpugems/gpugems3/part-iii-rendering/chapter-16-vegetation-procedural-animation-and-shading-crysis
- [V] Detail bend: edge flutter in the plane of the vertex normal, whole-leaf bob along the up axis, and a per-leaf phase. Phase comes from world position, branch and vertex. Same URL.
- [V] Motion stays continuous and bounded because triangle waves, four of them, are smoothed by a cubic. They replace sines for cost. Same URL.
- [S] Unreal's `Max World Position Offset Displacement` clamps the offset and grows culling bounds by it; zero means no clamp and no growth. Foliage with a value near 100 once culled wrongly, and updating an instance's transform once skipped the growth. https://issues.unrealengine.com/issue/UE-219233 and https://issues.unrealengine.com/issue/UE-297159 (search summaries).
- [V] Unreal's virtual shadow maps docs say wind (WPO) invalidates cached pages ([forest-shadows.md](forest-shadows.md#4-foliage-casters)).

**For us**
- [A] One Slang module `WindDisplace(position, windWord, instance, time, wind)` shared by the main, depth and shadow vertex shaders. It is a pure function, which makes the CPU mirror property test possible: `|displacement| <= MaxWindDisplacement` for every input and time, and no jump between nearby times.
- [A] Main bend: `p += windDir * strength * stiffness * h^2`, then rescale the vertex to its distance from the mesh centre, as Crysis does. Branch: `lever^2 * sin(phase)`. Flutter: edge offset times the Wind Word's flutter byte. Every term is a product of bounded factors, so the sum is bounded by the sum of its amplitudes.
- [A] Gusts are a sum of 2 to 3 sines with incommensurate rates of one common period `T`; per-instance phase is the position hash. Time is wrapped on the CPU as `t mod T` in double, and rates are whole multiples of `2 pi / T`, so the wrap is seamless. A raw `float` time loses sub-frame resolution after many hours.
- [A] Bounding spheres: the length-preserving main bend keeps every vertex on its sphere about the centre, so it needs no growth. Pad the radius by the other amplitudes: `r' = r + scale * (branchAmp + flutterAmp)`. Our starting values: branch 0.25 m times `size`, flutter 0.1 m; then measure with the CPU mirror. Store the pad per material as `MaxWindDisplacement`, and apply it in the frustum and the Hi-Z test.
- [A] Do not clamp to hide a wrong bound: the mirror test is the authority, as Unreal's bugs above show for transform updates (pad on every instance update, not only on creation).

## 4. Shadows of animated foliage

**Findings**
- [V] Horizon Zero Dawn's cascade 0 and 1 caster is animated and alpha-tested; its cheaper S2 caster is neither ([forest-shadows-sources.md](forest-shadows-sources.md#3-foliage-and-alpha-tested-casters)).
- [V] Unreal reuses cached cascade depth, and wind (WPO) invalidates cached pages ([forest-shadows.md](forest-shadows.md#4-foliage-casters), [forest-shadows-sources.md](forest-shadows-sources.md#4-cached-and-rarely-updated-far-cascades)).
- [A] If a cascade is rendered with a different time than the main pass, a receiver sits up to `MaxWindDisplacement` from its caster, so a leaf shadows or lights itself wrongly (acne or swimming).

**For us**
- [A] Cascades 0 and 1 run the same `WindDisplace` with the same frame time, so caster and receiver agree exactly; alpha test with the same cutoff as the main pass (hard discard, no A2C: shadow maps are single-sample).
- [A] Cascades 2 and 3 cache the rest pose ([forest-shadows.md](forest-shadows.md#4-foliage-casters)). The mismatch is bounded by `MaxWindDisplacement`; it is hidden when that is below the cascade's normal-offset of 1.5 texels. Check this in the golden scene; if a texel of cascade 2 is smaller than 0.3 m, widen the normal offset rather than animate.
- [A] Level 3 casters are opaque hulls; they take the main bend only, so a far tree's shadow sways slightly less than its crown. Accepted.

## Choices this drives

- **Transmission:** `T = Tcol * wrap(-n.l) * lobe(-v.l) * light * shadow`, with the normal flipped on back faces. `wrap(x) = saturate((x + 0.5) / 2.25)`, lobe a GGX peak-normalised to 1. Inputs `n, l, v, Tcol`. Import checks `lum(Tcol) + lum(albedo) <= 1`. A material flag, not a Preset.
- **Specular AO:** Lagarde's simple term from vertex AO, on ambient specular only.
- **Wind:** one shared Slang `WindDisplace`; Crysis main bend with length preservation; sum-of-sines gusts on one period `T` wrapped in double on the CPU; the CPU mirror test asserts the bound and the continuity.
- **Culling:** pad each foliage sphere by `scale * MaxWindDisplacement` (starting 0.35 m); the main bend needs none.
- **Shadows:** cascades 0 and 1 animated with the main pass's time and a hard alpha test; cascades 2 and 3 rest pose; Level 3 main bend only.
- **Not fetched:** Epic's official `ShadingModels.ush` (404, mirror used), SpeedTree docs (403, [flora-wind.md](flora-wind.md)), the Frostbite and GDC 2011 slides (404), Ghost of Tsushima's formulas (not in the slides).
