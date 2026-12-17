# Visual foundation: where exact determinism should apply

Date: 2026-12-17. Part of [visual-foundation.md](visual-foundation.md). This is the reasoning behind [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md), and its classification of today's Generators and tests. Tags: [V] read this session (the repository counts), [M] memory, [A] analysis.

## What ADR 0006 asks today

- [V] Every Generator is a pure function of its Recipe and Version. The restricted arithmetic (`DetMath`, no FMA) applies to "everything that shapes gameplay-relevant output", and purely visual output "may still use the rules, because it is cheap to comply" ([generator-contract.md](../design/generator-contract.md#seeds-and-determinism), then in procedural.md). Visual-only GPU generation may use normal maths ([ADR 0006](../adr/0006-pure-deterministic-generators.md)).
- [V] In practice every Generator, visual or not, carries exact golden hashes per stage: tree skeleton, mesh, each level and each map. A failing golden without a Version bump fails CI. The hashes must match on Windows and Linux.
- [V] `preview.lock.json` pins Contact Sheet pixels by hash, and PR CI runs `--check`.
- [V] Screenshot goldens per renderer (lavapipe in CI) draw generated content. Today that is `foliage-*`, `impostor-trees*`, `scatter-grass` and `dawn-*`, so a leaf tweak also moves renderer goldens.

So one art change, such as a leaf's colour or a card's size, costs:

1. a Version bump;
2. new stage hashes on both OSes;
3. `preview --update` and the Contact Sheets;
4. a GPU golden capture on lavapipe, checked by eye.

Slice 7, the leaf-cluster change ([leaf-clusters.md](leaf-clusters.md)) and the roots change ([tree-roots.md](tree-roots.md)) all paid this in full.

## What exactness buys, and for which outputs

Exact, cross-machine determinism is worth its cost where a second machine or a later run must reach the same bits without being sent them [A]:

| Need | Example | Needs bit-exactness across machines? |
| --- | --- | --- |
| Simulation agrees across peers | Terrain heights and collision, blocking trees and rocks, colliders, creature body plans, gait and handling | Yes. A rock that is 1 cm off desyncs prediction |
| Saves and share codes regenerate | Star Systems, Rails, the Galaxy, human and creature Recipes (ADR 0028) | Yes |
| Network sends Recipes, not results | Everything above | Yes |
| The Asset Cache serves a hit | Any output | No. A cache is per machine. Its key must change when output changes, and the output only has to be stable on that machine and build |
| No flicker from frame to frame | Grass placement, wind phase, dither patterns | No. It needs stability in time on one machine, not across machines |
| No cracks between terrain Nodes | Shared edge vertices | No. Both neighbours must compute the shared vertex identically in one process. That is a rendering requirement that [ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md) already meets with exact ground points. It is not a purity rule |
| Regression safety for art | Tree look, leaf atlas, grass shape | No. It needs "did it change much, and did someone mean it?", which a perceptual comparison answers |

Shipped engines draw the same line [M]:

- Horizon's GPU placement and Ghost of Tsushima's grass are generated per frame on the GPU, with no cross-platform reproducibility claim (see [visual-foundation-look.md](visual-foundation-look.md)).
- Unreal's PCG separates runtime-generated, visual-only instances from baked placement that gameplay uses.
- Grass in competitive games is the classic exception. Concealment must not depend on a client's grass setting. The answer is a gameplay-side density or cover field, not exact blades.

## The proposed boundary

- **Gameplay Output:** the part of a Generator's output that the simulation reads, that is saved or sent, or that feeds another Generator's Gameplay Output. It keeps all of ADR 0006: restricted arithmetic, exact golden hashes on both OSes, and the integer `Version`. That Version also enters the Session handshake ([ADR 0028](../adr/0028-persisted-recipes-carry-a-format.md)).
- **Visual Output:** everything that is only drawn. It stays a pure function of the Recipe on one machine and build, so it can still be cached and regenerated. It may use ordinary float maths and the GPU. It carries a separate **Look Revision** that joins the cache key but not the handshake. Its tests check invariants and perceptual drift, not exact hashes.

A Generator may have both kinds of output: a tree's skeleton and colliders are Gameplay Output, and its meshes and leaf atlas are Visual Output. Visual Output may read Gameplay Output, but never the other way round. An architecture test can enforce the type split [A].

## Today's Generators and tests, sorted

| Generator or block | Gameplay Output (exact hashes stay) | Visual Output (invariants plus perceptual checks) |
| --- | --- | --- |
| `TerrainGenerator` / `TerrainSurface` | Ground points, heights, normals and bounds (`TerrainSurfaceTests` pinned chunks); `LevelError` while it decides placement levels | Node selection by pixel error (already a View-side decision), skirts |
| `ScatterGenerator` (CPU) | Every CPU layer: trees, rocks, blocking bushes (`Generate_FixedRecipe_PlacesPinnedInstances`) | – |
| GPU Scatter | – | Grass and ground cover. Keep the shared integer hash for stability in time. Drop the bit-exact CPU twin as a gate on change; it can remain a diagnostic |
| `TreeGenerator` | Skeleton and `TreeColliders` (the `skeleton` stage hash) | Every mesh level, leaf cards, roots' mesh, Wind Words. The `mesh` and level hashes become invariants (budget, 15% silhouette, bounds, wind rising from the trunk, roots below ground), which already exist as properties |
| `BushGenerator` | The capsule when `Blocks` | Meshes |
| `GrassGenerator` | – | All of it (the `Species_FixedSeed_EveryLevelIsPinned` hashes) |
| `RockGenerator` | The physics hull (`physics` part) | The drawn levels. Closed-and-manifold and hull-holds-every-level stay as properties |
| `MaterialGenerator`, `MaterialTextureGenerator` | – (a material's friction or sound is a Recipe parameter, not a map) | All maps and the BC7 blocks. The encoder's cross-OS hash moves to an encoder test, since the shipped encoder still must not drift silently |
| Noise (CPU) | Pinned probe hashes, because terrain uses it | – |
| Noise (GPU) | – | Its Parity Probe stays only where CPU and GPU must agree |
| `AtmosphereGenerator` | The derived `AtmosphereDesc` (pressure and density feed M4's glider) | – |
| `AtmosphereTablesGenerator`, `GlareGenerator` | – | All |
| `GalaxyGenerator`, `StarSystemGenerator`, Rails | All | – |
| Human (ADR 0026, 0028) and M4's creatures | Body plan, skeleton, hitboxes, gait numbers | Skin, hair and fur maps, render meshes past the hitbox fit |
| Impostor atlas | – | Already Visual: keyed by its inputs, deterministic on one GPU |
| Wind (`FoliageWind`) | – | Already tested by bounds properties, not hashes |

Screenshot goldens split in two [A]:

- **Renderer goldens** draw fixture content (spheres, a fixed glTF tree in `tests/`, flat materials). They change only when renderer code changes, and keep today's lavapipe rule.
- **Scene goldens** draw the sample's generated content. Keep a few, such as dawn sunrise, the forest start and the forest edge. Compare them perceptually with a FLIP or SSIM bound ([visual-foundation-content.md](visual-foundation-content.md#5-asset-pipeline-and-iteration)). Refresh them with one command in the same change as the art.

## What this saves, and what it costs

- **Saves** [A]: a leaf, bark, grass or tree-shape change becomes a Look Revision bump plus `preview --update`, with no hash table edits and no cross-OS golden round trip. Renderer goldens stop moving with art.
- **Costs** [A]:
  - A tolerance can let a small unintended change through. Invariants (budgets, silhouette, bounds) catch structural damage. The perceptual bound catches large visual change.
  - Two version fields per mixed Generator.
  - An architecture test, so that no Gameplay type reads Visual Output.
  - Cache entries made from Visual Output are no longer portable across OSes. They never needed to be: the Asset Cache is per machine.

## How shipped engines mark visual-only output (N3a)

Checked for slice N3a against the engines' own documentation [V]:

- **Unreal PCG** marks runtime generation by a mode, not by type. A PCG component's Generation Trigger can be "Generate at Runtime", which generates and cleans up near Generation Sources ([generation modes](https://dev.epicgames.com/documentation/en-us/unreal-engine/using-pcg-generation-modes-in-unreal-engine)). Collision is a per-component setting on the spawned instanced meshes ([`UPCGStaticMeshSpawnerSettings`](https://dev.epicgames.com/documentation/en-us/unreal-engine/API/Plugins/PCG/UPCGStaticMeshSpawnerSettings)). PCG itself has no gameplay-or-visual type marker.
- **Unreal's Gameplay Ability System** names a cosmetic-only channel: "Gameplay Cues should be used for cosmetic feedback only", because they are not replicated reliably ([GAS overview](https://dev.epicgames.com/documentation/en-us/unreal-engine/understanding-the-unreal-engine-gameplay-ability-system)). Peers need not agree on them, which is the Look Revision's case.
- **Bevy** flags data, not types. `RenderAssetUsages` says whether a mesh or image stays in the main (simulation) world, the render world, or both. A render-world-only asset is "removed from the cpu-side asset once it's been extracted and prepared" ([`RenderAssetUsages`](https://docs.rs/bevy/latest/bevy/asset/struct.RenderAssetUsages.html)). Extraction runs one way, from the main app to the render sub-app ([`ExtractComponent`](https://docs.rs/bevy/latest/bevy/render/extract_component/trait.ExtractComponent.html)). Render entities keep only a back-reference, `MainEntity`.
- **Bevy's maths** routes floating-point operations "with unspecified precision" through an optional `libm` path ([`bevy_math::ops`](https://docs.rs/bevy_math/latest/bevy_math/ops/index.html)). That is a restricted-arithmetic path like `DetMath`, opted into, with no cross-platform promise.

What N3a takes from this [A]:

- Neither engine has a type-level visual marker, so `[VisualOutput]` and `[GameplayOutput]` are this engine's own. Bevy's one-way extraction is the closest precedent for "Visual may read Gameplay, never the reverse". Here an architecture test enforces it over fields, signatures and method bodies, since there is no second world to keep the data apart.
- Neither engine versions looks separately. A Cue that peers may miss, and a render asset that simulation never sees, both support keeping the Look Revision out of the handshake. That is a design inference, not a documented practice.
- Collision in PCG is a property of the output, as in a Mesh Bundle that holds levels and colliders. Such mixed holders carry neither mark. Only their parts do: Detail Levels are Visual, and the Physics description is Gameplay.
