# Threading

Status: `JobGraph`, the `Simulation` and `Frame` schedulers, and the Authority thread with its Tick loop are built (M0 slices 4 to 7); the `Streaming` scheduler is built (M1, priorities in M2 slice 7); the `Generation` pool is built (Surface Chunks in M2, Generators in M3 slice 3, one shared pool with the throttle in PC1) · Package: `CaelithasEngine.Core`

Which thread owns what, which schedulers run jobs, and what happens in each Frame and Tick. Split out of [architecture.md](architecture.md). The host that creates the schedulers is in [app-host.md](app-host.md).

| Thread | Owns | Runs |
| --- | --- | --- |
| Main | Platform events, input, UI, the client world, render graph recording and submission | The **frame**: variable rate, vsync or capped |
| Authority | Authoritative world, Zones' physics scenes, Session state | The **tick**: fixed rate (default 30 Hz) with capped catch-up (max 5 ticks), so a hitch never becomes a spiral |
| Audio | The audio device | Every 5 ms: applies commands, ramps gains, refills streams |
| Microphone | Capture device (only while Voice Chat is on) | Reads 20 ms frames, encodes them and hands them to the main thread |
| Workers | Nothing long-lived | Jobs from the schedulers below |

Worker schedulers, one per latency class, so a long batch never blocks urgent work:

