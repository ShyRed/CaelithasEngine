# Procedural human research (CaelithasEngine)

Legend: [V] checked against the linked page or search summary this session. [M] from memory or a secondary source, verify before relying on it. "inferred" = our reading, not published by the owner.

Question: what does it take to ship male and female humans from a large slider/preset editor (Aion 2 class), as a **Generator** of a **Recipe**? Fits `docs/design/procedural.md` (creature Generator), `animation.md` (`VisemeTrack`, shared `Skeleton`), and ADR 0006. Age range, fantasy races, skeleton extensions and content policy: [human-variation-and-content.md](human-variation-and-content.md). Draft decision: [ADR 0026](../adr/0026-human-generator.md).

## 1. How Aion 2 and comparable editors work
**Findings**
- Aion 2 (NCSoft): store copy claims 200+ options; tabs are presets, Face, Hair, Style, Body Shape; presets are fully editable; face is far more granular than body; looks can be shared as downloadable "styles"; later patches added tattoos, moles, separate head/body skin gloss [V, community guides citing NC]: https://aion2guide.org/guides/aion-2-character-creation/ , https://timesaver.gg/blog/aion-2-customization
- NCSoft has published no technique for Aion 2 (bones vs morphs, skeleton sharing). No NDC/GDC talk or NC patent found [V, negative result by search].
- Research on game character auto-creation states most RPG faces use bone-driven face models, not morphable meshes; the parameters are bone transforms [V, search summary of paper]: https://arxiv.org/pdf/2008.07132 . Asian MMO editors (Blade & Soul, Black Desert) are plausibly the same, but Pearl Abyss and NC gave no technical talk we could find [V negative]; a hobbyist clone describes bone scale/translate [M, not authoritative].
- Sims 4 CAS: IGN preview says a template changes the Sim's bone structure; modders make morph-based sliders and bone-based height sliders, so it is a hybrid [V, secondary]: https://simscommunity.info/2018/07/10/learning-your-tools-the-sims-4-morphmaker/2/ . No Maxis talk found.
- Baldur's Gate 3: no face sliders, preset heads plus attachments; Larian says so [V]: https://80.lv/articles/larian-explained-why-there-are-no-face-sliders-in-baldur-s-gate-3 . Cyberpunk 2077: no CDPR talk found; a fan mod reportedly exposes about 400 bone sliders, which would show a bone-editable shared rig, not CDPR's method [M, no link kept].
- MetaHuman: DNA files describe a joint rig with blend shapes, RBF-driven corrective joints and "Behavior" mapping controls to joints/shapes; the body has 44 driver joints, 72 RBF solvers, about 234 corrective joints; the head about 870 joints and 263 controls [V, secondary]: https://github.com/EpicGames/MetaHuman-DNA-Calibration
- EA patent (2005): morph targets for face/body plus skeleton scaling for physique, i.e. the hybrid is old prior art [V]: https://patents.google.com/patent/US20050026685
- Inferred (not published): every editor listed keeps one shared skeleton topology, so clips retarget by bone-length ratios. Aion 2 likely uses bone sliders for proportions and faces, plus a few morphs for muscle and fat.

**Recommendation**: copy the hybrid, not the numbers: bone-driven proportions and face (cheap, animation-safe), morph targets only where bones cannot reach (muscle, fat, lips, brows).

