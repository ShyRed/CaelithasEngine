# M2 slices: Asset import and streaming

Status: slices 7, 8a and 8b done · Slices 7 to 11 (with 8a and 8b) of the [M2 plan](m2-a-world-to-stand-on.md). Slices 1a to 2 are in [m2-slices.md](m2-slices.md), 3 to 6 in [m2-slices-universe.md](m2-slices-universe.md), and 12 to 20 in [m2-slices-rendering.md](m2-slices-rendering.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 7. Streaming core

- In `Core`, `StreamingWorkers` moves from a FIFO to a priority heap, as [threading.md](../design/threading.md) promised for M2:
  - Requests carry a priority (screen size, distance, Interest) that the owner thread can raise or lower.
  - A request is cancelled at the edge between stages: read, decode, upload.
  - Back-pressure counts bytes in flight, against a budget.
  - Reads are synchronous `RandomAccess` calls on the dedicated `Streaming` threads, with no thread-pool hops.
- Measured:
  - a property test: the highest priority is always served first, and a cancelled request never completes;
  - enqueue and dequeue allocate nothing;
  - throughput on a 1 GiB file set, locally.
- Research first: how Unreal's IO dispatcher and id Tech orders reads and caps memory in flight; `FileOptions` for sequential versus random reads on Windows and Linux.
- **Result:** `StreamingScheduler` in `Core` replaces the internal FIFO and is `game.Assets.Streaming` ([threading.md](../design/threading.md)). The owner queues an `IStreamingWork` (`Read`, `Decode`, `Cancelled`) with a float priority and its bytes, gets a `StreamingRequest` (slot and generation), and can `SetPriority` or `Cancel` it; each Frame it drains `TryTakeFinished`, uploads, and calls `Release`. Ties run first in, first out. A cancel ends a queued, finished or taken request at once and a running one at its next stage edge, never mid-read, and `Cancelled` runs exactly once so the work can return its buffers. Bytes count from a thread's pick to `Release`, against `StreamingOptions.BudgetBytes` (64 MiB): when the best request does not fit, the threads wait rather than skip it, and one larger than the budget runs alone; `StreamingStats.IsThrottled` shows the wait. Order is strict, so low priorities may wait under steady high-priority load, by design; callers' priorities must be finite. The decisions are in the new [asset-streaming.md](../design/asset-streaming.md), split out of assets.md. `QueueFileWork`, Asset loads and cache sweeps run ahead of every priority, first in first out, as before. Research in [asset-import.md, section 5a](../research/asset-import.md#5a-read-order-memory-in-flight-and-file-options-slice-7): UE's `FIoRequest` has `UpdatePriority` and `Cancel` and caps read memory with an 8 MB pool of 256 KB blocks; DirectStorage never cancels a read in flight; .NET maps `SequentialScan` and `RandomAccess` to `posix_fadvise` on Linux and to `CreateFile` hints on Windows, and `Asynchronous` gains nothing for synchronous `RandomAccess` reads. Loose files keep `File.ReadAllBytes`, which opens with `SequentialScan`; packs (slice 8a) should open one shared handle with `RandomAccess`. Measured: a CsCheck property test over few distinct priorities (best first, ties in order, cancelled never finish, including a cancel mid-read), a back-pressure test, and zero allocations for the owner's calls (`Allocations` measures only the calling thread, so a thread's pick is not counted). Review found two races, now fixed with a regression test each: a cancel between the last stage check and the publish let a request finish, and cancelling or lowering a throttled head woke no thread for the next request that fits. `Streaming.Read1GiB` in Bench reads 1024 files of 1 MiB at about 239 µs per MiB (about 4.1 GiB/s, 0 B per operation) on the development machine, served from the operating system's file cache after the first pass. Not built: tie-breaking by pack offset (slice 8a), cold-read and unbuffered measurements, and more threads for NVMe, which waits for a benchmark on packs.

### 8a. Packs and KTX2

- `.cpack`, as [assets.md](../design/assets.md) designs it: a zstd table of contents, memory-mapped read-only entries, and an `IAssetSource` for it. The open question "is our own format justified, or does a zip do?" is answered first, with measurements.
- A KTX2 reader for cooked files, our own and not BRUTAL's Ktx/Gli: the header, level index, supercompression through the BCL `ZstandardDecoder`, and BC1–BC7 formats. Each mip is read separately for streaming. [assets.md](../design/assets.md) gets updated to say so.
- The nightly `Fuzz` job, as [testing-and-ci.md](../design/testing-and-ci.md) plans it, with SharpFuzz targets for the pack table of contents and the KTX2 header.
- Measured:
  - pack round-trip goldens;
  - mapping a pack and reading its table of contents allocates only at open.
- Research first: memory-mapped files under NativeAOT on both OSes; KTX2 level index alignment; SharpFuzz under .NET 11.
- **Result:** `.cpack` is our own format ([ADR 0024](../adr/0024-packs-are-our-own-format.md)), and the **Pack** is now a glossary term.
  - **Zip or our own:** the BCL zip opened 4096 stored entries of 16 KiB in 2.12 ms with 3.46 MB allocated, against 0.62 ms and 0.79 MB for `.cpack`. A read cost 4.8 µs and 128 B, against 3.6 µs and 0 B. Zip adds 467 KB of headers to 12.7 KB, has no zstd in .NET 11, and leaves entry data unaligned. Four threads reading one `ZipArchive` threw on a third of their reads. These are `Packs.*` in Bench.
  - **Packs:** `PackWriter` writes a Pack deterministically: a 64-byte header, entries on a 16-byte or larger alignment, then a Zstandard table of contents. `PackSource` is an `IAssetSource`. It checks the whole table of contents at open and maps the file read-only. `TryFind` and `Read` then copy a range of an entry, such as one KTX2 mip, into the caller's buffer without allocating. A read after `Dispose` throws `ObjectDisposedException`. A damaged Pack never opens, and its message names the file and the field.
  - **KTX2:** `Ktx2File` in `Core` is our own reader, not BRUTAL's. It reads the header and level index (at most 464 bytes), BC1 to BC7, 2D, array or cubemap. It decodes one level at a time, unchanged or through the BCL `ZstandardDecoder`, allocating nothing. It refuses damage with a reason, never an exception.
  - **Streaming:** `StreamingScheduler.Enqueue` takes a `position`, so equal priorities read forward through a Pack.
  - **Fuzzing:** the nightly `fuzz` job runs the `Fuzz`-trait tests (random damage to the fixtures). Then AFL++ fuzzes SharpFuzz-instrumented `Core` for five minutes per target (`tools/CaelithasEngine.Fuzz`: `pack` and `ktx2`). Its first run on GitHub's runner (AFL++ 4.33c) made 7.3 million `pack` and 7.8 million `ktx2` executions, about 25,000 per second. The corpora grew from the fixtures to 71 and 58 inputs, with no crash or hang.
  - **Docs:** the decisions are in [asset-streaming.md](../design/asset-streaming.md#packs).
  - **Research** ([packs-and-ktx2.md](../research/packs-and-ktx2.md)):
    - A NativeAOT build on Windows maps a Pack and decodes KTX2 levels with no trim or AOT warning.
    - On Windows, a mapped Pack can't be renamed over or deleted. On Linux, a mapped file cut short ends the process. So a Pack is replaced by write-then-rename.
    - SharpFuzz 2.3.0 is MIT. Its tool ships `net8.0` to `net10.0` and rolls forward to .NET 11. It instrumented .NET 11 `Core`.
    - libktx marks a one-layer texture as an array.
  - **Measured:**
    - golden round trip: the writer reproduces the committed 1002-byte `golden.cpack` byte for byte, and the reader reads it;
    - a CsCheck round-trip property over entries, compressions and alignments;
    - 16 damaged-Pack rows and 24 damaged-KTX2 rows, including a header whose table-of-contents offset wraps and a level too large for any buffer;
    - a zstd entry whose table of contents claims more than its frame holds is refused before the claimed length is allocated;
    - zero allocations for `TryFind` plus `Read`, and for reading a KTX2 header plus decoding a level;
    - each level of three libktx-written fixtures (BC7 zstd, a BC1 array, a BC5 zstd cubemap) decodes to what was written.
  - **Not built:**
    - the Linux NativeAOT run of a Pack, which comes with slice 8b's sample Pack;
    - checking entry hashes on read;
    - parsing the data format descriptor;
    - a 4096-byte alignment and unbuffered reads, which wait for a cold-read benchmark;
    - tools to list or unpack a Pack.

### 8b. Cook

- `tools/CaelithasEngine.Cook`, a CLI:
  - turns a folder of sources into a `.cpack`, through importers that register by id and version;
  - uses the importer cache keys in the Asset Cache, so an unchanged source is not imported again;
  - `--check` fails on any missing Provenance or stale output.
- Measured: `Cook --check` runs in PR CI on the sample's Assets; a second `Cook` run with no changes imports nothing.
- Research first: how other engines' cook tools key and invalidate imports (Unreal's DDC, Godot's `.import` files).
- **Result:** `tools/CaelithasEngine.Cook` cooks a folder into a Pack and writes the **Cook Lock**, `cook.lock.json`, beside the sources; **Importer** and Cook Lock are glossary terms. The decisions are in the new [asset-cook.md](../design/asset-cook.md), which also takes the source formats out of assets.md.
  - **Importer seam:** an `IImporter` has an id, a version, the extensions it claims and its settings per source, and registers in an `ImporterSet`; a second claim on an id or extension throws. The only importer is `CopyImporter` (`copy` 1), which stores `.png`, `.jpg`, `.ogg` and `.ktx2` unchanged and compresses `.glb`, `.gltf`, `.bin` and the like with Zstandard. Slices 9 and 10 add `texture`, `ogg` and `gltf` importers to `ImporterSet.CreateDefault` and take their extensions from `copy` ([asset-cook.md](../design/asset-cook.md#importers-today-and-how-slices-9-and-10-plug-in)).
  - **Keys:** each import is an Asset Cache entry in `Imported`, keyed on the importer's id and version, the source's Asset name, its settings and the SHA-256 of its content. No timestamps or absolute paths. The version in the key invalidates by itself, as Unreal's DDC does, rather than Godot's "stored version is older" test.
  - **`--check`** writes nothing. It fails on a source with no Provenance, a source not in the lock or gone from the folder, and a stale key, naming why: content, importer version or settings. With `--out`, it also compares the Pack's entries with the lock. It reads a Git LFS pointer's oid as the content's SHA-256, so it runs on pointers; cooking refuses a pointer and says to run `git lfs pull`.
  - **CI:** `build-test` runs `Cook --check` on `samples/CaelithasKingdoms/assets/` over pointers, on both OSes with the `windows` label, and the path filter now includes sample Assets. `lfs-assets` cooks the sample's Pack with `--no-cache`, fails if its lock differs from the committed one, and runs `--check --out` on it.
  - **Measured:** the sample's 8 sources cook into a 13.1 MB Pack in about 1.4 s, start-up included. A second run imports nothing ("0 imported, 8 from the Asset Cache") and leaves the Pack and lock untouched. A run with an empty cache writes the same bytes. The lock's SHA-256s equal the Provenance's.
  - **Tests:** four methods in `CaelithasEngine.Cook.Tests`, through `CookCommand.Run` on temporary folders: a cached, deterministic recook; 15 `--check` rows (up to date, LFS pointer, damaged pointer, content, importer version, settings, no importer, new source, no Provenance, removed source, a Pack short of an entry or with one changed, a duplicate or null lock, a null Provenance path); a refused pointer; and three bad-usage rows. `NoticeTests` skips `cook.lock.json`.
  - **Review fixes:** LFS pointers are parsed strictly (version line, 64 lower-case hex digits, size); a damaged lock or Provenance file, a duplicate lock path and an option missing its value are clean errors; a source that can't be checked is not also reported gone; the Pack must be outside the source folder; the key carries Cook's entry layout version; `lfs-assets` skips the cook on docs-only pull requests.
  - **Research** ([cook-keys.md](../research/cook-keys.md)): Godot reimports on its committed `.import` file's MD5, missing outputs, a newer `get_format_version()`, and the source and output MD5s in `.godot/imported`, which is not committed. Bevy hashes the source and its `.meta` with BLAKE3 and folds in dependencies' hashes, but has no processor version. Unity's `ScriptedImporter` has a `version`. Unreal's key details could not be fetched and stay [M].
  - **Not built:** the game loading its Pack (slices 9 to 11), dependencies between sources in the key (slice 10's `.gltf` with `.bin`), several Packs per folder, and parallel imports. The Linux NativeAOT run of a Pack, carried over from slice 8a, moves to slice 11: it needs a game that loads the Pack, in the nightly AOT publish.

### 9. Texture and Ogg import

- Texture importer in `Cook`: PNG, JPEG and Radiance HDR through BRUTAL.Stb; deterministic, sRGB-aware mips; BC7 colour, BC5 normals, BC6H HDR with slice 1c's encoder; KTX2 with zstd. `KHR_texture_basisu` sources become BC7 here, never at load.
- Ogg Vorbis imported unchanged, validated by slice 1c's decoder in `Cook` only, its length and channel layout in the metadata. A SharpFuzz target for the Ogg page and header parser.
- Measured: importer golden hashes; PSNR floors per format; import time per megapixel. Research first: sRGB mip filtering (box against Kaiser); normal mips that keep length; BC6H encoders and licences.
- **Result:** `texture` and `ogg` importers, Core's `OggVorbisFile`, the `ogg` fuzz target and the Cook Lock's `info`. Decisions, PSNR and times: [asset-cook.md](../design/asset-cook.md#texture-and-ogg-import-slice-9); research: [texture-import.md](../research/texture-import.md).

### 10. glTF import

- Our own glTF 2.0 and GLB reader, with source-generated `System.Text.Json` and no reflection. It handles:
  - the core spec;
  - `KHR_mesh_quantization`, `KHR_texture_transform`, `KHR_materials_emissive_strength` and `KHR_texture_basisu`;
  - `EXT_meshopt_compression`, decoded with BRUTAL.MeshOptimizer.
  - It rejects Draco with a clear error.
- Mesh cooking:
  - vertex cache and fetch optimisation;
  - meshlets for later;
  - a cooked mesh format with bounds;
  - glTF materials mapped onto the engine's material description.
- Fuzz targets for the JSON, the GLB chunks and the accessors join the nightly `Fuzz` job.
- Measured:
  - goldens on a set of Khronos glTF-Sample-Assets, each with its licence recorded (DamagedHelmet is avoided);
  - reading a 10 MB GLB allocates only its output buffers.
- Research first: the GLB byte layout and alignment rules at the spec; which glTF-Sample-Assets models are CC0 or CC BY; the glTF-Validator's checks worth porting.
- **Result:** the `gltf` Importer reads glTF and GLB with our own fuzzed reader, including EXT and KHR meshopt, and cooks each model into one **Cooked Mesh** (`MeshFile` in `Core`) with meshlets. `.gltf` buffers enter the key. Six Khronos samples are LFS goldens. Design, measurements and what is not built: [gltf-import.md](../design/gltf-import.md).

### 11. GPU upload and residency

- In `Rendering`:
  - **Uploads:** a staging ring with an upload budget of 8 MiB and 2 ms per Frame. The transfer queue is used if the device has one; otherwise the graphics queue. Ownership transfers follow the Vulkan rules.
  - **Loaders:** mesh and texture loaders for Handles. The tail mips and lowest detail stay resident.
  - **Eviction:** by `VK_EXT_memory_budget`, with the split [rendering.md](../design/rendering.md) budgets (60% textures, 15% meshes, 25% targets).
- Measured:
  - a lavapipe test streams a pack of textures and meshes in and out with zero validation errors;
  - uploads stay within budget per Frame;
  - a steady-state Frame allocates nothing while streaming is idle.
- Answers ([assets.md](../design/assets.md#open-questions)): the default Asset Cache budget.
- Research first: the transfer queue's `minImageTransferGranularity` and queue-family ownership transfers; how Unreal and id Tech pick mips by screen size.