| Scheduler | Work | Priority |
| --- | --- | --- |
| `Simulation` | Physics steps, Replication encoding, Interest updates (none built on it yet) | The host's worker priority, inside the tick budget |
| `Frame` | Culling preparation, animation, command recording in parallel (none built on it yet) | The host's worker priority, inside the frame budget |
| `Generation` | Generators (`GenerationScheduler`), Surface Chunks (`SurfaceChunkScheduler`) and a game's own work, such as Scatter Nodes, on one pool (`game.Generation`, `GenerationPool`) | Below normal; by band (Ground, then Placement, then Bodies, then Assets; a Ladder's coarse rungs in its scheduler's `CoarseBand`), then best priority first, each band's front ends on one scale, a distance over their reach; a front end may put near work in a higher band (`GenerationLane.Enqueue` with a band), as the forest does its nearest Nodes; held while the Authority has catch-up Ticks pending ([progressive-content.md](progressive-content.md)) |
| `Streaming` | File reads, decompression, transcoding, screenshot encoding and writes (a recording's PNGs have two encoder threads of their own, so they never queue ahead of loads) | Below normal, I/O-bound, best priority first within a byte budget |
| Impostors | Finishing a baked atlas: dilation, mips, BC7 and the cache write (`ImpostorWorkers`, a `TaskScheduler` of the renderer's own, its threads started by the first bake) | Lowest, below Generation, on as many threads as the boosted pool. Only on Windows: .NET gives threads no priorities on Linux, where they compete as equals ([#381](https://github.com/ShyRed/CaelithasEngine/issues/381), [impostors.md](impostors.md#decisions)) |
| `Paths` | Pathfinding searches and navmesh tile builds | Normal, small budget per tick |
| `AI` | Blocking HTTP calls to language model and image endpoints (2 threads) | Below normal, never awaited by the frame or tick |

`Simulation` and `Frame` are BRUTAL `JobScheduler`s, each owned by one thread (the Authority, the main thread) and fed by `JobGraph`s: a job's wave is one more than its deepest dependency, each wave is one batch, and the owner runs one job of each wave itself. A job that throws on a BRUTAL worker ends the process, so `JobGraph` catches it and rethrows on the owner. The background schedulers need work that arrives while other work runs, priorities and cancellation, which BRUTAL's batches can't do. They are engine-owned worker threads with priority queues, built with the first feature that needs each. The Generation pool runs on a `StreamingScheduler` with lanes, so each front end takes back only its own finished requests, and bands ahead of priorities. Nothing preempts a run, it only [pauses where it says so](#where-a-run-pauses), so the pool keeps two more threads for the Ground band (`GenerationPoolOptions.GroundThreads`): other lanes' requests start only while they hold fewer than the threads the kept ones leave, so a Surface Chunk always has a thread of its own, as the terrain had before. When a menu closes and the idle boost ends, other runs may still hold more threads than play has; the Ground band's own lanes then still get their two, on top of them, until those runs end ([#291](https://github.com/ShyRed/CaelithasEngine/issues/291)). Surface Chunks may run on every thread, but a free thread still takes the best request by band and priority: counting them against the same limit made every other request, the forest's Ground band ones included, wait until the terrain finished ([#219](https://github.com/ShyRed/CaelithasEngine/issues/219)). A lane is given back with `GenerationLane.Dispose` and reused once its last request ends, and a scheduler keeps only as many scratch workspaces as the pool runs in play. The Authority holds it from a batch of more than one due Tick until a batch of one or a wait: no new request starts, and one running pauses between its stages. `Streaming` came first, with Assets in M1, and is `StreamingScheduler` (`game.Assets.Streaming`) since M2: two threads take the best request from a priority heap the owner thread can re-sort or cancel from, and stop a cancelled request at the next edge between read, decode and upload, never mid-read. Bytes count from a thread's pick until the owner releases the upload, against a budget (default 64 MiB); when the best request does not fit, the threads wait rather than skip it, so order holds. Reads are synchronous `RandomAccess` calls on these threads, never thread-pool hops. File work (Asset loads, screenshots, cache sweeps) runs ahead of every priority, first in first out. Order is strict, so low priorities may wait under steady high-priority load, by design ([asset-streaming.md](asset-streaming.md), [research](../research/asset-import-streaming.md#5a-read-order-memory-in-flight-and-file-options-slice-7)).

### Where a run pauses

A fine material map takes seconds, and while a few of them run nothing more urgent would get in ([#397](https://github.com/ShyRed/CaelithasEngine/issues/397)). So every Generator's run may give its thread back in the middle:

- **Where:** at `GenContext.PausePoint`, at every check for a cancel (`ThrowIfCancelled`) and between the chunks of `GenContext.For`. A Generator with one of them at least every 0.5 s needs nothing else, a game's own too. `GenerationRun.LongestStretch` tells a sink how long a run went without.
- **For whom:** a request of a higher band, or a run that takes several threads, if it waits for this very place. What would start there is asked of the functions that start every request. Never for a better priority in its own band: two would take turns, each with its memory held.
- **How:** it goes back into the queue with its band, priority and age, and its thread sleeps with all it holds, scratch memory included. Whoever picks it wakes that thread. It rises with whoever waits for it: the same Recipe asked for in a higher band moves it there, queued, running or asleep.
- **Why its thread sleeps** and doesn't run the urgent work itself: what is kept for each thread (`[ThreadStatic]`) would be overwritten in the middle of a run, and the run couldn't go on before that work has ended, though another thread is free. A thread made when first needed stands in for each that sleeps; at most as many sleep as runs could go in a menu, less the kept threads.
- **Steady urgent work can't hold it for ever:** once it has slept for 10 s in all [A], it takes the next free place, ahead of everything, and goes to its end without a pause. One such run goes at a time. So the last of several ends after 10 s, the wait for a free place, and what was left of each before it, at most about 2 s for a fine material map. What has never started may still wait for as long as more urgent work comes.
- **Its end:** a cancel wakes it at once, whatever the limits. A pool that ends lets it go on to its end, as everything queued.
- **Never while holding a lock** that other work may want: that work would wait for a run that waits for it. `CE0009` reports the plain cases.
- **Never inside a loop's body:** there `PausePoint` only looks for a cancel. Of a run that takes several threads a helper leaves between two chunks and never sleeps, so nobody waits for it at the loop's end.
- **The bits don't depend on it:** nothing a run reads can change while it sleeps.
- **What it gives** (2027-01-02, RTX 5090, High, no cache, by turns): with 8 logical processors a landing on another world had its exact ground after 26.8 s instead of 29.3 s, and the longest wait of ground work behind less urgent runs fell from 3.5 s to 0.05 s (two launches each). With all 16 only the waits fell, from 0.8 s to 0.04 s (one launch each). Home settled no later on either. A pause point where nothing waits takes 20 ns (Bench `Generation.PausePoint`).
- **What has no `GenContext`,** such as a game's own work on a lane, doesn't pause. Keep it short, or make it a Generator.
- **With scratch memory of its own** for a part, a Generator passes `context.With(scratch)` on. A context made anew never pauses.
- **Which band:** a run that a player waits for belongs in a band that says so. In a lower one it now gives way, where it once kept its thread by luck: the sample's textures for the ground of a landing came seconds later until they were asked for in the Ground band, as a Ladder's only rung (`CoarseBand`), which never takes the kept threads.

### Runs that take several threads

A Bake's stage takes seconds, too long for one thread and too long to stand in anybody's way ([#378](https://github.com/ShyRed/CaelithasEngine/issues/378)). A scheduler made with `GenerationOptions.Team` may share a run's loops (`GenContext.For`) among several pool threads:

- **One such run goes at a time** over the whole pool, the most urgent. In play it has at most half of the threads that aren't kept, 1 to 4 (`GenerationPoolOptions.TeamThreads`), and in menus all that aren't kept. A more urgent one takes over at the next chunk, unless ground waits; the other sleeps and goes on afterwards. Two can sleep like this; a third takeover waits for the running one to end.
- **Its further threads give way at every chunk edge.** One leaves when a waiting request that ranks ahead can't start without it, by the rule that starts every request, so no second rule can disagree. When a menu closes, threads above play's share leave the same way.
- **Its own thread goes ahead of all but the ground,** at the start of each stage too, so a Bake goes on beside a whole forest. For ground that waits it leaves as well, and is back once that has its threads. (When it queued like any other request, a Bake of 9 s took 41 s.) Where only one thread isn't kept, a new run waits its turn by band.
- **Its working arrays are lent** (`GenContext.Rent`) and taken back when the run ends, so a Bake makes little garbage. Memory kept past the run throws when it is read ([#398](https://github.com/ShyRed/CaelithasEngine/issues/398)).
- **The bits don't depend on it.** Chunks follow from the count and the grain alone, and each writes only its own cells.
- **A held pool** starts no chunk, and a cancel ends a run at its next chunk edge, asleep or not. A loop ends only once no thread is inside a chunk.

Measured with the W0a spike's Bake ([results](../plans/worlds-results-runtime.md#w2b-the-bake-during-play)).

The host creates `Simulation` and `Frame` and splits the cores between them, so an Authority and a client in one process don't oversubscribe. Workers run below normal priority in games and at normal priority in tests ([app-host.md](app-host.md#worker-schedulers-and-the-core-split)).

Rules: no `async`/`await` or `Task` in the frame or tick. Workers receive immutable inputs and return results through queues that the owner drains. `Task` is fine at the edges: file dialogs, HTTP to AI endpoints, process start-up.

### The memory of runs

`GenContext.Rent` and the `GenScratch` of every run take blocks from one place, the pool's `GenBlockPool`, shared by all its schedulers.

- **Who owns a block:** the run that took it, until it ends by any path, also while it sleeps. Otherwise the pool.
- **How much a run gets:** what its Generator asks for. `GenerationOptions.ScratchBytes` is a limit that costs nothing. Blocks double from 1 to 16 MB, and a larger take gets one of its own, so a run may hold a few times what it uses at worst. Whether a take fits the budget never depends on that.
- **What stays:** at most 128 MB that lie unused, and none of it longer than 10 s. Blocks that runs hold come on top. Letting go means that nothing holds it any more: the next full collection frees it.
- **Used again means dirty.** `Take` and `Rent` clear what they hand out, so no Generator sees what another left.
- **Never use a span past its run or a `Reset`:** its block may already belong to another run, of any scheduler, and both would write it. Native memory would be free at once, but such a fault would then hit freed memory.
- **Not from there:** a `GenScratch` that a Generator makes itself, and that of an inline Generator, which its scheduler keeps.

## The frame and the tick

```text
Frame (main):  platform events → Actions → apply Asset loads → receive (budgeted) → predicted ticks
               → interpolate → Frame Systems → extract → render graph → present → audio commands
Tick (Authority): receive inputs → simulation systems → physics per Zone → Interest
                  → Replication encode → send
```

This is the design. Not built yet: receive and predicted Ticks, the extract, audio commands, and in the Tick Replication and Interest. The sample sets cameras, meshes and lights on `Renderer` directly, and its player's physics runs on the main thread.

The Authority thread starts in `EngineApp.Run()`, not when the app builds: until then the building thread owns the World, so Features can add Tick Systems and entities without locks ([app-host.md](app-host.md#the-authority-and-tick-systems)). The thread waits for the next Tick on a timer from the app's `TimeProvider`, which a stop request also wakes. On Windows the default timer resolution is about 15.6 ms, so a Tick can start up to that late; `TickClock` keeps the average rate exact. Tighter pacing waits until the Bench measures real Ticks.

Prediction runs the same fixed-step code on the client that the Authority runs ([networking.md](networking.md)). The render graph is to read only the extract, so that the next frame's simulation can overlap GPU work. Neither prediction nor the extract is built yet.
