---
status: accepted
---

# Exact determinism covers Gameplay Output; Visual Output is stable, not pinned

Refines the scope of [ADR 0006](0006-pure-deterministic-generators.md). Research: [visual-foundation-determinism.md](../research/visual-foundation-determinism.md).

A Generator's output splits into two kinds.

- **Gameplay Output** is what the simulation reads, what is saved or sent, and what feeds another Generator's Gameplay Output. Examples: ground points and heights, CPU Scatter placements, Tree Skeletons and colliders, rock hulls, Star Systems, and body plans. ADR 0006 applies to it unchanged: the restricted arithmetic, exact golden hashes on Windows and Linux, and the integer `Version`, which also pins a Session ([ADR 0028](0028-persisted-recipes-carry-a-format.md)).
- **Visual Output** is only drawn. Examples: mesh Detail Levels and leaf cards, material maps, grass, GPU Scatter, wind, Impostors, and atmosphere and glare tables.
  - It stays a pure function of its Recipe on one machine and build, so it can still be cached and regenerated.
  - It may use ordinary float maths and the GPU.
  - It carries a **Look Revision**, which joins its cache key but not the Session handshake.
  - Its tests check invariants, such as budgets, silhouette, bounds, closedness and wind bounds, plus a perceptual drift bound on its Preview Contact Sheet. They do not pin exact hashes.

Visual Output may read Gameplay Output, never the other way round. Crack-free terrain edges are a rendering requirement, which [ADR 0025](0025-surface-chunks-hold-exact-ground-points.md)'s exact ground points already meet. They are not a reason to pin Visual Output.

## Considered options

- **Keep ADR 0006 as applied today.** Every art change costs a Version bump, new stage hashes on both OSes, a Preview lock update and GPU goldens. This slows the art iteration a convincing nature look needs, and it guards nothing that a second machine must reproduce.
- **Drop exact determinism for everything visual and for meshes with colliders.** Colliders then drift between peers. Rejected: the Tree Skeleton and rock hull are what physics uses.
- **One Version, with tolerant tests for visual stages.** A visual tweak would still break the Session handshake between builds that agree on everything players collide with. The second field costs one integer.

## Consequences

- `Generator<,>` gains a `LookRevision` alongside `Version`, and the cache key hashes both. Generators with no Visual Output leave it at 0.
- Golden Tests stay for Gameplay Output stages. The visual stages of Tree, Bush, Grass, Rock, Material and Atmosphere-table Generators replace their hashes with the property tests they already have, and with the Preview drift check.
- `preview.lock.json` stores each Contact Sheet image. `--check` fails when the regenerated sheet differs past a perceptual bound without a Look Revision change. `--update` refreshes the sheet and revision together.
- Screenshot goldens split into renderer goldens, which draw fixture content and keep the per-renderer rule, and a few scene goldens of sample content, compared perceptually.
- An architecture test keeps Gameplay types from reading Visual Output types. Types are marked `[GameplayOutput]` or `[VisualOutput]`.
- The `CE0003` analyzer and `DetMath` stay required where Gameplay Output is computed. Visual-only code may opt out by an attribute that the analyzer honours: `[VisualOutput]`, the nearest mark winning.
- Grass is Visual Output, the Grass Field included. Grass that bends and is pushed down under characters and Vehicles reads an **interaction field**, which is Visual Output written from Gameplay Output: their replicated positions and contacts. Every client draws the bending from the same replicated state. The bend shapes need not match between machines, because nothing in the simulation reads them. If gameplay ever reads grass state, such as cover or tracks that other systems query, that coarse state becomes Gameplay Output of its own, and the drawn blades stay visual.
- `procedural.md`, `testing-and-ci.md` and `GLOSSARY.md` (Gameplay Output, Visual Output, Look Revision) change when this is accepted.
