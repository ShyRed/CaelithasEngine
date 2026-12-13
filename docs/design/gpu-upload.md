# GPU upload and residency

Status: built (M2 slice 11) · Package: `CaelithasEngine.Rendering` (`Streaming` namespace)

How cooked textures and meshes get from a Pack onto the GPU, and off it again, within a per-Frame upload budget and a memory budget. Split out of [rendering.md](rendering.md) ("Streaming") and [asset-streaming.md](asset-streaming.md), which give the goals. Research: [gpu-upload.md](../research/gpu-upload.md). Mechanics are in the XML docs of `GpuStreaming`, `Texture`, `Mesh` and the internal `StagingRing`.

## Shape

- `game.Rendering.Streaming` is the `GpuStreaming` service. It owns its own `StreamingScheduler` (two threads), as the Surface Chunk scheduler does, so GPU reads never queue behind Asset loads.
- `game.Assets.Load<Texture>("x.ktx2")` and `Load<Mesh>("x.mesh")` load through Rendering's loaders. A loader runs on a Streaming worker, reads the header (and, for a texture, decodes the **Tail**), then hands the new object to `GpuStreaming` through a queue. The main thread owns every residency field.
- `IAssetSource.TryOpen` gives loaders an `AssetReader` instead of the whole file. A stored Pack entry reads in place from the mapped file; a Zstandard entry decodes its frame per read; a loose file is read whole once. A texture keeps its reader, so its levels stream later without the file in memory.
- `Renderer.AddMesh(Handle<Mesh>, position)` draws a loaded mesh. Views want every streamed mesh they draw, and draw a unit cube while it is not resident. Textures are wanted with `Streaming.Want(texture, screenTexels)`; nothing samples them yet (materials come later).

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Upload path | One **Staging Ring**: a persistently mapped host buffer with a segment per frame slot, each the budget plus 64 KiB of alignment slack | A segment is free again when its slot's fence says the Frame finished; no allocation per upload |
| **Upload Budget** | 8 MiB and 2 ms of main-thread time per Frame (`StagingRing.DefaultBudgetBytes`, `DefaultBudgetTime`); a copy stages at most 1 MiB and the time is checked before each | 8 MiB in 2 ms is 4.2 GB/s, a third of PCIe 3.0 x16, and holds two 2048² BC7 base levels (research section 5) |
| Large levels | Images copy whole-width bands of BC block rows, each a multiple of the queue's `minImageTransferGranularity` height or reaching the level's last row | A 4096² BC7 level 0 is 16 MiB: it spreads over two Frames instead of breaking the budget |
| Queues | A queue family with transfer but neither graphics nor compute, if its granularity is not (0,0,0); else the graphics queue. `RenderingOptions.TransferQueue = false` forces the graphics queue | Dedicated DMA overlaps rendering. A (0,0,0) family only copies whole levels, which banding can't use. The switch lets the Gpu test cover lavapipe's path on any GPU |
| Ownership | Transfer queue: copy, release barrier (destination masks none), signal a timeline semaphore. The Frame's graphics submit waits on it at `ALL_COMMANDS`, and its command buffer starts with the acquire barriers (source masks none). Graphics fallback: one barrier per resource | Vulkan's queue family ownership transfer: both barriers name the same families and layouts (research section 2) |
| Fresh resources | Every upload goes to a new image or buffer; the old one is retired and freed two Frames later | Never copy into something a Frame in flight reads; the old level keeps drawing until its replacement has fully uploaded |
| Texture residency | Two images per texture: the Tail (levels at most 64 texels across, about 5.4 KiB of BC7) uploads at load and stays; a streamed image holds levels `[top, end)` | A texture never samples black, and a coarser or finer streamed image swaps in whole |
| Mip choice | `Texture.LevelFor(screenTexels)`: the smallest level at least that many texels across, clamped to `[0, TailLevel]` | Unreal's texel-per-pixel idea with our own formula (research section 3); GPU feedback later |
| Mesh residency | A cooked mesh has one Detail Level, so it is resident or not. A drawn mesh is never evicted; an undrawn one is, least recently drawn first | "Lowest detail stays resident" needs Detail Levels, which `MeshFile` does not have yet |
| Counting | A texture's bytes count from its request: a replacement only what it adds to the streamed image, which can't be evicted meanwhile. Retired resources leave the count at once, though freed two Frames later | Eviction sees what the texture will hold; the overlap is at most two Frames' worth, inside the 10% headroom the budget leaves |
| Budget | `ResidencyBudget.From`: 90% (`GpuMemoryBudget.Share`) of `VK_EXT_memory_budget`'s budget, read every 30 Frames, or `RenderingOptions.StreamingBudgetBytes`; split 60% textures, 15% meshes, 25% targets | The split rendering.md set; the cap makes tests and lavapipe (whose heap is all of system RAM) deterministic |
| Eviction | When a kind is over its share, and before a request that would not fit: drop the streamed image (to the Tail) or the mesh that nothing wanted this Frame and that was wanted longest ago | A wanted resource is never evicted to make room for another; a request that still does not fit asks for the next coarser level |
| Order | Meshes before textures; textures by the largest on-screen size wanted this Frame; at most 32 reads queued; a read nothing wanted for 30 Frames is cancelled | Missing geometry is worse than a blurred texture; a camera sweep must not upload what it passed |
| Out of memory | Streamed images and buffers allocate within VMA's budget (`WITHIN_BUDGET`); a refused one waits 60 Frames, a refused Tail fails the texture, and an image view that fails frees its image | `Update` runs after the Frame's fence is reset, where a throw leaves the fence unsignalled and shutdown waiting. A lost device or host memory failing in a command buffer or submit still throws there, as in the rest of the Frame |
| Formats and limits | A texture fails with a warning and keeps the checker when the GPU can't sample its BC format, it is a cube array without `imageCubeArray`, or it passes `maxImageDimension2D`, `maxImageDimensionCube` or `maxImageArrayLayers` | KTX2 allows 32768 texels and 2048 layers × 6 faces; `textureCompressionBC` and `imageCubeArray` are optional in Vulkan |
| Frame | Upload after the Frame's image is acquired and before its passes: `BeginFrame`, `GpuStreaming.Update`, `EndFrame`, then the plan | The acquire barriers must precede every pass that reads what they wrote |

