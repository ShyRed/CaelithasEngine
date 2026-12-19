# Generation Scheduler research (M3)

Date: 2026-12-14. Legend: [V] = fetched and checked this session; [S] = secondary source or a search summary of a primary page that did not render for our fetch tool; [M] = from memory, re-verify.

How other engines merge duplicate requests for one key, cancel them, and keep a cancelled job from leaving a partial cache entry. Builds on [cook-keys.md](cook-keys.md) (the key) and [asset-cache.md](asset-cache.md) (the atomic write). Unreal's source is private and its API pages did not render for `WebFetch`, so Unreal claims rest on search summaries [S] and memory [M].

## 1. Unreal Engine: Derived Data Cache

**Findings**
- Every DDC call takes an `FRequestOwner`. The owner has a priority, `Cancel()` for active and future requests, `SetPriority()`, `Wait()`, `Poll()`, and `KeepAlive()`. A destroyed owner cancels its requests unless `KeepAlive` was called. [S] https://dev.epicgames.com/documentation/unreal-engine/API/Developer/DerivedDataCache/FRequestOwner?lang=en-US
- `EPriority` runs Lowest, Low, Normal, High, Highest, Blocking. Lowest is for speculative requests. Blocking is for when the caller waits before doing other work. [S] https://dev.epicgames.com/documentation/unreal-engine/API/Developer/DerivedDataCache/UE__DerivedData__EPriority?lang=en-US
- Priority belongs to the owner, not the key. Two owners asking for one key are two requests with two priorities. The pages we could read do not say that the cache merges them. [S] same pages.
- Cancel is cooperative. Requests must not return from `Cancel` or `Wait` until their callbacks finished, and new requests are expected to check `IRequestOwner::IsCanceled()`. A cancelled `ICache::Get` still calls back for every request, as cancelled. [S] https://dev.epicgames.com/documentation/unreal-engine/API/Developer/DerivedDataCache/IRequest/Cancel?lang=en-US
- `ICache` may be called from any thread and may complete out of order. [S] https://dev.epicgames.com/documentation/unreal-engine/API/Developer/DerivedDataCache/ICache?lang=en-US
- The older backend chain had an async-put wrapper that keeps a map of puts not yet written, so a get for a key still being written is served from memory. [M] `FDerivedDataBackendAsyncPutWrapper`; not verified.
- Across processes there is no merge. Two editors can both miss, both build and both write. The store is content-addressed, so the second write is the same bytes. Shared and Zen tiers make later misses rarer, not simultaneous ones. [M]
- Whether `UE::DerivedData::IBuild` merges equal in-flight builds could not be verified. [M]

**Recommendation**
- Copy the owner idea: one handle that cancels everything its holder asked for, with a priority.
- Do not copy per-requester priority without a merge rule. We define one: the best (highest) of the requesters.
- Accept duplicate work across processes. Atomic replace makes the race harmless (asset-cache.md section 1).

## 2. Houdini Engine and PDG

**Findings**
- `HAPI_CookNode` "may trigger cooks on other nodes if they are connected". In threaded mode it returns at once and "All other API calls will block until the cook operation has finished". The result is read with `HAPI_STATUS_COOK_RESULT` when done. [V] https://www.sidefx.com/docs/hengine/group___nodes.html
- That page does not say what a second `HAPI_CookNode` on a node that is cooking does, and does not list a cancel call. [V] same page.
- Cook state is polled: `HAPI_GetStatus(HAPI_STATUS_COOK_STATE)` returns states such as `STARTING_COOK` and `COOKING` until ready. `HAPI_Interrupt` and `HAPI_CancelPDGCook` are said to cancel. [S] https://www.sidefx.com/docs/hengine/_h_a_p_i__assets.html and https://www.sidefx.com/docs/houdini/hapi/index.html
- A node cooks once until something dirties it, then cooks again on demand. This is the in-memory cache, with the node as the key. [M]
- PDG dedups by output file, not by in-flight work. Cache Mode "Automatic" (default) writes the file only if missing. "Read Files" marks an item cooked if the file exists and failed if not. "Write Files" always recooks. [S] https://www.sidefx.com/docs/houdini/nodes/top/ropfetch.html and https://www.sidefx.com/forum/topic/74541/
- PDG's default check is only that the path exists. It cannot tell whether the file is right. A custom cache handler returns Hit, Miss or Skip per file tag. [V] https://www.sidefx.com/docs/houdini/tops/custom_tags.html
- A missing upstream file invalidates downstream items' caches. [S] same ROP Fetch page.