## 2. Technique options and licences
**Findings**
- Blend shapes over a base mesh with correctives: MakeHuman keeps vertex and face count constant across all shapes (targets only move positions); about 1258 targets in 249 modifiers in one derivative [V, secondary]: https://static.makehumancommunity.org/about/concepts/basemesh.html , http://www.makehumancommunity.org/wiki/Technical_notes_on_MakeHuman
- Bone sliders: scale/translate of joints; skinning follows for free; limited fine shape; GPU cost is zero beyond skinning. Same family as MetaHuman joints [V, see section 1].
- SMPL/SMPL-X, STAR: non-commercial only; commercial licence via Max-Planck/Meshcapade. **Not usable** [V]: https://smpl.is.tue.mpg.de/modellicense.html , https://star.is.tue.mpg.de/license.html
- FLAME head: only "FLAME 2023 Open" is CC BY 4.0 and allows commercial use (attribution); older versions are non-commercial. Head only, no body, 3DMM from scans [V]: https://flame.is.tue.mpg.de/modellicense.html
- MakeHuman: app code AGPL; "all core assets" (base mesh, targets, clothes, skins) CC0; exported models CC0, usable in closed-source commercial games; third-party community assets keep their own licence, some CC-BY [V]: https://static.makehumancommunity.org/about/license.html , https://static.makehumancommunity.org/makehuman/faq/can_i_sell_models_created_with_makehuman.html . The licence page does not itemise the base mesh and targets; the FAQs and a forum licence rewrite say they are CC0 [V, secondary]: http://www.makehumancommunity.org/forum/viewtopic.php?t=18707
- MPFB2 (Blender add-on): code GPL, core assets CC0, characters usable in closed-source games; do not ship the add-on [V]: https://static.makehumancommunity.org/mpfb/faq/use_in_closed_source.html . MB-Lab: AGPL, output status unclear, avoid [M]: https://en.wikipedia.org/wiki/MB-Lab
- Blender Studio Human Base Meshes bundle (17 meshes, stylised and realistic, male and female): CC0 per Blender [V, summary]: https://www.blender.org/download/demo-files/ , https://www.cgchannel.com/2023/06/download-blender-studios-free-human-base-meshes/ . Static sculpting bases: no rig, no targets, mixed topology.
- MetaHuman: since UE 5.6 covered by the UE EULA; usable in other engines, no royalty for non-UE runtime, seat licence above 1M USD revenue, cannot be created outside Unreal [V, secondary]: https://www.cgchannel.com/2025/06/you-can-now-sell-metahumans-or-use-them-in-unity-or-godot/ . The DNA Calibration licence ties characters to Unreal and Epic-designated products; a studio blog contradicts the cross-engine claim [V]: https://raw.githubusercontent.com/EpicGames/MetaHuman-DNA-Calibration/main/LICENSE . Runtime customisation outside Unreal is not allowed in any reading we found. **Not usable** for an editor-in-game product; unverified EULA page (403) [M].
- Reallusion Character Creator: exporting finished characters to engines is allowed, but the EULA lists in-game character creation/generation using its content as restricted (enterprise licence only); pre-made clothing swaps are fine [V, forum plus search summary]: https://www.reallusion.com/Content/EULA/AP/EULA_AP.htm , https://forum.reallusion.com/506573/EULA-Question-InGame-Character-Creation-Mass-Distribution-License . **Not usable** for a slider editor.
- glTF 2.0: morph targets are per-primitive attribute deltas (POSITION, NORMAL, TANGENT); targets may also morph TEXCOORD_n and COLOR_n; count unbounded, clients SHOULD support at least eight morphed attributes and may drop low-weight targets; sparse accessors store few displaced vertices and are the intended compact form [V]: https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html
- `KHR_mesh_quantization` allows byte/short (normalized) morph POSITION deltas, normals/tangents normalized only; shares the base dequantisation transform [V]: https://github.com/KhronosGroup/glTF/blob/main/extensions/2.0/Khronos/KHR_mesh_quantization/README.md . Hundreds of targets exceed what glTF viewers handle, so glTF carries the baked result or a morph library, not a live editor [inferred].

**Recommendation**: base on MakeHuman/MPFB2 CC0 assets (or an own-authored base mesh); never SMPL, STAR, older FLAME, MB-Lab, Character Creator, MetaHuman. Verify the CC0 statement per target file before import and record **Provenance**.

