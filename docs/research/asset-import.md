# Asset import and streaming research (M2)

2026-12-12. Legend: [V] = read at the source this session (BRUTAL facts: published 2026.10.x NuGet packages); [S] = secondary; [M] = memory or judgement, re-verify. Not legal advice. Design: `docs/design/assets.md`. Extends [rendering.md](rendering.md) section 5.

## 1. glTF 2.0

- Ratified: `KHR_texture_basisu`, `KHR_mesh_quantization`, `EXT_meshopt_compression`, `KHR_materials_emissive_strength`, `KHR_texture_transform`, `KHR_draco_mesh_compression`, `KHR_lights_punctual`, and materials (anisotropy, clearcoat, dispersion, emissive_strength, ior, iridescence, retroreflection, sheen, specular, transmission, unlit, variants, volume). [V] https://github.com/KhronosGroup/glTF/blob/main/extensions/README.md
- New: `KHR_meshopt_compression` is a Release Candidate. v0 is bitstream-identical to EXT; v1 packs tighter and adds a COLOR filter. A buffer view cannot use both. [V] https://github.com/KhronosGroup/glTF/tree/main/extensions/2.0/Khronos/KHR_meshopt_compression. gltfpack still defaults to EXT. [S] https://meshoptimizer.org/gltf/
- `KHR_texture_basisu` payloads are Basis data (ETC1S = BasisLZ, or UASTC with none or zstd), not BC7; sizes are multiples of 4. A PNG or JPEG fallback `source` is allowed; without it the extension goes in `extensionsRequired`. Colour data is sRGB, other data linear. [V] https://github.com/KhronosGroup/glTF/blob/main/extensions/2.0/Khronos/KHR_texture_basisu/README.md
- Spec: PNG and JPEG images, right-handed +Y up. [V] https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html. GLB layout (12-byte header, JSON then BIN chunk, 4-byte aligned) [M].
- **BRUTAL.Gltf 2026.10.3**: README: it "uses runtime reflection, so apps that use it can't yet be published with NativeAOT", despite a source-generated `GltfJsonContext`. The loader takes a file path (`GltfLoader(string)`), not an `IAssetSource`. It has types for `KHR_lights_punctual`, `texture_basisu`, `texture_transform`, `materials_*` and Draco, none for meshopt, `KHR_materials_ior` or dispersion. [V] https://www.nuget.org/packages/Ahwoo.BRUTAL.Gltf/2026.10.3
- **BRUTAL.MeshOptimizer 2026.10.2**: meshoptimizer 1.1, MIT; `DecodeVertexBuffer`, `DecodeIndexBuffer`, `DecodeIndexSequence`, `DecodeFilterOct`. [V] https://www.nuget.org/packages/Ahwoo.BRUTAL.MeshOptimizer/2026.10.2
- **SharpGLTF**: MIT, .NET Standard 2.0. [V] https://github.com/vpenades/SharpGLTF/blob/master/LICENSE. Issue 306: 1.0.6 gives IL2026 and IL3050 warnings (reflection in `ModelException`) under NativeAOT. [S] https://github.com/vpenades/SharpGLTF/issues/306
- **Validator**: Apache-2.0, Dart CLI (`gltf_validator -o file.glb`). [V] https://github.com/KhronosGroup/glTF-Validator
- **Sample models** (https://github.com/KhronosGroup/glTF-Sample-Assets, per-model `README.md`) [V]: Box CC BY 4.0; FlightHelmet CC0; Avocado CC0; MeshoptCubeTest CC0 (meshopt); EmissiveStrengthTest and AnisotropyBarnLamp (basisu) CC BY 4.0; DamagedHelmet CC BY 4.0 (older CC BY-NC); BoxTextured has a "non-Khronos mark" flag.

**Recommendation** [M]: first extensions `KHR_mesh_quantization`, `KHR_texture_basisu`, `KHR_texture_transform`, `KHR_materials_emissive_strength` and `EXT_meshopt_compression` (`KHR_meshopt_compression` v0/v1 when cooked output is stable). Reject unknown `extensionsRequired`.

## 2. KTX2, Basis Universal, zstd

- Container: little-endian, 12-byte identifier, header with `vkFormat`, sizes, counts and `supercompressionScheme`. Scheme 0 none, 1 BasisLZ, 2 Zstandard, 3 ZLIB. Levels compress independently; the smallest mip comes first, so tail mips read at once. [V] https://registry.khronos.org/KTX/specs/2.0/ktxspec.v2.html
- libktx (in BRUTAL.Ktx.Native) links KTX-Software 4.4.0 (Apache-2.0), Basis Universal 1.16 (Apache-2.0), zstd (BSD-3-Clause), astc-encoder, dfdutils and Vulkan-Headers (Apache-2.0). [V] https://www.nuget.org/packages/Ahwoo.BRUTAL.Ktx.Native/2026.10.2 (notices)
- Basis Universal: Apache-2.0. One C++ transcoder file (optional zstd). Formats: ETC1S, UASTC LDR 4x4, UASTC HDR (to BC6H), XUASTC/ASTC LDR. No C# port found. [V] https://github.com/BinomialLLC/basis_universal. Upstream shows v2.5 against libktx's 1.16. [S]
- **.NET 11 has Zstandard**: `System.IO.Compression` `ZstandardStream`, `ZstandardEncoder`, `ZstandardDecoder` (span one-shot `TryDecompress`, `TryGetMaxDecompressedLength`), `ZstandardDictionary`. [V] https://learn.microsoft.com/en-us/dotnet/api/system.io.compression.zstandarddecoder ; https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/libraries; it wraps native zstd and should work under NativeAOT. [M]
- ZstdSharp: MIT, C# zstd port; fallback only. [V] https://github.com/oleg-st/ZstdSharp

**Recommendation** [M]: transcode at import, never at load: desktop is BC-only, shipping builds carry no importers (assets.md:52), and a runtime transcoder would ship libktx. Re-cook per target later (ASTC). Our small KTX2 reader handles header, level index, DFD transfer function and schemes 0 and 2. Pack entries (assets.md:39) use the BCL zstd.

## 3. PNG and texture import

- BRUTAL.Stb 2026.10.3: stb_image 2.30 and stb_image_write 1.16 (PNG, JPEG, BMP, TGA, GIF, HDR), MIT or Unlicense; no stb_vorbis. [V] https://www.nuget.org/packages/Ahwoo.BRUTAL.Stb/2026.10.3. BRUTAL.Texture (Stb, Ktx, Gli) offers `TextureLoader.LoadFromMemory(span, format, settings)`. [V]
- **ImageSharp is out.** The Six Labors Split License gives Apache-2.0 only to open-source software, transitive dependencies, and direct use by a for-profit under 1M USD annual revenue (or a non-profit). Others pay. [V] https://raw.githubusercontent.com/SixLabors/ImageSharp/main/LICENSE. It is not on the ADR 0022 allow-list.
- Alternatives: StbImageSharp, public domain or MIT, C# port [V] https://github.com/StbSharp/StbImageSharp ; SDL3_image, zlib, native, no gain over Stb [V] https://github.com/libsdl-org/SDL_image
- bc7enc_rdo: MIT or Unlicense, BC1-5 and BC7 with RDO, no BC6H, native build. [V] https://github.com/richgel999/bc7enc_rdo. Compressonator: MIT (AMD, 2024), C BC1-7 library `CMP_Core`. [V] https://github.com/GPUOpen-Tools/compressonator
- Before BC encoding: filter sRGB mips (base colour, emissive) in linear light, renormalise normals, keep cutout coverage. [M]

**Recommendation** [M]: decode with BRUTAL.Stb at import only, keeping untrusted input in dev and cook. Mips: our own deterministic code (fixed loop order, no parallel reductions) so "same inputs, same bytes" holds. BC: spike PSNR and time of PNG to UASTC to BC7 through libktx against bc7enc_rdo, covering BC5 and BC6H too; bc7enc_rdo only if the gap shows.

## 4. Ogg

- stb_vorbis (public domain): no floor 0 (pre-2004 files), no concatenated streams, 32-bit positions. [V] https://raw.githubusercontent.com/nothings/stb/master/stb_vorbis.c
- NVorbis: MIT, .NET Standard 2.0, "no P/Invoke or unsafe", MDCT and Huffman adapted from stb_vorbis. NativeAOT status and `Stream` seeking unstated. [V] https://github.com/NVorbis/NVorbis
- Concentus (Opus, M6): BSD-3-Clause, notice names Xiph, Skype, Microsoft and CSIRO; Opus patents have a royalty-free grant. [V] https://raw.githubusercontent.com/lostromb/concentus/master/LICENSE ; Concentus.OggFile is MIT. [S] https://opus-codec.org/license/

**Recommendation** [M]: keep Ogg bytes unchanged at import. The importer validates headers and page CRCs and records rate, channels, length and a seek table; the pack stores it raw (seekable). Decode with NVorbis on a Streaming worker into a ring buffer, gated on an AOT probe and allocation test; else vendor stb_vorbis.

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
