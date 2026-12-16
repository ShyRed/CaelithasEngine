# Humanoid rig and facial standards research (CaelithasEngine)

Legend: [V] checked against the linked page or search summary this session. [M] from memory or a secondary source, verify before relying on it. "inferred" = our reading, not published by the owner.

Follows [procedural-humans.md](procedural-humans.md) and [human-variation-and-content.md](human-variation-and-content.md). Question: should the human **Generator**'s skeleton and face follow an existing standard, so imported characters, motion capture, lip-sync and facial animation work without custom retargeting? Feeds [animation.md](../design/animation.md) and the draft [ADR 0026](../adr/0026-human-generator.md).

## 1. VRM 1.0 (glTF extensions)
**Findings**
- Required humanoid bones are 15: hips, spine, head, and both sides of upper leg, lower leg, foot, upper arm, lower arm, hand. Optional: chest, upperChest, neck, eyes, jaw, toes, shoulders and all finger bones. Names are unique, scale must be positive, and a non-humanoid node may sit between two humanoid bones (for example a twist bone) [V]: https://raw.githubusercontent.com/vrm-c/vrm-specification/master/specification/VRMC_vrm-1.0/humanoid.md
- The humanoid page does not state a rest pose or axes. The common reading (T-pose, facing +Z in VRM 1.0, which flips VRM 0.x) is [M]. The model moves by its scene root, not the hips [V]: https://raw.githubusercontent.com/vrm-c/vrm-specification/master/specification/VRMC_vrm-1.0/README.md
- Expressions are 18 optional presets: happy, angry, sad, relaxed, surprised; aa, ih, ou, ee, oh; blink, blinkLeft, blinkRight; lookUp, lookDown, lookLeft, lookRight; neutral. Binds are morph target, material colour or texture transform. Override flags (none, block, blend) let a mouth, blink or gaze expression damp others [V]: https://raw.githubusercontent.com/vrm-c/vrm-specification/master/specification/VRMC_vrm-1.0/expressions.md
- Look-at works by eye bones or by the four look expressions, with range maps in degrees and an eye offset from the head bone [V]: https://raw.githubusercontent.com/vrm-c/vrm-specification/master/specification/VRMC_vrm-1.0/lookAt.md
- `VRMC_springBone`: Verlet chains with stiffness, drag, gravity, hit radius, sphere and capsule colliders in groups, optional centre node. `VRMC_node_constraint`: roll, aim and rotation constraints with a weight, in dependency order. Both are marked complete [V]: https://raw.githubusercontent.com/vrm-c/vrm-specification/master/specification/VRMC_springBone-1.0/README.md , https://raw.githubusercontent.com/vrm-c/vrm-specification/master/specification/VRMC_node_constraint-1.0/README.md
- Update order is look-at, expressions, constraints, spring bones; VRM carries no animations [V, VRMC_vrm README].
- Adoption: VRoid Studio, VTuber tools, social VR [M]. "Perfect Sync" adds the 52 ARKit shapes as VRM expressions [V]: https://www.animaze.us/manual/vrmavatar/vrmanimations
- **Licence**: UniVRM is MIT [V]: https://github.com/vrm-c/UniVRM . The specification repository has no LICENSE file and no licence in its GitHub metadata [V, GitHub API]. Spec text is public and implementable, but clear terms are unconfirmed, so ask the VRM Consortium or check before copying prose. Each VRM model carries its own `meta` licence fields (avatar permission, commercial use) [M]; sample models are not covered by UniVRM's MIT [V, UniVRM page names no sample terms].

**Recommendation**: use VRM's humanoid bone list as the engine's semantic bone map, and its expression and look-at model as the shape of our facial API. Do not require `.vrm` files; read `VRMC_vrm` from glTF through BRUTAL Gltf as optional data. Write our own mapping table and prose (no copy of spec text).