**Recommendation**
- Houdini shows the cost of a name-only cache check: it trusts any file. Our entry carries its own key and content hash (asset-cache.md), so a hit is verified.
- Houdini's blocking and unclear duplicate-cook behaviour is what the in-flight table avoids: a duplicate request must never block and never start a second run.

## 3. Prior art for merge, refcount and one shared queue

**Findings**
- Godot `ResourceLoader`: a second `load_threaded_request` for a path already loading does not start a load. `_load_threaded_request_reuse_user_token` finds the token in `user_load_tokens` and increments `user_rc`. A different spelling of the same local path attaches to the existing `thread_load_tasks` entry. [V] https://raw.githubusercontent.com/godotengine/godot/master/core/io/resource_loader.cpp
- Godot releases by `load_threaded_get`, which decrements `user_rc`. At zero it erases the user entry and unreferences the token. The code shown has no per-request cancel and no cancel on zero. The task runs to the end. [V] same file.
- Godot tracks one table by one string key under one mutex (`thread_load_mutex`). Status and progress are read from the shared task, so every requester sees the same state. [V] same file.
- Unity Addressables: calling `LoadAssetAsync` three times with one address returns three handles over one operation with a ref-count of three. `Release` decrements. At zero the asset can unload. [S] https://docs.unity3d.com/Packages/com.unity.addressables@1.15/manual/MemoryManagement.html
- Unity's docs for 1.13 and 1.15 differ on whether the cached operation is reused. Both agree the count rises. [S] https://docs.unity3d.com/Packages/com.unity.addressables@1.13/manual/MemoryManagement.html
- Unreal PCG: `FPCGGraphExecutor` holds a graph compiler, a graph cache, and task maps in states Scheduled, Ready, Active. Node results are cached by a CRC of inputs and settings (`FPCGCrc`, `IPCGGraphCache`). PCG schedules its own tasks. It does not share a queue with terrain. [S] https://dev.epicgames.com/documentation/unreal-engine/API/Plugins/PCG and https://zhuanlan.zhihu.com/p/31234726976
- Official PCG pages give only the cache API surface. The scheduling flow comes from a community walk-through, not Epic. [S] same sources.
- We found no engine that runs terrain chunks and other procedural content on one queue by design. Unreal terrain, PCG and DDC each have their own. [M]

**Recommendation**
- The pattern is proven: one in-flight table by key, a requester count, release by handle. Godot and Unity both do it.
- Add what both lack: priority from the best requester, and cancel when the count reaches zero. Neither verified source cancels running work on zero.
- Do not read "no shared queue elsewhere" as a reason to split. It is the usual cost of separate subsystems: each sizes its own thread pool.

## 4. Cancellation and partial writes

**Findings**
- Godot writes a file to a same-directory temp name made with `mkstemp` (`path + "-XXXXXX"`), copies permissions, and renames it over the target in `_close()`. Only plain `WRITE` mode does this. [V] https://raw.githubusercontent.com/godotengine/godot/master/drivers/unix/file_access_unix.cpp
- If a Godot file is never closed cleanly, the rename does not happen and the target stays as it was. The temp file may remain. [V] same file, from `_close()` being the only rename site.
- PDG treats a file as the work's result: "exists" means cooked, so a half-written file would pass the check. [S] https://www.sidefx.com/docs/houdini/nodes/top/ropfetch.html
- Unreal's cancel returns only after callbacks finished, and the cancelled get still calls back as cancelled. Nothing is published on cancel. [S] https://dev.epicgames.com/documentation/unreal-engine/API/Developer/DerivedDataCache/IRequest/Cancel?lang=en-US
- Our own cache already does temp file, flush, close, `File.Move(overwrite: true)` (asset-cache.md section 1), so no reader sees a partial entry.

