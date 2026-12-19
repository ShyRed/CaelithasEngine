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