## 2. Facial standards
**Findings**
- FACS (Ekman and Friesen, 1978) is a coding of facial muscle actions into Action Units. The manual is copyrighted and sold by the Paul Ekman Group [M]: https://www.paulekman.com/facial-action-coding-system/ . AU numbers and names are widely reproduced in papers and tools [V]. Whether software may use them without a licence is unstated anywhere I found. Treat the manual as not shippable and AU numbering as reference only [inferred].
- ARKit defines 52 blend shape coefficients in the ARFaceAnchor API: brows 5, cheeks 3, eyes 14, jaw 4, mouth 23, nose 2, tongue 1, each 0 to 1 [M, Apple page did not load; counts match several secondary lists]: https://developer.apple.com/documentation/arkit/arfaceanchor/blendshapelocation . The names are used across Unreal Live Link, Character Creator, Blender importers, VRM Perfect Sync and VTuber tools, and exact case-sensitive names are what makes curves portable [V]: https://github.com/shun126/livelinkface_arkit_receiver . **Licence**: no statement of terms on using the names outside Apple platforms was found [V, absence]. They are short functional identifiers used industry-wide, so using the names is low risk, but do not copy Apple's descriptions or images, and ship our own shapes [inferred, not legal advice].
- MPEG-4 Face Animation: 68 FAPs (2 high-level viseme and expression, 66 low-level), normalised by face-size units (FAPU) so one stream drives any face, with 84 feature points [V]: https://visagetechnologies.com/uploads/2012/08/MPEG-4FBAOverview.pdf . The FAPU idea (express motion in face-relative units) is the useful part; the format is dated and tied to its patent and licensing history [M].
- Meta/Oculus lip-sync defines 15 visemes: sil, PP, FF, TH, DD, kk, CH, SS, nn, RR, aa, E, I, O, U [V]: https://developers.meta.com/horizon/documentation/unity/audio-ovrlipsync-viseme-reference/ . Our planned 8 visemes in `VisemeTrack` can be a strict reduction of these 15 (inferred mapping to exactly 8: sil; PP; FF; TH+DD+nn+RR; kk+CH+SS; aa; E+I; O+U). Meta's SDK licence is separate [M]; the viseme names and phoneme groups are a common convention, so only the names are reused.
- VRM lip-sync presets aa, ih, ou, ee, oh are 5 vowel shapes, procedural, from microphone or text [V, VRM expressions page]. They cover the vowel half of the 15.
- MetaHuman face controls are for comparison only. The MetaHuman licence limits use to Unreal Engine [M]: https://www.metahuman.com/en-US/license . Not usable here.

**Recommendation**: expose the face as named weights in ARKit's 52 names (our own shapes), plus 8 visemes, plus VRM's 5 emotions as presets composed from those weights. FACS is background only.

## 3. Body skeleton conventions and animation libraries
**Findings**
- MakeHuman's `default.mhskel` has 163 bones, licence CC0 stated in the file (c) Data Collection AB, Palmius, Hauquier [V]: https://github.com/makehumancommunity/makehuman/blob/master/makehuman/data/rigs/default.mhskel . Counted: 59 below the head bone (eyes, jaw, tongue, face), 38 finger bones including metacarpals, and 28 toe bones [V, parsed by two reviews]. The "game engine" (about 53 bones, UE-style names, pelvis as root), "CMU MB" (31) and Mixamo-style rigs are MPFB2 rig definitions, not in the MakeHuman repository's `rigs` folder [V, folder lists only default]; counts are [M]: https://deepwiki.com/makehumancommunity/mpfb2/2.3-rigging-system . MPFB2 code is GPL [M], so only data is usable, and each rig's licence must be checked before import.
- Mixamo: free for commercial use, no fees and no attribution needed, but you may not redistribute raw characters or animations as the product (asset packs, stock sites; DLC inside a game is reported as allowed) and may not train machine-learning models on them [M, forum post and secondary summaries]: https://community.adobe.com/questions-696/mixamo-faq-licensing-royalties-ownership-eula-and-tos-589400 . Adobe's live page was not reachable in one summary [V]. **Licence**: usable baked into a shipped game, not allowed in this public repository (it would redistribute raw files), and the ML clause bars model training. Treat as unsafe for the repo.
- CMU mocap: the site says free for all uses, may be included in commercial products, but may not be resold directly even converted [V]: https://mocap.cs.cmu.edu/ . This is a custom licence, not CC0. Redistributing converted clips inside an MIT repository is arguably "resale or distribution of the data", so keep it out of the repo and as a user-supplied import [inferred].
- Quaternius Universal Animation Library 1 and 2: CC0, 120+ and 130+ clips, one universal humanoid rig for Unreal, Unity and Godot, GLB/FBX/Blend; the free tier is a 45-clip subset and the full set is paid; commit only the free tier, even though paid packs are CC0 too [V]: https://quaternius.com/packs/universalanimationlibrary.html , https://opengameart.org/content/universal-animation-library . **Licence**: CC0, compatible, and its rig is the best candidate for a name-bound bone map [inferred]. Verify each file's licence text and record **Provenance**.
- Unreal Mannequin and Unity Humanoid are conventions, not data licences. Rokoko and other libraries were not checked.

