# Nature foundation results: progressive content

What the progressive-content sessions of the [nature foundation](nature-foundation.md) built and measured, PC1 and PC2 ([briefs](nature-foundation-sessions-content.md#pc-progressive-content), [design](../design/progressive-content.md), [ADR 0031](../adr/0031-nothing-waits-for-a-whole-set.md)).

## PC1. One Generation pool and the throttle

**Result:** Built ([threading.md](../design/threading.md), [app-host.md](../design/app-host.md#worker-schedulers-and-the-core-split), [terrain-streaming.md](../design/terrain-streaming.md#streaming)). Risk 12's terrain-streaming session is merged in.

- **One pool** (`game.Generation`, `GenerationPool`): the forest's Generators, its plans and Node builds, and the terrain's Surface Chunks share one set of Generation threads. Each front end takes a `GenerationLane` and gets back only its own finished requests. The order is a band, then the priority: Ground (Surface Chunks), then Placement (Scatter Nodes), then Assets (Generators).
- **Size:** in play, half the cores the owner threads leave, rounded up, plus two threads kept for the Ground band; in menus and while paused (`Boosted`), every core but the owners'. On 16 cores that is 10 in play, 15 boosted, against 23 before.
- **Kept threads:** nothing preempts a run. Without them, the forest's cold materials held all eight pool threads for 2 s and the first Surface Chunk waited for one to end.
- **Throttle:** the Authority holds the pool from a batch of more than one due Tick until it catches up: no new run starts, and a running one pauses at its next stage edge. It lets go after a second of Ticks still behind, so a Tick that always overruns never starves the world.
- **Request order:** the terrain asks for each View's best new Nodes first, in view before the margin and nearer before farther, into the in-flight cap's room. Before, the cap filled in selection order.

**Measured** on a laptop RTX 3070 (115 W): `--measure 0:` from Play, High, Photoreal, SDR, 1920 × 1080, vsync. One run a side, cold (an empty Asset Cache) then warm, alternating, as the differences are large. Before is main with the thread counts recorded (`16932bf`), after is the branch head (`8b9c3fe`). Each run took 60 s cold and 25 s warm of wall time. Start-up shows the forest's Assets, Node placement and Impostor bakes all finish before Settled; the walk is not measured.

| | Before, cold / warm | After, cold / warm | Bar |
| --- | --- | --- | --- |
| Terrain complete | 3.61 s / 4.58 s | **3.35 s / 1.75 s** | under 15 s / under 2 s (risk 12) |
| First terrain Node drawn | 0.14 s / 0.08 s | 0.54 s / 0.28 s | none |
| Forest Assets | 10.0 s / 1.08 s | 9.61 s / 2.24 s | 20 s / 2 s (M3) |
| Settled | 44.9 s / 14.5 s | 43.5 s / 16.0 s | no worse than before |
| Frames slower than 60 fps | 163 / 12 | 107 / 8 | none caused by Generation |
| Generation threads | 23 | 15, 10 in play | recorded |
| Process threads at Settled | 95 / 75 | 86 / 69 | recorded |
| Catch-up Ticks | none: the sample hosts no Authority | none | 0 |
| Chunks integrated per integrating Frame | 2.0 / 1.8 | 2.3 / 4.6 | |

- **Terrain:** warm, the ground no longer competes with the forest's twelve Node builders, and now completes 2.8 s sooner. Cold, it beats its two threads of before by a little.
- **Settled is measured against this branch's before,** not N4a's 41.3 s and 14.1 s: N5d's generated twigs and bark had already moved it to 44.9 s and 14.5 s here ([nature-results-content.md](nature-results-content.md)). Cold Settled is 1.4 s better.
- **Warm Settled is 1.5 s worse,** and that is the strict band order: Surface Chunks run ahead of the forest's Assets, so the Assets end 1.2 s later (2.24 s against 1.08 s), and the forest starts placing its Nodes only once every Asset exists. PC2 fixes it: it places Nodes, which are Gameplay Output, as soon as Play starts, and draws variants as they arrive ([#211](https://github.com/ShyRed/CaelithasEngine/issues/211)).
- **First Node drawn** is 0.4 s later cold even with the kept threads, which restore the terrain's two threads of before. It was 2.17 s without them. The rest is not explained yet ([#191](https://github.com/ShyRed/CaelithasEngine/issues/191)).
- **Catch-up Ticks:** the sample is client-only, so the throttle never acts in it. It is tested with fake time (`GenerationSchedulerTests`).
- **One pool boosted by mistake:** a first after pair ran with all 15 threads in play, as the boost was left on from the main menu. Those runs are void; the boost is fixed and the pair was rerun.

**Smoke:** `dotnet test -c Release --project tests/CaelithasKingdoms.Tests --filter-trait Category=LocalGpu` on the laptop: Passed, 3 of 3.

**Changed from the plan:**
- Two threads are kept for the Ground band, on top of half the cores, which the plan did not have.
- `TerrainOptions` lost `Threads` and `Priority`: Surface Chunks build on the host's pool.

**Follow-ups:** [#189](https://github.com/ShyRed/CaelithasEngine/issues/189) (64 MiB scratch per concurrent run), [#190](https://github.com/ShyRed/CaelithasEngine/issues/190) (pool lanes never released), [#191](https://github.com/ShyRed/CaelithasEngine/issues/191) (first terrain Node 0.4 s later cold), [#211](https://github.com/ShyRed/CaelithasEngine/issues/211) (warm Settled, absorbed by PC2).

## PC2. The sample's forest arrives progressively

**Result:** Built, with three of the brief's bars missed ([progressive-content.md](../design/progressive-content.md), [gpu-culling.md](../design/gpu-culling.md#arrivals), [impostors.md](../design/impostors.md#bake)).

- **Ladders** (`GeneratorRequests.RequestLadder`): every forest material is its Recipe at 64², then as named. Coarse rungs, and meshes as one-rung Ladders, run 50 above the Assets band, ahead of every fine map. A rung that lands withdraws the coarser ones.
- **Stand-ins:** each CPU Scatter variant is a row of its own in the mesh table. Each Frame the cull points it at the variant's mesh, a resident sibling of its species, or nothing, so Nodes place from Play and no record changes when a mesh arrives.
- **Arrivals** fade over 0.25 s with the Fade Band's dither in every View. Shadow cascades swap halfway instead, a deviation from the brief ([#213](https://github.com/ShyRed/CaelithasEngine/issues/213)).
- **Material swaps:** a fine material swaps in once its textures' 64² tails are resident, so the swap shows the same texels and sharpens as levels stream: the streamed Tail, with no fade. `Material.Coarse` keeps Impostors from baking until then.
- **Order:** Impostors bake by projected size, then instance count. The canopy's shape comes from the tree Recipes.
- **Readiness:** `Forest.Readiness` reports Placed, Visible and Settled, and `--measure 0:` writes each.

**Measured** on a laptop RTX 3070 (115 W): `--measure 0:` from Play, High, Photoreal, SDR, vsync (FIFO), at the window's default 1280 × 720, as the sample has no size setting and PC1's 1920 × 1080 came from a harness. One run a side, cold (`--rebuild-cache`) then warm, before then after. Before is `dd6561a` (main with the new fields), after is `9726d89`. Wall time: about 60 s per cold run and 25 s per warm run.

| | Before, cold / warm | After, cold / warm | Bar |
| --- | --- | --- | --- |
| First trees drawn | 9.77 s / 2.23 s | **1.58 s / 1.65 s** | ≤ 1 s / ≤ 0.5 s: missed |
| Placed | 32.7 s / 16.0 s | 16.3 s / 15.5 s | |
| Visible | 32.7 s / 16.0 s | 16.3 s / 15.5 s | ≤ 3 s cold: missed |
| Settled | 42.9 s / 16.0 s | 45.8 s / 15.5 s | no worse: missed cold, met warm |
| Own meshes at a rung (after), every Asset (before) | 9.9 s / 2.3 s | 16.5 s / 2.1 s | |
| First terrain Node drawn | 0.57 s / 0.25 s | 0.26 s / 0.28 s | |
| Terrain complete | 3.42 s / 1.75 s | 1.52 s / 1.86 s | |
| Frames slower than 60 fps | 243 / 11 | 235 / 10 | 0 from Generation: not shown |
| Worst Frame | 67 ms / 36 ms | 63 ms / 48 ms | |

- **First trees** wait for the terrain: band order puts every Surface Chunk ahead of the forest's plan and Nodes, and the first trees draw just after the terrain completes (1.52 s and 1.58 s cold). Meeting 0.5 s needs the nearest Nodes and their meshes to run before far Surface Chunks.
- **Visible** requires every Node in reach placed: 2,556 Nodes at High, which take 15.5 s even warm, bound by the Node builds on the pool. Before PC2 they took the same 16 s once the Assets existed. Visible at 3 s needs much cheaper Node builds, or a Visible measured over a nearer region.
- **Settled cold** is 2.8 s later: the fine maps (2 s each) now wait behind the 15 s of Node builds, and the Impostors wait for the fine maps. Before, the maps ran first, while nothing else ran.
- **The last own mesh** arrives at 16.5 s cold: coarse rungs and meshes run in the Assets band's upper half, still below Placement, so most wait for the Node builds. The first ones arrive within the first 1.6 s and stand in for their siblings meanwhile.
- **First terrain Node** cold is back from 0.57 s to 0.26 s: the first second now runs only 10 to 17 ms coarse rungs and 30 ms meshes, not 2 s material runs. That answers [#191](https://github.com/ShyRed/CaelithasEngine/issues/191).
- **Bench:** a compressed material at 64² costs 10 to 17 ms against 1.7 to 3.2 s at 1024², 1/170 to 1/200, close to the design's 1/256 (`Material.*Compressed64`, on the RTX 5090's desktop).

**Smoke:** `dotnet test -c Release --project tests/CaelithasKingdoms.Tests --filter-trait Category=LocalGpu` on the laptop at `9726d89`: Passed, 3 of 3.

**Changed from the plan:** shadow cascades swap at an arrival's midpoint ([#213](https://github.com/ShyRed/CaelithasEngine/issues/213)). The streamer starts once the grass's Clumps exist, as it places grass with each Node. `Material` stays immutable: a swap is `Mesh.SetMaterials`.

### PC2's second round

The maintainer asked for three changes (2026-12-19): the nearest forest ahead of far terrain, on one scale; the fine maps beside the Node builds; and a fade-in for newly placed Nodes.

- **One scale:** the plan, the Nodes within the grass's reach, the Clumps and every variant's coarse rungs and mesh run in the Ground band, each by its distance over the near forest's reach, as the terrain takes its own. The threads kept for Ground stay the Surface Chunks' own (`GenerationLane` kept lanes), and a free kept thread takes the best Surface Chunk past a blocked head.
- **Fine maps** run in the Placement band, at most three at once, nearest first.
- **Nodes** fade in over 0.25 s from their first drawn Frame (`GroupView` row 1 w).

Measured as above, at `c80c9b8`, one run a side. The final head `ae67d62` changes only failure handling, a cap that stays 3 on the laptop and a cheaper scan.

| | Before, cold / warm | Round 1, cold / warm | Round 2, cold / warm | Bar |
| --- | --- | --- | --- | --- |
| First trees drawn | 9.77 s / 2.23 s | 1.58 s / 1.65 s | 1.70 s / 1.69 s | ≤ 1 s / ≤ 0.5 s: missed |
| Visible | 32.7 s / 16.0 s | 16.3 s / 15.5 s | 29.9 s / 16.1 s | ≤ 3 s cold: missed |
| Settled | 42.9 s / 16.0 s | 45.8 s / 15.5 s | **41.7 s** / 16.1 s | no worse: met cold, warm within 0.15 s |
| First terrain Node drawn | 0.57 s / 0.25 s | 0.26 s / 0.28 s | 0.26 s / 0.29 s | no regression |
| Terrain complete | 3.42 s / 1.75 s | 1.52 s / 1.86 s | 1.64 s / 1.86 s | no regression from 1.75 s warm: 0.11 s over |
| Frames slower than 60 fps | 243 / 11 | 235 / 10 | 198 / 5 | |

- **First trees** still draw as the terrain completes: the forest's nearest trees stand 100 m and more from the treeless start, so on one scale with the terrain they rank behind most of the ground in view. In the capture, where the terrain was already resident, the replanted forest edge showed 1.2 s after the replant.
- **Visible** moved from 16.3 s to 29.9 s cold: three fine maps of about 2 s each now share the pool with the Node builds, which took every thread before. Warm it holds at 16.1 s. The maintainer then narrowed Visible to near trees (below).
- **Settled cold** is back under main's 42.9 s.
- A first second-round head (`caab27e`) divided the near forest by the whole forest's reach and let it take the kept threads: terrain complete rose to 3.24 s cold and 2.13 s warm. The review caught it, and `c80c9b8` fixed it.

### Near-only Visible

The maintainer approved the round-2 capture and decided Visible's definition on 2026-12-19: near trees only. Placed and Visible now look at the Nodes within `Forest.MeshReach`, how far trees draw as real meshes before their Impostors at the current Quality: 236 m at High with the sample's 65° field of view. Far Nodes count only towards Settled. A Node counts from its first drawn Frame, as a fade-in never gates Readiness: the LocalGpu tests' clock stands still while `--settle` waits, and a first head that waited for fades (`cae60f1`) hung there.

Measured as above, one run a side. `cae60f1` gated Visible on the fades; `288d4a1` is the final behaviour. "First trees" now counts trees only, where the earlier rows also counted shrubs and rocks.

| | `cae60f1`, cold / warm | `288d4a1`, cold / warm | Bar |
| --- | --- | --- | --- |
| First trees drawn, from Play | 3.26 s / 2.09 s | 3.39 s / 2.02 s | ≤ 1 s / ≤ 0.5 s: missed |
| First trees drawn, from their Node placed | 1.56 s / 0.02 s | 1.90 s / 0.00 s | the maintainer picks the bar |
| Placed (near) | 2.48 s / 2.40 s | 2.56 s / 2.39 s | |
| Visible (near) | 3.65 s / 2.66 s | 4.16 s / 2.39 s | ≤ 3 s cold: missed |
| Settled | 41.4 s / 16.0 s | 41.9 s / 15.9 s | met |
| Terrain complete | 1.48 s / 2.06 s | 1.54 s / 2.01 s | |
| Frames slower than 60 fps | 216 / 6 | 194 / 8 | |

- **Cold Visible** waits for the tree meshes: the last made at 3.8 s and 4.3 s in the two runs, against Visible at 3.65 s and 4.16 s. The two cold runs differ by half a second, more than the fix can move. Warm Visible is the near Nodes' placement, 2.4 s, behind the terrain on one scale.
- **First trees from their Node** take 0.00 s warm, as the meshes already exist, and 1.6 to 1.9 s cold, the time to make the first tree meshes after their Node is placed.

### Near forest ahead of far terrain

A start-up slice for [#219](https://github.com/ShyRed/CaelithasEngine/issues/219) and [#218](https://github.com/ShyRed/CaelithasEngine/issues/218) ([#295](https://github.com/ShyRed/CaelithasEngine/pull/295)). The second round's order never took effect: Surface Chunks counted against the threads the kept ones leave, so once the terrain filled the pool the forest's plan waited for terrain complete ([threading.md](../design/threading.md)). With that fixed, the near Nodes' builds and their 64² rungs take shared threads ahead of far Surface Chunks, capped at three near builds and two coarse rungs at once.

On the laptop at 1920 × 1080, High, Render Scale 67%, Photoreal, TAA, SDR, `--measure 0:` from Play, alternating launches, 4 cold and 3 warm a side; medians with their ranges:

| | Before, cold / warm | After, cold / warm | Bar |
| --- | --- | --- | --- |
| First trees drawn | 3.27 s (3.04–3.40) / 2.04 s (1.99–2.13) | 2.91 s (2.87–2.98) / 0.93 s (0.83–1.07) | ≤ 1 s / ≤ 0.5 s: missed |
| Visible (near) | 4.13 s / 2.35 s | 3.99 s / 2.47 s | ≤ 3 s cold: missed |
| Settled | 40.6 s / 17.0 s | 39.8 s / 17.1 s | no worse: met |
| Terrain complete | 2.14 s (2.00–2.18) / 1.86 s (1.74–1.93) | 2.48 s (2.39–2.50) / 2.31 s (2.14–2.40) | ≤ 15 s / ≤ 2.5 s |

- **The terrain bar moved:** the maintainer accepted the slower terrain for trees about a second sooner and relaxed risk 12's warm bar from 2 s to 2.5 s on 2026-12-22.
- **The 64² tree rungs now set both forest bars:** a leaves rung takes 1.8 to 4.0 s cold in the game, and cold Visible lands just after the last one ([#293](https://github.com/ShyRed/CaelithasEngine/issues/293), [#294](https://github.com/ShyRed/CaelithasEngine/issues/294)).
- Settled stills match main within main's own run-to-run noise.