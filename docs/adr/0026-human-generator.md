---
status: accepted
---

# Humans come from one hybrid Generator on CC0 data

Research: [procedural-humans.md](../research/procedural-humans.md), [human-variation-and-content.md](../research/human-variation-and-content.md), [humanoid-rig-standards.md](../research/humanoid-rig-standards.md), [hitboxes-and-body-shape.md](../research/hitboxes-and-body-shape.md), [plausible-populations.md](../research/plausible-populations.md). Content rule: [ADR 0027](0027-human-content-rule.md). Persisted Recipes: [ADR 0028](0028-persisted-recipes-carry-a-format.md). Design: [humans.md](../design/humans.md). The maintainer accepted it on 2026-12-30, and moved its first stage into M4.

`CaelithasEngine.Procedural` gets a dedicated human **Generator**, separate from the creature Generator. A human **Recipe** is a **Seed**, a slider vector (body, face, age, ancestry and fantasy-people axes) and optional target-set references. The Generator bakes it once on the CPU, with the restricted arithmetic of ADR 0006, into a skinned mesh and a skeleton cached in the **Asset Cache**. Proportions and most of the face are joint sliders; morph targets cover only what joints cannot shape (muscle, fat, lips, brows). Base mesh and targets come from MakeHuman's CC0 assets, each file's licence checked and recorded as **Provenance**. No MakeHuman or MPFB code ships.

Optional content is a strict superset of the base character, through three general mechanisms: skeleton extensions made of appended leaf bones, clips bound by name that skip unmatched channels, and target sets over the same base topology. Elf ears, beards, tails and fantasy-people axes all use them. The game owns every sampling range: the engine has no opinion on body shape, age or extremes beyond [ADR 0027](0027-human-content-rule.md).

## Considered options

- Extending the creature Generator with a humanoid body plan: SDF-from-skeleton meshes cannot reach editor-quality faces, hands or clothing fit. Kept for monsters.
- SMPL, SMPL-X, STAR, older FLAME, MetaHuman or Character Creator as the base: their licences forbid commercial games or in-game creation. MB-Lab: licence of its output unclear, avoided.
- An external tool's export only (MPFB2 to glTF): a useful content pipeline, but no in-game editor and no Seed-driven variety.

## Consequences

- The shipped rig is an own game skeleton of about 80 bones (VRM's 55 humanoid bones, twist and helper bones, a few extra face bones) mapped to VRM's humanoid bone names, inside the 128-bone character default. MakeHuman's 163-bone rig is a source of skinning weights only. Expressions are own sculpts under ARKit's 52 names; the 8 visemes reduce Meta's 15. Shipped clips are CC0 only.
- Animation gains bone-length retargeting, name-bound clips and skeleton extensions. Expression deltas are stored once per base mesh and transferred per character at run time or at the Full Detail Level only, never copied whole per character.
- The Generator emits the data for gameplay volumes (movement capsule, eye height, reach, bone-bound hitboxes) as a Physics type next to `PhysicsDescription`, respecting the package layers. Which volumes a character gets is a game policy per Session or Zone, defaulting to one shared class.
- Random townsfolk come from a game-owned population profile (correlated distributions, regional mixtures, inheritance rules) sampled with the restricted arithmetic. A character that persists stores its sampled slider vector in its own Recipe, so profile edits never change it. Shipped default statistics may come only from sources cleared for commercial use; ANSUR II and the CDC growth charts are candidates pending written confirmation.
- Ancestry and fantasy-people axes need neutral names before any public API; MakeHuman's three-way ancestry labels are not adopted as engine vocabulary.
- **Built in stages.** The first is M4's person ([plan](../plans/m4-person.md)): a dressed grown-up, 48 of the 80 bones, the face half covered. An open face, ages, expressions and an editor follow without a date, the crowds before the M7 townsfolk.