**Recommendation**
- The guarantee comes from order, not from cleanup: write only after the work returns, and rename last. A job that was cancelled never reaches the write.
- Make cancel a request that is checked at stage boundaries, and let a stage finish. Never kill a stage mid-write.
- Sweep stale `*.tmp` files left by a crash at startup, as Godot's leftover temp files show the need. [M]

## Recommendation for our design

- **(a) One scheduler or two.** Keep two front ends. `SurfaceChunkScheduler`'s builds reuse buffers the owner hands back and are never cached; a key table, a cache read and an immutable output would add cost to a path built to avoid them. Ideally both share one pool of Generation threads, so they cannot oversubscribe the cores, and then they must share one priority scale.
- **(b) Merge.** An owner-thread table keyed by the 128-bit Recipe key, with no lock, since workers never touch it. Each entry has a requester count; its priority is the highest asked. The last requester to withdraw cancels the run. Neither Godot nor Unity cancels at zero, so that part is ours.
- **(c) Cache read.** On a worker, as the run's first stage, after the owner's table lookup, so a key in flight never reads the disk twice. A hit skips the Generator.
- **(d) Cancel.** Checked at stage edges and by the Generator itself. Write the entry after `Generate` returns and before publishing, by the existing temporary file and rename, never after a cancel. A failed write logs and still publishes: the cache is disposable.

## Consequences for M3 slice 3

What the slice built, in `GenerationScheduler` and `GeneratorRequests<TRecipe, TOutput>` (Core):
- (b), (c) and (d) as recommended. A Recipe's requesters share one run and one Integration; `SetPriority` sets it outright for all of them.
- Each requester gets its own `GenerationRequest` (a slot and a generation, as `StreamingRequest` has), not a bare key. Withdrawing one twice, or after its run integrated, touches no later requester's run, and a failure lasts until every requester of the failed run withdraws.
- Each Generation thread rents one workspace, its scratch memory plus the buffer a cache entry is encoded into, so only as many encode buffers stay alive as there are threads.
- Cancellation reaches a running Generator through a `CancellationTokenSource` per reused run. A source cancelled mid-run is replaced on the Generation thread, so withdrawing allocates nothing on the owner.
- A withdrawal that lands after the run's last check, while the entry is written, leaves a complete, valid entry. No partial one is possible.
- An entry that no longer decodes is regenerated, not failed.
- (a) only in part: the Generation Scheduler has its own threads, beside `SurfaceChunkScheduler`'s. Sharing them needs the pool to hand each finished run back to its own front end; `StreamingScheduler` has one finished queue for one consumer. That, and one priority scale, wait for the host to budget the background workers ([app-host.md](../design/app-host.md#worker-schedulers-and-the-core-split)).

## Still open
- Does `UE::DerivedData::IBuild` merge equal in-flight builds? Needs the headers, which are private.
- What does a second `HAPI_CookNode` do while one runs? The page is silent.
- Is it cheaper to let a run past its first stage finish and cache it than to cancel it? Measure with a real Generator.
- ~~One priority scale for Surface Chunks (`-distance`) and Generators (size over distance), once they share threads.~~ PC1 (2026-12-19): a band, then the priority. Surface Chunks run in the Ground band, Scatter Nodes in Placement, Generators in Assets, and a priority compares only within its band. The values are spaced so PC2's Ladder rungs fit between ([progressive-content.md](../design/progressive-content.md)). Prior art for a fixed split rather than one scale: Unreal's `FScheduler::StartWorkers` takes separate foreground and background worker counts and priorities [V] (https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/Core/FScheduler), and Bevy splits its task pools by share of cores, IO and async compute 25% each, capped at 4 [V] (https://raw.githubusercontent.com/bevyengine/bevy/main/crates/bevy_app/src/task_pool_plugin.rs). Unreal's PSO precompile pool defaults to 75% of hardware threads and warns of frame drops from contention in play [V] (https://dev.epicgames.com/documentation/en-us/unreal-engine/pso-precaching-for-unreal-engine). Microsoft recommends below normal or lowest for CPU-heavy background threads [V] (https://learn.microsoft.com/en-us/windows/win32/procthread/scheduling-priorities); .NET's `Thread.Priority` is a no-op under Linux's default scheduler [S] (https://github.com/dotnet/runtime/issues/72246).
