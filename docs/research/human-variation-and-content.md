# Human variation and content research (CaelithasEngine)

Legend: [V] checked against the linked page or search summary this session. [M] from memory or a secondary source, verify before relying on it. "inferred" = our reading, not published by the owner.

Follows [procedural-humans.md](procedural-humans.md), which picks a hybrid human **Generator** (joint sliders plus baked morph targets) on CC0 MakeHuman data. This note covers how far that parameter space reaches (age, fantasy races), what the skeleton must support, and how the engine handles adult content. Draft decisions: [ADR 0026](../adr/0026-human-generator.md) (Generator) and [ADR 0027](../adr/0027-human-content-rule.md) (content rule).

## 1. How much variation the MakeHuman space gives
**Findings**
- The modelling slider file has 249 entries, about 227 distinct sliders. Head and face take about 140: eyes 34, mouth 22, ears 22, nose 21, head shape 17, cheeks 8, chin 7, forehead 4, eyebrows 3 [V]: https://raw.githubusercontent.com/makehumancommunity/makehuman/master/makehuman/data/modifiers/modeling_modifiers.json
- The body comes from macro sliders: Gender, Age, Muscle, Weight, Height, BodyProportions and three ancestry weights (African, Asian, Caucasian) [V, same file]. Gender is a macro slider like the others, so it blends rather than switches [M]
- Macro targets are sculpted at the corners of a grid (female/male × baby/child/young/old × 3 muscle × 3 weight × 3 ancestries) and blended between neighbouring corners, so one macro changes face, breasts and proportions together [V, secondary]: https://3d.tosijs.net/human-morph/ . Detail sliders are not plain additive offsets either, and the bake must reproduce the corner weighting exactly to stay deterministic (ADR 0006) [inferred].
- Base mesh: 19,158 vertices and 18,486 quads, including helper geometry for clothes, eyes and teeth [V]: https://github.com/jbcom/humanoid-kit . The 13.4k figure in [procedural-humans.md](procedural-humans.md) is the body alone [M].
- humanoid-kit is a pre-release, MIT, clean-room reimplementation over CC0 MakeHuman data sets. Its packer rejects any file that does not prove CC0 from its own content, and each pack records upstream commit, licence evidence and SHA-256 hashes [V, same page]. That is the **Provenance** discipline we want for imported targets.
- Visual limits: MakeHuman's look is realistic and somewhat dated, with few hair assets. Perceived variety comes mostly from hair, skin tone and textures, not slider count [M].

**Recommendation**: the slider count is on a par with Aion 2's advertised 200+ options. Spend effort on hair cards, skin and eye materials, and face bones, not on more body targets.

## 2. Children and elders
**Findings**
- The Age macro maps 0..1 to about 1..90 years with sculpted corners at 1, 11, 25 and 90 and linear blending between them [V, secondary]: https://3d.tosijs.net/human-morph/ , https://github.com/jbcom/humanoid-kit/issues/70 . The MakeHuman wiki says about 2 to 80 [V]: http://www.makehumancommunity.org/wiki/Documentation:The_sliders
- A separate `head-age` slider lets a face read older or younger than its body [V, slider file].
- humanoid-kit keeps genital, bulge and pregnancy targets in a separate adult pack and raises an error when a Recipe under 18 sets one [V]: https://github.com/jbcom/humanoid-kit
- Animation: clips carry over by bone-length ratio (the retarget step in [humanoid-rig-standards.md](humanoid-rig-standards.md)). Toddlers need their own clips; an adult walk on a 2-year-old body reads wrong [inferred]. Stooped posture belongs in an animation pose layer, not in shape [inferred].
- Wrinkles and age spots come from skin textures. MakeHuman ships young, middle-aged and old skin sets [M].

**Recommendation**: the full age range is available with no extra content beyond toddler clips and aged skin textures.

## 3. Elves, dwarves and other races
**Findings**
- Ear sliders: `ear-shape` pointed↔triangle and square↔round, plus scale, vertical scale, depth, rotation, translation, lobe, flap and wing, per side [V, slider file]. These reach mildly pointed human ears, not long elf ears.
- Dwarf proportions are partly covered: `upperlegs-height`, `lowerlegs-height`, torso, hip and head scale, hand and foot scale, Muscle, Weight, Height, BodyProportions [V, slider file]. Pushing targets past their sculpted range distorts the mesh [M].
- Two clean routes [inferred]: joint sliders (scale leg and arm bones; skinning follows) and a **race axis**: sculpt one target set per race and blend it like ancestry, giving a dwarf↔human↔elf slider. Long ears are one sculpted target per side or an ear-tip bone.
- Dwarves also need stride scaled to leg length (the `Gait` data the creature Generator already has) and IK for reach; beards need hair-card assets; hair cards must clear long ears [inferred].

**Recommendation**: add a race axis with a few sculpted target sets, plus joint sliders for limb length. The same pattern later covers orcs or halflings.