## 3. Runtime cost and engineering
**Findings**
- Bone sliders cost nothing at runtime: bake rest-pose bone offsets/scales into the `Skeleton` (inferred). Animation must scale translation tracks by bone-length ratio to retarget (inferred from `animation.md`, which has no retarget today).
- Morph application options: (1) bake once at spawn on CPU into a static skinned mesh (one buffer per character; no per-frame cost; memory is a full vertex set); (2) live GPU compute pass over sparse deltas before skinning (needed for faces driven by `VisemeTrack`; cost scales with active targets, not total). Use baking for body and compute only for the few expression targets [inferred].
- Memory example (calc, ours): a 13.4k-vertex MakeHuman body at about 44 B/vertex (32 B of position, normal, tangent, UV plus 12 B of joint indices and weights) is about 590 KB per baked character; 100 unique visible characters is about 59 MB before Detail Levels. Shared base buffers plus per-character delta are not worth it beyond a few morphs; bake and use the **Asset Cache** keyed by Recipe hash [calc].
- Detail Levels: MakeHuman keeps topology fixed under morphs, so Detail Levels must be generated from the base mesh once, with their own vertex mapping to the base so the same sparse deltas apply (decimate once offline, carry index mapping) [inferred]. Far Detail Levels also drop facial bones (fits `procedural.md`: fewer bones far away). Crowd **Impostor**: render from the baked mesh at the Recipe; variety through tint and a handful of silhouettes [inferred].
- Determinism (ADR 0006): a `HumanRecipe` is `(Seed, sex/base, slider vector)`; Seed expands to sliders with SplitMix64 and exact maths; CPU bake sums deltas in a fixed order with the restricted arithmetic, so mesh, skeleton, hitboxes and colliders match on the **Authority** and clients. GPU-only morphs (expressions) are visual and may use normal maths. Any change to the base data bumps the Generator version [inferred from `procedural.md`].

**Recommendation**: slider vector is the single source of truth; CPU bake with exact maths for anything that touches colliders or hitbox poses; GPU compute only for expression targets, later.

## 4. The rest of a character
**Findings**
- Clothing: MakeHuman proxies map each garment vertex to 3 base-mesh vertices, so garments follow every body target and inherit skin weights; this is cheap (one weighted sum per vertex) and ports directly [V]: https://static.makehumancommunity.org/assets/creatingassets/makeclothes/introduction.html , https://deepwiki.com/makehumancommunity/makehuman/4.1-proxy-system . Garments also carry a delete-vertices mask to hide body under clothes [V]. Cloth simulation is a non-goal.
- Cage/wrap deformers and shrinkwrap are alternatives; they need no base-mesh topology match but cost more to author and bake [M].
- Hair: cards plus alpha-tested textures; strands are a non-goal. Hair as proxy meshes follows the head via the same mapping [V, MakeHuman proxies include hair].
- Skin: tone as a parameterised tint plus a few authored detail maps; gloss and eye/teeth/tongue as separate materials. Aion 2 exposes head and body gloss separately [V, see section 1].
- Compact blob: slider vector as bytes (one per slider, 0..255 maps to range) with palette indices for colours; 200 sliders is about 200 B, or a starting Recipe id plus deltas for networking (sizes refined in [character-data-versioning.md](character-data-versioning.md)); symmetry is stored once (left/right mirrored slider unless "asym" flag) [inferred]. Aion 2 stores integer slider values [V, fan tool note in first source].

**Recommendation**: use proxy fitting for garments, hair cards on the same mapping, 1 byte per slider blob with starting Recipe + delta encoding.

