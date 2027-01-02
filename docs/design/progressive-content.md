# Progressive content

Status: the pool, throttle and idle boost built (PC1); Ladders, Stand-ins, arrival fades, Readiness and the sample's progressive forest built (PC2); Gameplay stages and ahead-of-time designed · Packages: `CaelithasEngine.Core` (Generation pool, Ladders, Readiness), `CaelithasEngine.Rendering` (Scatter variant slots, arrival fades, material swaps, Impostor order), `CaelithasEngine.Procedural` (the Gameplay stage of trees and rocks), `tools/CaelithasEngine.Cook` (generated Pack entries), the sample · Decision: [ADR 0031](../adr/0031-nothing-waits-for-a-whole-set.md) · Research: [progressive-generation.md](../research/progressive-generation.md)

The game keeps running while generated Assets build. Content appears coarse first and nearest first, and no feature waits until a whole set is built. This holds for every kind of generated content; the forest is the first one built. This builds on what exists: `GenerationScheduler` ([procedural.md](procedural.md#execution)), the Asset Cache, `GpuStreaming`'s budgets ([gpu-upload.md](gpu-upload.md)), the Fade Band ([gpu-culling.md](gpu-culling.md#fade-band)) and the Impostor fallback ([impostors.md](impostors.md)).

## Why

- The sample's forest draws nothing until every species' mesh exists (`ForestAssets.IsReady`). After N5d that took 10.3 s cold on a laptop RTX 3070 (115 W) machine ([nature-results-content.md](../plans/nature-results-content.md)). Settled took 41.3 s cold there, and in M3's cold run on the RTX 5090, 352 of 1,490 start-up Frames fell below 60 fps ([nature-results-baseline.md](../plans/nature-results-baseline.md#start-up), [m3-results-sample.md](../plans/m3-results-sample.md)).
- **Meshes are not the cost.** A tree takes 30 to 36 ms, with 12 to 16 ms of it growth ([nature-results-trees.md](../plans/nature-results-trees.md)). A 1024² twig material takes 2.1 to 2.2 s with its encode ([nature-twig-generator.md](../research/nature-twig-generator.md#5-cost-and-start-up)). So materials and Impostor bakes gate the forest.
- **Three pools compete.** The sample starts `ForestAssets`' Generation threads (half the cores, 2 to 8), the forest streamer's planner and builders (cores less 4, 2 to 12) and the terrain's 2. All are below normal, beside the Frame workers. On 16 logical cores that is 23 background threads [calc] (risk 12 in [nature-foundation-risks.md](../plans/nature-foundation-risks.md)).

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Gate | No feature gates on a set. Each Asset is ready on its own, and a consumer draws or uses the coarsest thing that exists | Unreal and Unity draw placeholders while compiling, Godot an ubershader, and Nanite and streamers keep the coarsest level resident (research §2, §3) |
| Coarse first | A **Ladder** is a short list of Recipes for one Asset, coarse to fine. A material's coarse rung is the same `MaterialRecipe` at `Size` 64 | `MaterialRecipe`'s pattern is the same at every size, so the rung is an ordinary Recipe with its own key. Purity and keys don't change |
| Keys | A rung comes from the material's Recipe, never the tree's. The tree's Recipe keeps naming its 1024² materials, and the renderer binds the rungs | A tree Recipe nests its material Recipes. Changing them would change the mesh's key and regenerate an identical mesh |
| Order | Nearest first on one scale across kinds: each request's distance over its kind's reach, negated, as Surface Chunks already take theirs. What the player stands among runs in the Ground band beside the Surface Chunks: the forest's plan, its Nodes with grass, and every variant's coarsest form (coarse rungs and meshes, a scheduler's `CoarseBand`). The other Nodes run in the Placement band: they are cheap since they share their ground. After them, in the Assets band, comes what stands near, whatever it is, by its distance (the sample's `NearContent`: people, animals, what they wear, buildings; only the player's own figure goes ahead of the Nodes), and last the fine maps, whose coarse rungs show already, at most three at once. The threads kept for Ground stay the Surface Chunks' own lanes', on top of the shared ones, where the Surface Chunks take no precedence over a better request | Every coarse rung before any fine one, as the texture Tail before the streamed levels: a coarse 64² rung costs 1/170 to 1/200 of a 1024² one (Bench). A strict Ground band ahead of everything put the first trees after the whole terrain, and fine maps behind every Node delayed Settled while placing one took eight times as long (PC2's first round). Beside the Nodes they kept people away for half a minute without a cache |
| Stand-in | An instance whose variant is missing draws a ready variant of the same layer and species. With none ready, it draws nothing. A swap applies in every pass at once: the Views fade, the shadow cascades swap halfway | Placements are Gameplay Output and exist without meshes. Substitution is visual only. Unreal readies a component's passes together (research §2) |
| Arrival | A variant that arrives fades in over 0.25 s with the Fade Band's dither, starting from its arrival Frame, and so does a Node newly placed. That is one word per mesh row and one per Instance Group, not per instance. A material sharpens as its Tail does, without a fade | No pop, and no per-instance state. Unreal's dithered LOD fade is also 0.25 s (research §6) |
| Impostors | Bake order by the variant's largest projected size, then its instance count. A quick, small Impostor from the coarse rungs draws until the full bake is ready, and the last mesh level until then | Nothing made from a coarse rung or a Stand-in is cached: Unity warns of baked placeholders (research §2, [impostors.md](impostors.md#quick)). Without a quick one, arriving with an empty cache dropped Frames (#395) |
| Gameplay first | A thing's Gameplay Output is generated as its own stage, with its own key and `Version` only: Tree Skeleton and colliders, rock hull and mass. Visual stages read it | ADR 0029 lets Visual Output read Gameplay Output. A look change then never regenerates colliders, and physics can exist before the mesh |
| Interaction | The Authority waits per Zone for the Gameplay Output in it, never the Frame. The client puts visuals in interaction reach first. A collider in reach with no visual draws its Stand-in or Level 3 at the coarse rung | Only exact outputs may block, and they are cheap. Unreal's editor plays once physics meshes near the player exist, and Minecraft ticks only full chunks (research §5) |
| Pool | One Generation pool (`game.Generation`) for Generators, Surface Chunks and Scatter Nodes, half the cores the owners leave in play, plus two threads kept for Ground. One priority scale: a **band** first (Ground, Placement, Assets, spaced for PC2's rungs), then the priority within it. The kept threads are there because a run gives way only [where it pauses](threading.md#where-a-run-pauses), and on the laptop the forest's cold materials, which didn't pause then, held every thread for 2 s before the first Surface Chunk | Ends the three-pool oversubscription. It was left open in [generation-scheduler.md](../research/generation-scheduler.md#still-open). Unreal also keeps background workers apart from foreground ones and below them ([research](../research/generation-scheduler.md#still-open)) |
| Throttle | While the Authority is behind (a batch of more than one due Tick, until a batch of one or a wait), no new run starts. A running run pauses at its next stage edge. Still behind after a second of Ticks, Generation goes on until it catches up | The `Generation` row in [threading.md](threading.md) promised it. Cancelling wastes the work done. A Tick that always overruns must not starve the world's content |
| Idle boost | In menus and while the client is paused, the pool takes every core but the owners' (`Boosted`, set by the game) | Unreal suggests more PSO threads while loading and fewer in play (research §6) |
| Per-Frame caps | Unchanged: 1 to 2 ms of integration, 8 MiB and 2 ms of upload, one Impostor row, one new mesh a Frame | Already built. Progressive arrival spreads the same work over more Frames |
| Ahead of time | Three layers: Packs carry generated entries for fixed Recipes, the menu warms the world's Recipes into the Asset Cache, and the rest generates on the fly behind Ladders | Steam processes Vulkan pipelines ahead, Unreal ships a DDC Pak (research §7). On-the-fly stays the base, because Recipes follow the world's Seed |

## API

```csharp
// Core: a Ladder is requested as one. Coarse rungs run 50 above the lane's band; a rung that integrates withdraws the coarser ones.
materials.RequestLadder([bark with { Size = 64 }, bark], priority, out LadderRequest ladder);
materials.SetPriority(ladder, projectedSize);

// Rendering: layers start with empty variants; instances of an empty one draw a sibling of their species, or nothing.
var layers = renderer.AddScatter(scatter, centre, [new ScatterVariant(Species: 0, VertexKind.Foliage), ...]);
layers.SetVariant(index, mesh);                         // fades in over 0.25 s where a Stand-in or nothing drew
layers.Wanted(eye, sizes);                              // per variant, its largest projected size: its priority

var coarse = new Material { BaseColorTexture = coarseAlbedo, Coarse = true };   // only a quick, uncached Impostor bakes from it
mesh.SetMaterials([fineBark, fineLeaves]);              // once the fine textures' tails are resident

Readiness r = forest.Readiness;                         // None < Placed < Visible < Settled
```

**Readiness** is one scale for every content kind, reported per kind and region:

- **Placed:** its Gameplay Output in its near reach exists, such as ground points, placements, skeletons, colliders or a Body Map.
- **Visible:** everything placed in that near reach shows itself or a Stand-in, at least at its coarse rung.
- **Settled:** everything in its whole reach is placed and at the rung and Detail Level its Views want, with Impostors baked. A variant no placed Node holds is wanted by no View, so its textures and Impostor don't count: only what is held streams and starts a bake, and a jump out of the forest would otherwise never settle (#314).

Each kind names its near reach. The sample's forest's is how far its trees draw as real meshes before their Impostors take over, at the current Quality (the maintainer's decision, 2026-12-19): each tree mesh's bounding sphere, at the trees' largest scale, times the camera's focal length and the Quality's Detail Level factor (2^-(DetailBias + FarDetailBias)), over the mesh's last level's switch height, the largest over the trees (`Forest.MeshReach`), known once every tree's Generator output exists or failed. Nodes whose centres lie up to three quarters of a Node's side beyond it count, as they may hold trees inside it, and a Node counts from its first drawn Frame, as it starts to fade in: a fade never gates Readiness, since a test's clock may stand still while it waits for one. The far Nodes count only towards Settled. `Forest.Readiness` replaced `Forest.IsSettled`, which became Settled.

## Every kind of generated content

The Ladder, Stand-in, Gameplay stage and Readiness of each kind are in [progressive-content-kinds.md](progressive-content-kinds.md). It covers every kind, from terrain to generative AI. Two kinds are already coarse first: terrain through its Detail Levels, and the planet Bake through its coarse map. Generative AI's fallback is already required. A new Generator's design doc names all four, or says why it needs none ([generator-contract.md](generator-contract.md#progressive-arrival)).

## What the sample changes

- `Forest` makes its CPU layers and canopy at once. `ForestAssets` asks per variant and fills variant slots as meshes are made, one a Frame, each once its own output and a rung of each of its materials exist.
- Materials are Ladders: trees first draw with 64² bark and twig maps, then swap to 1024² once the fine textures' tails, the same 64², are resident, and sharpen as their levels stream. That is the streamed Tail, so the swap needs no fade.
- Order: in the Ground band, the plan, the Clumps, the Nodes with grass and every variant's coarse rungs and mesh, beside the Surface Chunks; in the Placement band, the other Nodes; in the Assets band, the fine maps, three at a time. The near work by its distance over the grass's reach, the far Nodes over the forest's, the Assets by their nearest instance. The streamer starts once the Clumps exist, as it places grass with each Node.
- The canopy's shape comes from the tree Recipes' crown radius and height.
- The forest streamer's builders, `ForestAssets`' threads and the terrain's threads are one pool (PC1).
- The main menu warming the forest's Recipes into the Asset Cache is PC4's.

## Tests and Scripted Runs

- **Players wait for nothing.** Play starts once the ground under the camera is Placed. A test or Scripted Run waits on the Readiness its question needs: screenshots and goldens on Settled, as `--settle` does today, and start-up checks on Visible.
- **Behaviour tests** (CPU, fake time, a Generator that finishes only when told): the forest draws a Stand-in before its own variant exists; a coarse rung integrates before its fine one; an arrival fades over the 0.25 s; a run started while the Authority is behind completes, but none starts until the Ticks catch up. That is four test methods, each extending the nearest existing class.
- **Scripted Runs** keep `--settle` for screenshots, and `--measure 0:` gains the time to the first tree drawn, from Play and from its Node's placement, to Visible and to Settled.

## How it is measured

On the laptop, a relative before and after, cold and warm, with `--measure 0:` from Play ([sample-measuring.md](sample-measuring.md)):

| Measure | Today (laptop) | Proposed bar |
| --- | --- | --- |
| First tree drawn, cold / warm | 10.3 s / about 1.0 s (Assets made) | ≤ 1 s / ≤ 0.5 s |
| Visible, cold | not recorded | ≤ 3 s |
| Settled, cold / warm | 41.3 s / 14.1 s | no worse |
| Terrain complete, cold / warm | 3.35 s / 1.75 s (PC1) | ≤ 15 s / ≤ 2.5 s: risk 12's warm bar was 2 s until the maintainer let the near forest run ahead of far terrain, which draws the first trees about a second sooner (2026-12-22) |
| Frames below 60 fps from Play to Settled | 352 cold on the RTX 5090 (M3) | 0 caused by Generation work: integration and uploads within their budgets |
| Catch-up Ticks during start-up | not recorded | 0 |

**The bars count on the NativeAOT build** (maintainer, 2026-12-22): players get it, and it has no JIT warm-up. A JIT run is a development figure, good for a before and after of one change but not for meeting a bar. The NativeAOT build meets those for first trees, Visible and terrain, [cold](../plans/nature-results-startup.md#the-cold-start-in-the-nativeaot-build) and [warm](../plans/nature-results-startup.md#the-warm-start-in-the-nativeaot-build).

The bars began as proposals [A]. The first slice records the missing numbers before it changes anything. The Bench adds `Material.*` at Size 64 to check the 1/256 estimate, since the twig bake's raster may not scale with texels.

## Not in scope

- GPU generation of Visual Output (Horizon's placement), which has its own design ([procedural-content.md](procedural-content.md#scatter)).
- Mesh Detail Levels as separate Recipes. A whole tree costs 30 ms, so a mesh ladder buys nothing yet.

## Where the slices live

ADR 0031 was accepted on 2026-12-18, and the slices were placed:

1. **PC1, the pool and the throttle (Core, app-host):** in the Nature foundation, merged with risk 12's terrain-streaming session ([plan](../plans/nature-foundation.md), [brief](../plans/nature-foundation-sessions-content.md#pc1-one-generation-pool-and-the-throttle)).
2. **PC2, the sample's forest arrives progressively (Rendering, sample):** in the Nature foundation after PC1 and N5d, before the Worlds phase ([brief](../plans/nature-foundation-sessions-content.md#pc2-the-samples-forest-arrives-progressively)).
3. **PC3, Gameplay stages (Procedural):** colliders of trees, bushes and rocks built ([characters.md](characters.md#what-stands-on-the-ground)), skeletons not; M4, with Zones and Jolt, the first consumer of trees' colliders ([roadmap](roadmap.md#carried-over)).
4. **PC4, ahead of time (Cook, sample):** M4, or any time after PC2 ([roadmap](roadmap.md#carried-over)). It is the cheapest cold-start win, but it hides the problem PC2 solves, so it follows PC2.