## Pack at runtime

`UseAssets()` opens every `*.cpack` in `AssetOptions.PacksDirectory` (default `packs` beside the executable), in ordinal order, after the loose Assets folder, so a loose file overrides a Pack while developing. The nightly `aot-publish` job on Linux cooks the sample's Pack beside the NativeAOT Game and runs it on lavapipe under validation with the Scripted Run step `--expect-resident`, which loads a `.mesh` or `.ktx2`, wants it at full detail and is done when it is resident.

## Measured

On an RTX 5090 with sync validation, by `GpuStreamingTests` (a Pack of a 4096² and three 2048² BC7 textures, libktx's array, cube and Zstandard fixtures, two small cooked meshes and two large ones, 5.0 and 3.1 MB on the GPU, one of each Zstandard-compressed in the Pack, under a 48 MiB cap), once per `TransferQueue` setting:

- 0 validation errors on the transfer queue and on the graphics queue (the lavapipe path), each a theory row.
- The busiest Frame staged exactly 8 MiB. The 4096² texture took three Frames.
- The busiest Frame took 2.7 to 5.4 ms over three runs, against the 2 ms budget. Copying stops at 2 ms; the rest is creating the 22 MiB image and submitting under the validation layer. Measure without validation in Bench before trusting either number.
- The three 2048² textures evicted the unwanted 4096² one to its Tail; texture bytes stayed under their share.
- Drawing one large mesh evicted the other; drawing that one again read it back from the Pack, stored and Zstandard.
- An idle Frame allocates nothing, and the streamed mesh draws like the same mesh created from its file.

## Not built

- Mip hysteresis and a global bias when the pool is full (research section 3): callers want what they want each Frame.
- Mesh Detail Levels, and with them partial mesh residency.
- Distance and Interest in the priority; GPU sampler feedback.
- Hot reload leaves the replaced texture's Tail resident until the renderer is disposed.
- A Debug View of residency (editor-and-tools.md lists it).
- A texture stored Zstandard-compressed as a whole Pack entry decodes the whole entry on every level read. Cook stores textures (KTX2 compresses per level), so this only costs a hand-made Pack.