## 5. Build versus integrate
**Findings**
- (a) Extend the creature Generator with a humanoid body plan. Pro: reuse rig, gait, IK. Con: SDF-from-skeleton gives blobby people, no editor-quality faces; wrong tool for hands, faces, clothing fit. Effort L, quality risk high. Licence: clean.
- (b) Dedicated `HumanGenerator`: CC0 base mesh and targets (MakeHuman), bone sliders plus baked morphs, proxy clothes, body and face starting Recipes. Effort XL; licence clean given CC0 verification; reuses `Skeleton`, `Pose`, IK, glTF import, GPU skinning.
- (c) External authoring (MPFB2 export to glTF) plus a runtime morph layer: ship pre-baked characters and a limited morph library. Effort M-L; same licence story as (b); lowest risk to ship, but not a "huge variation" editor and loses determinism from Seed unless the library is ours.
- (d) Others: Meshcapade commercial SMPL licence (cost and licence terms unknown, avoid for MIT repo) [V]; FLAME 2023 Open for heads only (CC BY, scan-based, mixed quality) [V]; own base mesh authored from Blender CC0 bases (full control, sculpting effort).

**Recommendation**: (c) first as a stopgap, then (b) built on (c)'s data. Reject (a) for people, keep it for monsters.

## Recommendation for CaelithasEngine
- **Option**: (b), with (c) as its content pipeline. Own the base mesh (MakeHuman/MPFB2 CC0 or a Blender CC0 base re-topologised), keep a hybrid: bone proportions + baked morphs.
- **Why**: only route with a clean licence and a real editor; every commercial full-body statistical model is non-commercial.
- **Phases**: P1 import one CC0 base male/female with skeleton and 30 targets, CPU bake, `Skeleton` retarget by bone ratio (Procedural, Animation). P2 proxy clothes, hair cards, skin tint, `HumanRecipe` and Seed expansion, golden tests (Procedural). P3 Detail Levels and Impostors for crowds (Procedural, Rendering). P4 editor UI, starting Recipes and blob codec (UI, Networking). P5 live expression morphs with `VisemeTrack` via GPU compute (Rendering, Animation).
- **Milestone**: P1-P2 after M4 skeletal animation, finishing before M7 townsfolk (which needs unique villagers); P3 with M7 crowds; P4-P5 post-M7 unless a game needs an editor earlier.
- **Spikes**: verify CC0 of base mesh and 30 chosen targets file by file; measure bake time and memory for 100 characters; test one clip retargeted over 3 body shapes (foot sliding); check face bones against the 128-bone character default in `animation.md`; test determinism of the bake across Windows and Linux; decide exporting morph library as glTF sparse targets or a custom blob in the Asset Cache.

## Sources
- https://aion2guide.org/guides/aion-2-character-creation/
- https://timesaver.gg/blog/aion-2-customization
- https://arxiv.org/pdf/2008.07132
- https://patents.google.com/patent/US20050026685
- https://simscommunity.info/2018/07/10/learning-your-tools-the-sims-4-morphmaker/2/
- https://80.lv/articles/larian-explained-why-there-are-no-face-sliders-in-baldur-s-gate-3
- https://github.com/EpicGames/MetaHuman-DNA-Calibration
- https://raw.githubusercontent.com/EpicGames/MetaHuman-DNA-Calibration/main/LICENSE
- https://www.cgchannel.com/2025/06/you-can-now-sell-metahumans-or-use-them-in-unity-or-godot/
- https://smpl.is.tue.mpg.de/modellicense.html
- https://star.is.tue.mpg.de/license.html
- https://flame.is.tue.mpg.de/modellicense.html
- https://static.makehumancommunity.org/about/license.html
- https://static.makehumancommunity.org/makehuman/faq/can_i_sell_models_created_with_makehuman.html
- https://static.makehumancommunity.org/mpfb/faq/use_in_closed_source.html
- https://static.makehumancommunity.org/about/concepts/basemesh.html
- https://static.makehumancommunity.org/assets/creatingassets/makeclothes/introduction.html
- https://www.blender.org/download/demo-files/
- https://www.reallusion.com/Content/EULA/AP/EULA_AP.htm
- https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html
- https://github.com/KhronosGroup/glTF/blob/main/extensions/2.0/Khronos/KHR_mesh_quantization/README.md
