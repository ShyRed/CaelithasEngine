# Asset import and streaming research (M2): streaming and consequences

Sections 5 to 7 and the consequences for M2 of the asset import research; the header, legend and sections 1 to 4 (formats) are in [asset-import.md](asset-import.md).

## 5. Streaming

- `RandomAccess` takes a `SafeFileHandle` and offset, leaves the file position alone, and is thread-safe: one handle serves all workers. [V] https://learn.microsoft.com/en-us/dotnet/api/system.io.randomaccess
- The thread pool docs say to use own threads for long blocking work, priorities, or dedication. [V] https://learn.microsoft.com/en-us/dotnet/standard/threading/the-managed-thread-pool. This matches `threading.md:22,26`.
- UE: the streamer drops one mip at a time until the wanted set fits the pool. Two orders: retention (keep visible mips; drop non-visible, least recently seen first) and load (visible first, then far-from-target textures). [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/texture-streaming-overview-for-unreal-engine ; .../texture-streaming-configuration-in-unreal-engine
- VMA: `vmaGetHeapBudgets` is cheap per frame; `VMA_ALLOCATION_CREATE_WITHIN_BUDGET_BIT` fails an optional allocation instead of exceeding the budget (otherwise VMA still tries, and over-commit can end in a TDR). [V] https://gpuopen-librariesandsdks.github.io/VulkanMemoryAllocator/html/staying_within_budget.html

**Recommendation** [M]:
- Synchronous `RandomAccess.Read` on dedicated `Streaming` threads, no `async`, one handle per pack; tail mips in one request.
- A per-frame snapshot (mip wanted, screen size, distance) feeds a priority heap; workers take the best at pick time, using UE's load and retention orders.
- Cancel at stage edges (before read, decode, upload) by generation number, never mid-read.
- Byte back-pressure: workers pause while decoded-but-not-uploaded bytes exceed a cap. Upload keeps the per-frame 8 MiB and 2 ms limits (assets.md:69).
- Pools sized from `vmaGetHeapBudgets` with headroom; WITHIN_BUDGET for streamed images, else drop the lowest-value mip.
- Mapped packs (assets.md:39): touch pages on workers only (a page fault is a blocking read).

### 5a. Read order, memory in flight and file options (slice 7)

- UE's IO dispatcher: a request carries an `int32` priority, and its handle `FIoRequest` has `Cancel()` and `UpdatePriority()`. [S] https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/Core/FIoRequest
- UE caps read memory with a fixed buffer pool: `s.IoDispatcherBufferMemoryMB` 8, `s.IoDispatcherBufferSizeKB` 256 (so about 32 blocks in flight), and 4 decompression workers. `s.IoDispatcherMaintainSortingOnPriorityChange` re-sorts the queue when a priority changes. [S] https://dev.epicgames.com/documentation/en-us/unreal-engine/unreal-engine-console-variables-reference
- UE's cancel semantics are in its private source. [M] best effort: a queued request is dropped, a read in flight finishes and is discarded.
- id Tech 5 issues page requests in roughly breadth-first quad-tree order with priority (coarse before fine), never blocks the frame on a miss, and under memory pressure raises the LOD bias until the working set fits. [V] https://mrl.cs.vsb.cz/people/gaura/agu/05-JP_id_Tech_5_Challenges.pdf
- DirectStorage (Xbox GDK) cancels best-effort by tag: a request in flight is not cancelled, and resources are freed only after a later notification. Spinning disks gain nothing past 12 to 16 outstanding requests; NVMe wants everything submitted; reads of 64 KiB and more reach full speed. [V] https://learn.microsoft.com/en-us/gaming/gdk/_content/gc/system/overviews/directstorage/directstorage-overview
- .NET on Linux turns `FileOptions.SequentialScan` and `RandomAccess` into `posix_fadvise` hints (RandomAccess wins if both are set). `Asynchronous` adds nothing to a regular file there, and no option sets `O_DIRECT`. [V] https://github.com/dotnet/runtime/blob/main/src/libraries/System.Private.CoreLib/src/Microsoft/Win32/SafeHandles/SafeFileHandle.Unix.cs
- .NET on Windows passes `FileOptions` to `CreateFile` unchanged: `FILE_FLAG_SEQUENTIAL_SCAN` and `FILE_FLAG_RANDOM_ACCESS` are cache hints, both ignored with `FILE_FLAG_NO_BUFFERING`, which needs aligned buffers. [V] https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilea
- `RandomAccess.Read` on Windows is `ReadFile` with an offset; it blocks on a synchronous handle, and is thread-safe by design (a source comment). [V] https://github.com/dotnet/runtime/blob/main/src/libraries/System.Private.CoreLib/src/System/IO/RandomAccess.Windows.cs

**Consequences** [M]:
- A priority heap served strictly highest first, re-sorted when the owner changes a priority; ties first in, first out (a pack may later tie-break by offset, as UE sorts by offset).
- Cancel at stage edges only, never mid-read; a cancelled request releases its bytes when the stage it is in returns.
- Count bytes from pick to the owner's release after upload, against one budget; when the head of the queue does not fit, workers wait rather than skip, so order holds. A request larger than the budget runs alone.
- Loose whole files: a synchronous handle with `SequentialScan`. Packs: one shared synchronous handle with `RandomAccess`, read with `RandomAccess.Read`, entries of 64 KiB or more. Never `Asynchronous`; unbuffered reads only if a benchmark asks for them (Windows only).
- Two threads give a queue depth of two: enough for a spinning disk, short of NVMe. The count is an option.

## 6. Testability

- **Golden imports**: `hash(cooked bytes)` per fixture and options, plus the cache key; needs deterministic encoders (libktx version in the key). [M]
- **Fixtures**: hand-built glTF/GLB, plus the CC0 and CC BY 4.0 samples above (FlightHelmet, Avocado, MeshoptCubeTest, Box, AnisotropyBarnLamp), each with Provenance. Pinned validator runs nightly. [M]
- **Fuzzing**: SharpFuzz (MIT) instruments managed assemblies only (AFL on Linux, libFuzzer on Windows): our glTF, GLB, KTX2 and Ogg-header parsers under the `Fuzz` trait (testing-and-ci.md:17), not native stb or libktx. PR substitute: CsCheck truncation and bit-flip mutations of goldens. [V] https://github.com/Metalnem/sharpfuzz ; [M] for the rest.

## Consequences for M2

**Library per format**

| Format | Use | Licence | AOT and trim |
| --- | --- | --- | --- |
| glTF/GLB | Own reader (STJ source generation); BRUTAL.MeshOptimizer for meshopt | own, MIT | safe; MeshOptimizer is a P/Invoke [M] |
| KTX2 cooked | Own reader plus BCL `ZstandardDecoder` | own, BCL | safe; verify native zstd in the AOT publish |
| KTX2 Basis, BC7 | libktx (BRUTAL.Ktx), importer only | Apache-2.0 (zstd BSD-3) | native, not shipped |
| PNG, JPEG, HDR | BRUTAL.Stb | MIT or Unlicense | native P/Invoke |
| Ogg Vorbis | NVorbis, behind an interface | MIT | unverified: probe first |
| BC encode | libktx first, bc7enc_rdo if a spike demands | Apache-2.0 / MIT | importer only |

**Red flags**: ImageSharp (split licence, off the allow-list), BRUTAL.Gltf (NativeAOT-blocking reflection). Concentus needs its multi-holder BSD notice in `notices/`. No DamagedHelmet or BoxTextured fixtures.

**Design statements**
- Contradicts `assets.md:15` and `:45`: BRUTAL's Gltf loader is not AOT-safe, path-only, and lacks meshopt, ior and dispersion. Replace with our own read-only reader (STJ source generation); add `KHR_mesh_quantization` and `KHR_meshopt_compression` (RC).
- Contradicts `assets.md:46` vs `:52`: "Basis transcoded on a worker" needs a shipping transcoder, but shipping has no importers. Transcode at import; drop the runtime path.
- Confirms `assets.md:16`. Resolves `:117`: BRUTAL.Stb has no stb_vorbis, so Ogg needs NVorbis or vendored stb_vorbis; Concentus is M6.
- Resolves `assets.md:118`: the .NET 11 BCL has zstd; no extra binding.
- Confirms `assets.md:66-70`, `threading.md:22,26`, `rendering.md` design `:131-136`. Adds byte back-pressure and a UE retention order to `assets.md:70`.
- `assets.md:39` (mmap packs) needs a "never touch from the Frame thread" rule.

**Headless CI can test**: parsers and importers on fixtures; golden hashes; cache keys; truncation and bit-flip corpora; Provenance; scheduler priority, cancellation, back-pressure and budgets (fakes for files, clock, budget source); AOT publish and allocation tests for the importer-free runtime (KTX2, Ogg decode).

**Slices**
1. Streaming core: byte-bounded queues, priority heap, cancellation, budget source interface, fake IO (Core).
2. Cooked KTX2 reader, `Texture` loader, tail-first read, BCL zstd, `.cpack` reader.
3. Texture import: PNG, JPEG, HDR, sRGB-aware mips, BC encode spike.
4. glTF/GLB reader and mesh import (quantization, meshopt, textures).
5. Basis KTX2 import via libktx, `Cook` tool and `--check`.
6. Ogg import and streamed playback (after an NVorbis AOT and allocation probe); GPU upload, residency and VMA budget wiring, scripted flight test.
7. Fuzz and nightly validator jobs.

## 7. Toolchain spike (slice 1c)

Measured in [asset-import-toolchain.md](asset-import-toolchain.md):
- bc7enc_rdo beats libktx's UASTC-to-BC7 by 1.7 dB on colour and UASTC-to-BC5 by 8 dB on normals, so `Cook` uses bc7enc_rdo.
- NVorbis publishes under NativeAOT with zero warnings on both OSes. The ShyRed.NVorbis fork allocates nothing per decode.
- The BCL zstd works under NativeAOT.
- BRUTAL.Ktx.Native ships libktx for win-x64 and linux-x64.
- Sample Assets come from Poly Haven, Khronos (Avocado) and Kenney, all CC0.

The section 6 fixture list is superseded: Avocado ships with the sample, and the other models stay hand-built or test-only.
