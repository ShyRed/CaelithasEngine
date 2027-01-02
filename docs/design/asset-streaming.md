# Asset streaming

Status: the `Streaming` scheduler built (M2 slice 7); Packs and the KTX2 reader built (M2 slice 8a); GPU upload and residency built (M2 slice 11, [gpu-upload.md](gpu-upload.md)) · Package: `CaelithasEngine.Core` (the scheduler); loaders and residency live in the owning packages (`Rendering` meshes and textures, `Audio` streams, `Universe` Surfaces)

How streamed data (mesh Detail Levels, texture mips, audio streams, Surface Chunks) gets from disk or a Generator to the GPU without a hitch. Split out of [assets.md](assets.md), which covers names, handles, sources, formats and the Asset Cache. Research: [asset-import-streaming.md](../research/asset-import-streaming.md) sections 5 and 5a, [packs-and-ktx2.md](../research/packs-and-ktx2.md).

## Design

Streaming is demand-driven. Each streamable (mesh Detail Level, texture mip, audio stream) has a priority computed per frame: projected screen size, distance, and for networked content the player's Interest; a request nobody wants is cancelled.

- The tail mips and the lowest mesh Detail Level stay resident, so a missing page never drops geometry or leaves a black texture ([rendering.md](rendering.md) section 5).
- Reads, decompression and Basis transcoding run on `StreamingScheduler` ([threading.md](threading.md)): best priority first, cancelled at stage edges, bytes from pick to released upload under a budget. Uploads go through staging on the transfer queue, bounded per frame (default 8 MiB and 2 ms of render-thread time).
- A residency budget (from `VK_EXT_memory_budget`, leaving headroom) drives eviction: farthest and least recently needed first. An old Detail Level stays until its replacement has fully uploaded. Built for textures and meshes in [gpu-upload.md](gpu-upload.md).
- Streamed audio decodes into small buffers on workers ahead of playback ([audio.md](audio.md)).
- Terrain and Surface streaming use the same scheduler but their own node cache ([universe.md](universe.md)).

## The scheduler

`StreamingScheduler` (`game.Assets.Streaming`) runs on the `Streaming` threads ([threading.md](threading.md)); its XML docs carry the mechanics. The decisions:

| Topic | Decision | Why |
| --- | --- | --- |
| Order | Strictly the highest priority first; ties by position in their Pack (`Enqueue`'s `position`), then first in, first out; the owner re-sorts or cancels | A request the player sees now must not wait behind one they don't. Equal ones read forward through the file. Low priorities may wait under steady high-priority load, by design |
| Cancellation | Only at the edges between read, decode and upload; `Cancelled` runs exactly once | A read in flight can't be stopped cheaply (DirectStorage doesn't either); the work returns its buffers |
| Back-pressure | Bytes count from a thread's pick to the owner's release after upload, against `StreamingOptions.BudgetBytes` (64 MiB); a head that does not fit makes the threads wait, never skip | Bounds decoded-but-not-uploaded memory without breaking order; a request larger than the budget runs alone |
| Reads | Synchronous `RandomAccess` on the Streaming threads; `SequentialScan` for whole loose files, one shared `RandomAccess` handle per Pack | No thread-pool hops; `Asynchronous` gains nothing for synchronous reads |
| File work | Asset loads, screenshots and cache sweeps run ahead of every priority, first in, first out | They are few, and a screenshot must finish |
| Threads | Two by default (`StreamingOptions.Threads`) | Queue depth two suits a spinning disk; NVMe may want more, once a Pack benchmark says so |

## Packs

A shipped game reads cooked Assets from Packs (`.cpack`): `Cook` writes them with `PackWriter` ([asset-cook.md](asset-cook.md)), `PackSource` reads them as an `IAssetSource`. Why not zip, and the layout: [ADR 0024](../adr/0024-packs-are-our-own-format.md).

| Topic | Decision | Why |
| --- | --- | --- |
| Reads | The file is mapped read-only; `TryFind` and `Read` copy a range of an entry into the caller's buffer and allocate nothing | A Streaming thread reads one mip straight into its upload buffer; a read after `Dispose` throws instead of touching unmapped memory |
| Open | Reads and checks the whole table of contents, then maps; the only allocation | A damaged Pack fails at start with a message naming it, never mid-game |
| Compression | Per entry: stored, or one Zstandard frame read whole; a frame whose header bounds it below the entry's length is refused before the length is allocated | KTX2 compresses per level already, so textures are stored and their mips read alone; meshes and other data use zstd. A damaged table of contents can't make a Streaming thread allocate gigabytes |
| Overlap | Entries may share bytes; the reader checks only that each lies inside the data | A later Cook may store identical content once; nothing a reader does depends on entries being apart |
| Alignment | Entries start on 16 bytes by default (a power of two up to 64 KiB) | Keeps each BC level's 8- or 16-byte alignment from the KTX2 file; 4096 suits unbuffered reads later |
| Hash | 128 bits of the content's SHA-256 per entry, not checked on reads | For `Cook --check` and patch diffs; reads trust the checked table of contents |
| Loaders | `TryOpen` gives a loader an `AssetReader` over the entry: a stored entry reads in place, a Zstandard one decodes its frame per read | A texture keeps its reader and streams its levels later without holding the file ([gpu-upload.md](gpu-upload.md)) |
| Finding | `UseAssets()` opens every `*.cpack` in `AssetOptions.PacksDirectory` (`packs` beside the executable) in ordinal order, after the loose folder | A loose file overrides a Pack while developing; the order between Packs is stable |
| Replacing | Write a new file and rename it; never rewrite a Pack in use | Windows refuses to change a mapped file; Linux ends a process reading a mapped file cut short |

## KTX2 textures

Cooked textures are KTX2, read by our own `Ktx2File`, not BRUTAL's libktx binding: it reads a level at a time and allocates nothing, and libktx stays an import-time tool.

| Topic | Decision | Why |
| --- | --- | --- |
| Scope | BC1 to BC7; 2D, array or cubemap; every level stored; no supercompression or Zstandard | What `Cook` writes. BasisLZ transcodes at import, never at load ([asset-cook.md](asset-cook.md#source-formats)) |
| Package | `Core`, beside Packs | No GPU code; `Cook`, `Rendering` and the fuzz harness all read it |
| Streaming | Read the header and level index (at most 464 bytes), then each level's stored bytes on their own, decoded into the upload buffer | Levels are independent zstd frames and the smallest come first, so tail mips arrive first |
| Errors | A damaged or unsupported file gives a reason, not an exception | Content errors fall back and log once in a running game |
| Limits | 32768 texels across, 16 levels, 2048 layers | Bounds what a damaged header can make a loader allocate |