**Recommendation**: ship only CC0 clips (Quaternius, our own) in the repository; Mixamo and CMU stay user-side imports with a documented mapping and no repository copies.

## 4. Retargeting
**Findings**
- Unity Humanoid retargets in two phases: import converts a clip into normalised muscle space (up to 47 values, a humanoid with centre of mass at height 1 in T-stance), and runtime applies it to another avatar. Hands and feet can still land differently with proportions, and there is no twist redistribution [V]: https://docs.unity3d.com/6000.3/Documentation/Manual/MuscleDefinitions.html , https://unity.com/blog/engine-platform/mecanim-humanoids . Our minimal form (inferred): store local rotations in the semantic bone space, skip muscle limits.
- Unreal's IK Retargeter works on a chosen retarget pose, scales pelvis motion horizontally and vertically, and can drive hand and foot goals by IK. The older skeleton-based scheme has three translation modes: Animation, Skeleton, AnimationScaled (scaled by bone-length ratio) [V]: https://dev.epicgames.com/documentation/unreal-engine/retargeting-operation-stack-in-unreal-engine-5-8 , https://dev.epicgames.com/documentation/unreal-engine/animation-retargeting-in-unreal-engine
- A minimal retargeter needs (inferred from the above): (1) align rest poses, so local rotations mean the same on both skeletons (the largest source of error); (2) copy rotations per mapped bone; (3) scale only hips translation by the leg-length ratio, and root motion by the same ratio; (4) end-effector fix-up: two-bone IK on feet and hands to the source's target positions, which the planned `GaitDriver` and foot IK in animation.md already cover; (5) a twist-bone policy.
- Classic paper: Gleicher, "Retargetting motion to new characters", SIGGRAPH 1998 [M, not opened].

**Recommendation**: one retargeter, rotations plus ratio-scaled hips, then existing IK.

## 5. Facial rig choice
**Findings**
- Bones are cheap and combine with sliders (joint sliders already move them), but they shape wrinkles and lip contact poorly. Blend shapes give exact authored shapes and map to ARKit and VRM but cost memory and time per active shape.
- Budget (inferred): the default skeleton has 163 bones, so it already exceeds animation.md's 128-bone character default. About 59 are face bones. VRM's 55 humanoid bones (fingers, eyes and jaw included), about 10 twist and helper bones and about 15 more face bones (tongue, brows, lip corners) fit near 80, leaving headroom.
- GPU cost (inferred): 52 shapes on a face region of roughly 3 to 4k of the 19k vertices, stored sparse (index plus a 3-float delta, 16 bytes), is about 3.3 MB per base mesh, so per-character copies are unaffordable (100 characters would need about 330 MB). Only the 10 to 15 active shapes need a compute pass, folded into the existing skinning compute with 4 weights.
- Expression transfer to slider-deformed faces: if a sculpted delta is applied on top of a face whose sliders moved the vertices, the delta lands in the wrong place or scale. Two techniques are documented. Deformation transfer (Sumner and Popovic, SIGGRAPH 2004) maps per-triangle deformation gradients from the base face onto the target by least squares, and it needs the same topology, which we have [V]: https://dl.acm.org/doi/10.1145/1015706.1015736 . The cheaper form is delta transfer with per-region scale and a local frame: express each delta in the vertex's tangent frame and scale by the local edge-length ratio, so bone-driven and morph-driven slider changes follow [inferred].
- Because all variants share the base topology and tangent frames can be computed in the bake, the transfer is deterministic and fits ADR 0006 [inferred]. Store base deltas once; transfer them at run time in the morph compute pass from per-character vertex frames, or bake per character only at the Full Detail Level, quantised [inferred].

