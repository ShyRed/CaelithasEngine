# Forest review: grass, tree leaves and aliasing

Date: 2026-12-16. Legend as in [forest-review-terrain.md](forest-review-terrain.md): [V] fetched or read this session, [S] secondary or search summary, [M] memory, [calc] our arithmetic, [A] analysis. Overview and verdicts: [forest-review.md](forest-review.md). Earlier sources this file does not repeat: [small-flora.md](small-flora.md), [grass-rendering.md](grass-rendering.md), [flora-generators.md](flora-generators.md), [foliage-msaa-and-cards.md](foliage-msaa-and-cards.md), [impostors.md](impostors.md).

## 3. Dense grass and grass shadows

### Today

- [V] **Density is a Recipe value plus a reach setting, not an engine limit.**
  - Slice 23's grass layer has a 0.3 m hard core at density 1. That caps it near 1 / (π · 0.3²) ≈ 3.5 Clumps a square metre [calc].
  - A Clump has 16 blades (meadow, 80%) or 10 (flowers). So at most about 50 blades a square metre [calc].
  - On High, density is full to 15 m, then halves each time the distance doubles, to none past 100 m (`instances.slang`, around line 156). Survivors widen by up to 2.5×.
  - The Grass Detail Budgets are 96, 64, 32 and 12 triangles.
- [A] **Why it looks sparse.**
  - About 50 blades a square metre, in tufts kept 0.3 m apart, over a light soil texture, reads as planted tufts. A lawn has thousands of blades a square metre.
  - Doubling the grass costs triangles the 8M bar cannot spare: [grass-rendering.md](grass-rendering.md) estimates 4.2M triangles for 133,000 Clumps.
  - The cheap density is colour: the ground under grass should look like grass.
- [V] **Casting: none.** In `ModeShadow` the cull keeps only non-Scatter instances (`cull.slang`, lines 23 and 237), as slice 20 decided ([sun-shadows.md](../design/sun-shadows.md)).
- [V] **Receiving: done.**
  - Grass draws through `mesh.slang`, whose fragment lighting is `sunLight(view->shadow, …)` (line 317).
  - The Photoreal transmission is multiplied by the shadow's visibility (`photoreal.slang`, line 25).
  - GTAO applies, and the canopy map darkens ambient under trees (`ambient.slang`).
  - [A] In slice 23's forest shot, some blades stand lit over a shaded patch. That fits shade from low casters such as root flares, which blades outgrow, but we cannot tell without a shadow Debug View. Nothing in the code points to a receiving bug.
- [V] **Missing:** self-shadowing within the grass and contact shade at the roots. The blade's Wind Word lever already runs 0 at the root to 1 at the tip (`GrassGenerator.cs`), so a root gradient needs no new vertex data.

### How others do it

