# Progressive content: every kind

Status: designed, not built, except where a row says built · Split out of [progressive-content.md](progressive-content.md) · Decision: [ADR 0031](../adr/0031-nothing-waits-for-a-whole-set.md)

[ADR 0031](../adr/0031-nothing-waits-for-a-whole-set.md) holds for every kind of generated content, not only the forest. For each kind, this table names four things:

- its **Ladder**, coarse to fine;
- its **Stand-in**, what shows or plays while it is missing;
- its Gameplay stage, the exact part that may block the Authority;
- what **Readiness** (Placed, Visible, Settled) means for it.

A new Generator's design doc names these four, or says why it needs none ([generator-contract.md](generator-contract.md#progressive-arrival)). Rows for features not built yet say only what the design can say now. Each row's slice refines it.

## Built or in the Nature foundation

| Kind | Ladder | Stand-in | Gameplay stage | Readiness |
| --- | --- | --- | --- | --- |
| Terrain Surface Chunks (built) | Already coarse first: a Node splits only once its four children are resident, so its Detail Levels are the Ladder ([terrain-streaming.md](terrain-streaming.md)) | The resident parent Node keeps drawing; no hole and no fallback draw | The exact ground points of each Surface Chunk ([ADR 0025](../adr/0025-surface-chunks-hold-exact-ground-points.md)) | Placed: the chunks under the player and the Zone are resident. Visible: every View's selection draws. Settled: nothing is requested or integrated for 3 Frames (`--settle`) |
| CPU Scatter: trees, shrubs, rocks (built per Node) | Nodes nearest and in view first. Placements need no meshes | Instances of a missing variant draw a ready sibling of their species (built, PC2) | Placements are Gameplay Output | Placed: every Node within the near reach, where trees draw as meshes before their Impostors, is placed. Visible: each of those is on the GPU and draws itself or a Stand-in, its fade-in started. Settled: every Node in the whole reach too |
| GPU Scatter and grass Clumps (built) | Nodes nearest first; Clump meshes and their materials as material Ladders (built, PC2) | Grass-coloured ground, the hand-over the far field already draws (N6c, N8a) | None: Visual Output, recomputed on the GPU | Visible: ground colour where Clumps are missing. Settled: every Node in reach draws its Clumps |
| Grass blades and Grass Cards (built, N6b, N6c) | Nodes nearest first; each Node's Grass Field built beside its placement, then sent to the GPU. The head atlas as a material Ladder, behind the tree meshes | The Ground Cover map's sward where a field has not arrived; cards in flat colours until the atlas's coarse rung | None: Visual Output, grown on the GPU each Frame | Visible: a Node's blades grow in over 0.25 s. Settled: every Node within the blades' far distance has its field there, and the atlas is made. The sample draws no Clumps since N6c-2 |
| Tree, bush and rock meshes (built) | One rung for the mesh, which takes about 30 ms; their materials carry the Ladder | A sibling variant, then the last mesh Level at the coarse material rung | Tree Skeleton and colliders, rock hull and mass (PC3) | Placed: the skeletons and hulls exist. Settled: the mesh with 1024² materials |
| Structures: the dry stone wall (built, B1) | One rung for a whole wall, about as long as a few trees; its stone's maps at full size only | None: grass grows beside its line from the start | Colliders, from the Recipe's line alone | Settled: every stretch is on the GPU with its maps. One that failed is logged and left out |
| Cut wood (built) | One rung for a piece, which takes about as long as a rock | None: a pile shows piece by piece | Hull and mass, from the Recipe alone | Settled: every piece is on the GPU with its maps. One that failed is logged and left out |
| Material and texture Generators (built) | `MaterialRecipe` at Size 64, then the wanted size; every coarse rung first (built, PC2) | The coarse rung, then the streamed Tail | None: Visual Output | Visible: the coarse rung is resident. Settled: the wanted mip is resident |
| Impostor bakes (built) | None: the full atlas is baked only from Level 0 at full materials | A quick, small Impostor from the materials at hand, never cached ([impostors.md](impostors.md#quick)); before it, the last mesh level at every size | None | Settled: the full atlas baked and resident. Nothing baked from a coarse rung or a Stand-in is cached |

## Later phases

| Kind | Ladder | Stand-in | Gameplay stage | Readiness |
| --- | --- | --- | --- | --- |
| Planet Bake (Worlds phase; W2b built the running of its stages, `BodyBakes`, with height from noise as the only one) | Made during play, coarse first: the shape at 64², a coarse map at 256², then finer regions near the player ([planet-runtime.md](planet-runtime.md#tiers)). Cooking a body is optional | Coarse ground from the finest tier done, for looking only: never saved or collided with | The region's height and drainage, which the Surface's exact ground reads | Placed: the regions in the near reach are done. Landing on a new body may wait for them; ADR 0031 allows a wait for Gameplay Output only. Visible: the coarse map draws ([coarse-ground.md](coarse-ground.md)); `BodyBake.Readiness` says so once that map is made |
| Creatures and Humans (M4, [humans.md](humans.md); not built) | Gameplay volumes first, then the mesh and rig by Detail Level, fewer bones far away | The same body plan's neutral body, generated from its default sliders, then the Recipe's lowest Level | Body plan, capsule, eye height, reach, hitboxes, gait and mass | Placed: the volumes exist, so it can move and be hit. Visible: it draws itself or the neutral body. Settled: Level 0 with its materials |
| Buildings (M7, not built) | Footprint and massing, then floors and roof, then details by Detail Level | The massing block, from the Recipe's footprint and height | Footprint, colliders and interior-visibility hints | Placed: the colliders exist, so nobody walks through it. Visible: the massing block draws. Settled: details at the wanted Level |
| Sounds (M6, not built) | None for a short sound; render ahead of first use | A rendered variant of the same kind, such as another footstep Seed, or silence | None: Audio reads no Gameplay Output back | Settled: every variant in its random container is rendered |
| Music (M6, not built) | Bar-aligned stems: the first pattern, then further layers | The director plays what is rendered. A layer joins at the next bar line once ready, never mid-bar | None | Visible (audible): the first stem plays. Settled: every stem of the state |
| Generative AI over HTTP ([ADR 0012](../adr/0012-generative-ai-over-plain-http.md), not built) | The written or procedural fallback, then the model's answer, cached by workflow, parameters and model hash | The fallback, which [generative-ai.md](generative-ai.md) already requires, with a counted reason. It matters most here: a request takes seconds to minutes | None: answers are untrusted data, and game rules validate what they propose | Visible: the fallback shows. Settled: the answer arrived, or its deadline passed. An answer that arrives late replaces content only before it is shown again, never a line already spoken or an image in view |
