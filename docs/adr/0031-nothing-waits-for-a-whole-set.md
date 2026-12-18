---
status: accepted
---

# Nothing waits for a whole set of generated Assets

Refines how [ADR 0006](0006-pure-deterministic-generators.md)'s Generators are consumed, and builds on [ADR 0029](0029-exact-determinism-covers-gameplay-output.md). Research: [progressive-generation.md](../research/progressive-generation.md). Design: [progressive-content.md](../design/progressive-content.md). The maintainer accepted it on 2026-12-18.

A feature never gates on a set of generated Assets. Each Asset is ready on its own, and a consumer draws or uses the coarsest thing that exists.

- **Every kind.** This applies to every kind of generated content, not only the forest: terrain, Scatter, meshes, materials, Impostors, the planet Bake, creatures, buildings, sound, music and generative AI. The design's table lists each kind ([progressive-content-kinds.md](../design/progressive-content-kinds.md)).

- **Coarse first.** An Asset may be requested as a **Ladder**: a few Recipes coarse to fine, such as a material at 64² and then 1024². Each rung is an ordinary Recipe with its own cache key, so purity and keys are unchanged. Every coarse rung runs before any fine one, then nearest and largest on screen first.
- **Stand-ins.** A placed instance whose own Visual Output is missing draws a ready sibling of its kind, or nothing. Arrivals fade in with the Fade Band's dither.
- **Gameplay Output first and apart.** Exact outputs, such as Tree Skeletons, colliders and rock hulls, are their own Generator stage with their own key. Visual Output is never required for gameplay. The Authority may wait for the Gameplay Output in a Zone. The Frame never waits.
- **Readiness for tests.** Tests and Scripted Runs wait on a named Readiness (Placed, Visible or Settled), never on "everything built". A player waits for nothing past the ground under them.

## Considered options

- **A loading screen until Settled.** It is simple and deterministic. The sample does the same for its forest today, which stays empty for 10 s cold on a laptop. It fails the goal: a world built on the fly would show a loading screen at every new place.
- **Shipped generic stand-ins per species, such as a stock Impostor.** These are authored Assets in a generated engine, with Provenance to keep. They also look different from the real result, so the change shows. A 64² rung of the real material has 1/256 of the full one's texels [calc] and looks like it.
- **Mesh Ladders as well as material Ladders.** A whole tree takes about 30 ms, against about 2 s for its twig material. A mesh Ladder would buy nothing now, and it can be added later without changing this decision.

## Consequences

- `GenerationScheduler` gains Ladder requests and a shared pool with Surface Chunks and Scatter, sized by the host. It throttles while the Authority is behind.
- `CpuScatterLayers` accepts variants after it is created. `Material` can swap its textures. The cull gains a per-mesh arrival fade.
- Tree and rock Generators split their Gameplay stage out. The split changes their cache keys, not their Gameplay Output, so their golden hashes hold.
- `GLOSSARY.md` defines Ladder, Stand-in and Readiness (Placed, Visible, Settled).