**Recommendation**: both. Bones for jaw, eyes, tongue and a few gross controls; blend shapes for the 52 expression set and visemes; delta transfer from shared base deltas, not per-character copies.

## Recommendation for CaelithasEngine
1. **Internal skeleton**: one human game skeleton of about 80 bones, with a named VRM humanoid mapping table (15 required, optional bones filled where present). Bone names follow our own convention; the table maps both VRM names and Quaternius names. No standard requires renaming, so keep MakeHuman's CC0 weights as the source and rebind in the bake.
2. **Rest pose**: define T-pose (arms along the x axis), +Z forward matching glTF, in animation.md. Verify VRM 1.0's convention in a spike before fixing it.
3. **Expressions**: ARKit-named 52 shapes (own sculpts, CC0 or authored), VRM's 18 presets as compositions, 8 visemes as a reduction of Meta's 15, one `Expression` weights array driven by look-at, blink, speech and Montages.
4. **Bone budget**: keep 128 for characters. Do not ship the 163-bone default; fingers, eyes, jaw and the extra face bones are in the 80; MakeHuman's facial poses use face bones this drops (see the open questions in [human-variation-and-content.md](human-variation-and-content.md)). Skeleton extensions (ears, tails) add leaf bones inside the cap.
5. **Secondary and constraints**: model hair and cloth bones on `VRMC_springBone` semantics and twist on `VRMC_node_constraint` roll, so imported VRM data works; implement them as Tick-independent Frame jobs.
6. **Clips and mocap**: ship Quaternius CC0 only. Mixamo and CMU clips are user imports through the retargeter, never committed. Record **Provenance** per clip.
7. **Effects on docs**: animation.md gains semantic bone map, retarget scheme, expression set and the 8 visemes mapping; ADR 0026's skeleton extension text should name the semantic map as the contract and say the cap is met by the game rig, not the 163-bone default.
8. **Open spikes**: (a) rebind MakeHuman weights to the game rig and check deformation; (b) delta transfer of 3 sample expressions across 20 random slider vectors, error against deformation transfer; (c) round trip of a VRM 1.0 sample model, checking rest pose and axes; (d) Quaternius clip retarget onto a baked child and an elder; (e) confirm VRM spec licence with the consortium and Apple's terms for the ARKit names.

## Licence verdicts
| Item | Verdict |
| --- | --- |
| VRM spec text | Unclear: no licence file in the repo. Implement from reading, copy no text; ask the consortium |
| UniVRM | MIT, fine, but not needed (we read glTF ourselves) |
| ARKit 52 names | No terms found; names only, own shapes. Low risk, not legal advice |
| FACS | Copyrighted manual; use AU numbers as reference only; ship nothing coded from it |
| MPEG-4 FAP | Unclear (standard, patents possible [M]); do not adopt the format |
| Meta visemes | Names and phoneme groups only; SDK not used |
| MetaHuman | Not allowed (restricted to Unreal) |
| MakeHuman default rig | CC0, fine |
| MPFB2 rig definitions | Code GPL [M], check each rig file |
| Mixamo | Free in shipped games, no redistribution, no ML; keep out of repo |
| CMU mocap | Custom, free in products, no resale; keep out of repo |
| Quaternius libraries | CC0, fine; verify per pack |

## Sources
Inline above.