- [S] Ghost of Tsushima: no grass shadow-map pass. It uses screen-space shadows and dithered depth on raised terrain vertices. Blades are Bezier curves built in compute, at about 15 vertices near and 7 far. Distant tiles double in size at the same blade count. Source: a summary of Wohllaib, GDC 2021 (https://csarko.sh/research/grass-and-trail-realism; slides https://gdcvault.com/play/1027033). The slides themselves were not read.
- [S] Horizon Zero Dawn: vegetation casts through a cheaper, unmasked, unanimated caster mesh in the near cascades. Grass LODs are about 20 to 36, then 10 to 18 triangles. Grass gets its occlusion from a baked AO term in its translucency texture. Source: the same summary of Sanders, GDC 2018 (https://media.gdcvault.com/gdc2018/presentations/gilbert_sanders_between_tech_and.pdf, too large to fetch).
- [S] Unreal's Landscape grass varieties carry `bCastDynamicShadow` and `bCastContactShadow`, false in the Python constructor's defaults (https://dev.epicgames.com/documentation/en-us/unreal-engine/API/Runtime/Landscape/FGrassVariety). Contact shadows, a screen-space ray march, are off unless a light sets a length (https://dev.epicgames.com/documentation/unreal-engine/contact-shadows-in-unreal-engine).
- [V] Bend Studio's screen-space shadows add the fine detail shadow maps miss, with code published (https://www.bendstudio.com/blog/inside-bend-screen-space-shadows/). [S] It is reported to be under Apache-2.0; check the archive's licence. No cost figure was found.
- [S] No credible source found for Zelda or Far Cry 5 grass shadows.

### Recommendation

| Item | Verdict | Effort | Gain |
| --- | --- | --- | --- |
| Settle the grass density and reach the High preset ships, then measure with them | (a) | a decision | Measures what ships |
| Root darkening, ambient and sun times lerp(0.35, 1, lever) for Scatter grass, in the shader | (b) | 0.5 day | Blades sit in the ground; about zero cost |
| A grass-coloured terrain layer where the grass layer grows (a mask from the same Scatter rule) | (b) | 0.5 to 1 day | Most of "dense" for no triangles |
| Thin grass under the canopy (slice 23's deviation; needs the light mask) | (b) | 1 day | Forest floor reads right |
| Screen-space contact shadows for the sun (Bend's, or our own short ray march), with TAA | (b), the post-M3 rendering slice | 3 to 5 days | Grass and leaf contact shade. Cost unmeasured: budget 0.3 ms |
| Grass casting into cascade 0 through a cheap caster | (c), M8 quality presets | 2 days | Ultra only |

## 4. Trees with few leaves and bare limbs

### Today

- [V] **Leaf cards show one leaf each.**
  - Each Level 0 card is one two-sided quad showing one of four single leaves in a 2 × 2 atlas, 512 px per leaf (`TreeMesher.cs`, `AddCard`; `MaterialTemplates.cs`).
  - Card count follows the budget. Level 0 of a tree is 20,000 triangles, with tubes capped at 35%, which leaves about 6,500 cards [calc] (`DetailBudgets.cs`, `TreeMesher.cs` around line 120).
  - Card size follows the leaf area index: about 0.15 m a side for the broadleaf [calc].
- [V] **Coarser levels show giant single leaves.**
  - Levels 1 to 3 merge runs of Level 0 cards into fewer, larger cards. The leaf area is kept within 15% of Level 0.
  - But each merged card shows its first member's single-leaf cell, scaled up (`TreeMesher.Merge`, `card.Cell = first.Cell`).
- [V] **Leaves grow only near branch tips.** On space-colonised trees, leaves sit only where a limb is at most 4× the tip radius (`TreeMesher.Leafy`), so long limbs are bare.
- [calc] **Few trees are drawn at Level 0.** Level 0 holds above 0.5 of the screen height. For a 12 m tree at 1080p with a 60° vertical field of view, that is within about 21 m. Level 1 holds to about 42 m, Level 2 to 74 m, Level 3 to 112 m, and the Impostor beyond. So nearly every tree in view is merged cards of giant leaves. That is the 2000s look.
- [V] **Lighting.** There is no leaf AO: the Wind Word took the vertex colour slot ([foliage.md](../design/foliage.md)). Card normals are per card, biased out from the crown. Transmission exists. [m3-results-forest.md](../plans/m3-results-forest.md) already recorded "mostly bark, with sparse small leaves" and left the fix to slice 23.
- [A] **The budget is not the cause.** 20,000 triangles at Level 0 is in line with practice (below). The card content and where leaves may grow are the cause.

### How others do it

- [S] SpeedTree's documentation advises cluster textures, many leaves plus their twig on one card, over single-leaf cards. This gives the same fullness for far fewer triangles (https://docs.speedtree.com/doku.php?id=leaf_generator, search summary; the page refused the fetch).
- [S] An interview with an artist describes each SpeedTree LOD as a fixed share of the previous one: LOD1 2/3 of LOD0, then halving, then flat fakes (https://store.speedtree.com/talkin-trees-with-adrien-paguet-brunella/).
- [S] One vendor's example LOD0 tree has about 13,500 leaf triangles and 1,000 bark triangles (https://folimesh.com/blog/best-3d-tree-generators). This is low reliability. We found no shipped game's per-tree card counts.

### Recommendation: (a), minimum change

1. **Cluster atlas.** The leaf template draws each cell as a twig carrying 5 to 12 leaves (broadleaf and birch), or a needle spray (conifer). Coverage stays about 50% of the cell, so cut-out overdraw stays bounded.
2. **Card size from the cluster.** Size each card so the cluster's leaf area matches the site's share. That gives about 4 to 8× fewer, 0.4 to 0.6 m cards at Level 0, freeing budget for more sites.
3. **Merged cards use a denser cell.** Levels 1 to 3 pick a dense-cluster cell, not the first member's leaf.
4. **Leaves further down the limbs.** Widen `Leafy` to about 10× the tip radius, and let attraction points fill the inner crown.

- This is a Generator output change: tree Version 2 to 3, with the goldens and the Preview sheets refreshed in the same change, and a `!` commit.
- **Effort:** 2 to 3 session-days with Preview iteration.
- **Gain:** trees read as full at every level, and Level 0 triangles drop.
- **Risk:** cut-out fragments rise as the crowns fill. This is why it comes before the final measurement: sparse crowns flatter the foliage pass's 2.3 ms.
- **Defer:** (b) leaf AO from crown depth (needs a vertex byte beside the Wind Word) and bent card normals; (c, M8) species leaf shapes and fronds.

## 5. Pixelated trees and grass

### Causes found, in order of weight

1. [calc] **Sub-pixel leaves.** A 0.15 m leaf covers about 7 px at 20 m and 3 px at 50 m. Merged cards instead give a few large leaves at mid range. A forest of sub-pixel cut-out edges is beyond what 4 samples resolve.
2. [V] **The single-sample path dithers in screen space.**
   - With MSAA off, the slice 17 default, a cut-out's sharpened edge coverage is compared with interleaved gradient noise fixed in screen space, then discarded (`mesh.slang`, `ditherAt` and line 401).
   - With no TAA, nothing averages the noise. It shows as a fixed screen-door: the "pixelated" look.
   - Slice 23's MSAA-off forest shots show it on every far crown and on far grass. The 4× shots show it far less.
3. [V] **No temporal AA** (`gtao.slang`; [foliage.md](../design/foliage.md) lists TAA as not yet). Thin opaque grass blades alias geometrically with or without cut-outs.

**Ruled out** [V]: coverage-preserving mips exist (Castaño's, `TextureMips.Chain` with reference 0.5); there is no render scale; Detail Level dithers apply only inside the 10% Fade Band; Impostors switch at about 100 px tall; leaf textures are 512 px a leaf.

### How others do it

- [V] Wyman and McGuire: alpha-tested edges alias in texture space, so only post-process or temporal AA fixes them. Coarse mips thin alpha out. Hashed alpha is stable without MSAA and averages well under TAA (https://casual-effects.com/research/Wyman2017Hashed/Wyman2017Hashed.pdf).
- [S] Unreal 5 defaults to TSR, and before that TAA. MSAA is offered only with the forward renderer (https://dev.epicgames.com/documentation/unreal-engine/anti-aliasing-and-upscaling-in-unreal-engine).
- [M] Karis, "High Quality Temporal Supersampling", SIGGRAPH 2014 (https://advances.realtimerendering.com/s2014/): TAA is the shipped answer to foliage aliasing.
- Castaño's alpha mips and Golus's `fwidth` sharpening: see [foliage-msaa-and-cards.md](foliage-msaa-and-cards.md).

### Recommendation

| Item | Verdict | Effort | Gain |
| --- | --- | --- | --- |
| Cluster leaf cards (section 4): fewer sub-pixel edges | (a) | as section 4 | Most of the close-range pixelation |
| Pick High's AA for the budget run. MSAA 4× cost 2.3 ms p50 there, and its early-draw share should fall once terrain triangles shrink. Re-measure after the terrain fix, then choose. Record the remaining aliasing as known | (a) | a decision plus one run | An honest number |
| Single sample without TAA: threshold the sharpened coverage at 0.5 instead of the screen-space dither (one line in `meshFragmentMasked` and the caster) | (b) | 0.5 day | A stable, crisp edge instead of a screen-door; no cost |
| TAA with motion vectors (camera, instance and wind sway from the previous Frame's constants), a reactive mask for swaying cards, and history rejection | (b), the post-M3 rendering slice | 1.5 to 2 weeks | Resolves foliage, grass and specular aliasing for about 0.2 to 0.4 ms [M], and lets MSAA go. Then dithers and hashed alpha average out |