## 4. Skeleton and extension mechanisms
**Findings**
- MakeHuman's default skeleton has 163 bones [V]: https://github.com/jbcom/humanoid-kit . `animation.md` caps characters at 128 bones by default (256 hard cap). A smaller MakeHuman game skeleton of about 53 bones exists [M].
- glTF animation channels target a node and a path (`translation`, `rotation`, `scale`, `weights`); morph weights are addressed by index per mesh [V]: https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html . Target names live in `mesh.extras.targetNames`, which the spec describes as a convention, not a core property [V, same page].
- Three mechanisms make optional content a strict superset of the base character [inferred]:
  1. **Skeleton extensions**: extra bones appended as leaves. Parents-before-children order means existing bone indices never move, so every standard clip still plays.
  2. **Name-bound clips**: clips bind to bones and targets by name at load; unmatched channels are skipped. Extended clips play on standard characters minus those channels, and the reverse.
  3. **Target sets**: optional data adding morph targets, correctives and proxy meshes with their own skinning weights over the same base topology.
- These serve ear-tip bones, beards, tails, cape secondary motion and adult content alike; none is adult-specific [inferred].

**Recommendation**: build all three in Animation and Procedural as general mechanisms. Decide the facial rig bone budget in the first spike.

## 5. Content policy
**Findings**
- MakeHuman's adult targets are three simple adult morphs (`penis-length`, `penis-circ`, `penis-testicles`) plus a pelvis bulge [V, slider file]. They are not clinical anatomy at any age.
- In the US, 18 U.S.C. § 1466A covers obscene sexual depictions of minors of any kind, including drawings and computer-generated images, and no real child need be depicted [V]: https://www.law.cornell.edu/uscode/text/18/1466A . The UK makes possessing a prohibited non-photographic image of a child an offence [V for s.62; non-photographic scope M]: https://www.legislation.gov.uk/ukpga/2009/25/section/62 . Other jurisdictions have similar laws [M]. This note is not legal advice.
- Age ratings (ESRB, PEGI, USK) and store certification treat nudity as a per-game choice [M].
- Options considered:
  - (a) No rules, a docs notice only. Most flexible, but a Generator sampling random Seeds can produce sexualised child bodies without anyone choosing it, so the engine itself is the cause.
  - (b) Ship everything; adult targets in an optional target set; sampling ranges owned by the game; one fixed rule in the bake: adult-class content is not applied below an adult age. Blocks only that combination.
  - (c) As (b), but the rule is a default the game can switch off. Moves the risk back into engine defaults and docs.
  - (d) Leave adult targets out. Blocks legitimate adult games; rejected.
- Who (b) blocks [inferred]: no legitimate use found. Medical and educational software needs clinically validated models, which come in through glTF import; import, rendering and skinning carry no content checks. Child body shapes, age progression, organ and skeleton views stay open. Adult games get full support through target sets and the extension mechanisms.
- What (b) does not do: stop a determined user, who can import anything, as with any engine. It prevents the engine's own Generator from producing the content by accident or as a feature [inferred].

**Recommendation**: option (b), with a short content notice in the human design doc stating that legal compliance and ratings are the game's responsibility. Superseded in part by [ADR 0027](../adr/0027-human-content-rule.md): after review, the engine ships no adult-class content at all, games add their own target sets, and the age rule applies to declared content classes.

## Open questions
- Pregnancy: decided in ADR 0027 (adult class, not shipped).
- Age for the content rule: decided in ADR 0027 (the Age slider alone). The threshold value (18 is the common reading) and its Age-slider position remain to set.
- Facial rig: bones, morphs or both, within the 128-bone default. Followed up in [humanoid-rig-standards.md](humanoid-rig-standards.md); saved-character versions in [character-data-versioning.md](character-data-versioning.md); gameplay volumes in [hitboxes-and-body-shape.md](hitboxes-and-body-shape.md); random townsfolk in [plausible-populations.md](plausible-populations.md).
- Licence verification of every imported target file (first spike of [procedural-humans.md](procedural-humans.md)), and of every skin, eye, teeth and hair texture: MakeHuman community assets vary.
- MakeHuman's CC0 facial poses run on face bones that an 80-bone game rig drops: keep the bones, or re-sculpt the poses as blend shapes.
- Bake time and memory for about 19k vertices and over 1,200 targets, and which thread owns the bake and the Asset Cache writes.
- Clothing proxies and delete masks across race axes and target sets.
- A tampered Asset Cache on disk skips every bake-time check: cached human output needs a hash check on load or must be treated as trusted-local only.
- Axis names: MakeHuman's African, Asian and Caucasian macros are a dated typology, and "race" for fantasy peoples sits next to them. Neutral names for both are needed before any public API.
- The engine has no axis convention yet (up, forward, handedness); the rest pose depends on it.

## Sources
- https://raw.githubusercontent.com/makehumancommunity/makehuman/master/makehuman/data/modifiers/modeling_modifiers.json
- https://github.com/jbcom/humanoid-kit
- https://github.com/jbcom/humanoid-kit/issues/70
- https://3d.tosijs.net/human-morph/
- http://www.makehumancommunity.org/wiki/Documentation:The_sliders
- https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html
- https://www.law.cornell.edu/uscode/text/18/1466A
- https://www.legislation.gov.uk/ukpga/2009/25/section/62
