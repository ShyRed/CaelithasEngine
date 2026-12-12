# Packs, KTX2 and fuzzing (M2 slice 8a)

Research behind `.cpack` ([ADR 0024](../adr/0024-packs-are-our-own-format.md)), the KTX2 reader and the nightly `Fuzz` job. Tags: [V] verified from a primary source or measured here, [S] a secondary source, [M] our inference, not yet checked. Measurements were taken on the development machine (Windows 11, .NET 11.0.0) on 2026-12-12.

## 1. Memory-mapped files under NativeAOT

- `MemoryMappedFile` has no reflection and no `RequiresUnreferencedCode`; its only attributes mark Windows-only named maps. [V] https://github.com/dotnet/runtime/blob/main/src/libraries/System.IO.MemoryMappedFiles/src/System/IO/MemoryMappedFiles/MemoryMappedFile.cs
- A view is `MapViewOfFile` on Windows and `mmap` with `MAP_SHARED` on Unix. With `HandleInheritability.None` it also gets `MADV_DONTFORK`. [V] `MemoryMappedView.Windows.cs` and `MemoryMappedView.Unix.cs`, same folder.
- An unaligned view offset is rounded down to the allocation granularity (Windows) or the page size (Unix). The prefix is hidden behind `PointerOffset`. `PackSource` maps the whole file at offset 0. [V] `ValidateSizeAndOffset` in the same sources.
- Capacity 0 on an empty file throws `ArgumentException`. A capacity past the end, with read access, throws too. `PackSource` checks the header first, so neither can happen. [V] https://learn.microsoft.com/en-us/dotnet/api/system.io.memorymappedfiles.memorymappedfile.createfromfile
- `CreateFromFile(SafeFileHandle, …)` lets one `RandomAccess` handle read the header and table of contents, then back the mapping. [V] measured.
- `SafeBuffer.ReadSpan` copies from the view and takes a reference on the handle. A read after `Dispose` throws `ObjectDisposedException`, not an access violation. [V] measured: `PackSourceTests.Read_AfterDispose_ThrowsObjectDisposed`.
- **NativeAOT, Windows:** a NativeAOT-published app maps a Pack, reads a KTX2 entry level by level and decodes zstd entries, with trim and AOT warnings as errors and none raised. [V] measured.
- **NativeAOT, Linux:** not run here. The sample's NativeAOT publish exercises it once `Cook` ships its Pack (slice 8b). [M]
- **Changing a mapped file:**
  - On Windows, an open `PackSource` makes `File.Move` over the Pack fail with `UnauthorizedAccessException`, and `File.Delete` or opening it for writing fail with `IOException`. [V] measured.
  - On Linux, touching a mapped page past the end of a file someone cut short raises `SIGBUS`, which ends the process. [S] https://nalar.dev/truncating-a-mapped-file-can-trigger-sigbus/
  - So a Pack is replaced by write-then-rename, never rewritten in place. [M]

## 2. KTX2 layout and alignment

From the KTX 2.0 specification, https://registry.khronos.org/KTX/specs/2.0/ktxspec.v2.html. [V]

**Header and index**
- A 12-byte identifier.
- Nine `u32`s: `vkFormat`, `typeSize`, pixel width, height and depth, `layerCount`, `faceCount`, `levelCount`, `supercompressionScheme`.
- The data format descriptor and key/value data, as `u32` offset and length each.
- The supercompression global data, as `u64` offset and length.
- That makes 80 bytes, then `max(1, levelCount)` level entries of three `u64`s: offset, length, uncompressed length. Level 0, the largest, comes first in the index.

**Order and alignment of level data**
- Level data is stored smallest level first, so the tail mips sit together at the front.
- Without supercompression, each level starts on `lcm(texel block size, 4)`, which is 8 or 16 bytes for BC. `uncompressedByteLength` equals `byteLength`.
- With supercompression, the alignment is 1.
- Within a level, images run layer, face, slice, row, block.

**Rules a reader checks**
- `levelCount` 0 means "generate the mips at load", which BC formats can't. A cooked BC file has 1 to the full chain, `floor(log2(max(w, h))) + 1`.
- Schemes: 0 none, 1 BasisLZ, 2 Zstandard, 3 ZLIB. Only BasisLZ has global data, and an offset is 0 when its length is 0.
- `typeSize` is 1 for block formats.
- A cubemap has 6 faces and is square.
- The data format descriptor is required.

**Zstandard**
- Each level is its own frame, "to permit random access and streaming". So one mip reads and decodes alone, which is the reason cooked textures supercompress per level and the Pack stores them as they are.

**BC formats**
- The `VkFormat` numbers, from BRUTAL.Vulkan's copy of `vulkan_core.h`: BC1 131 to 134, BC2 135 and 136, BC3 137 and 138, BC4 139 and 140, BC5 141 and 142, BC6H 143 and 144, BC7 145 and 146. [V] `VkFormat` docs in `Ahwoo.BRUTAL.Vulkan` 2026.10.3.

**What libktx writes**
- libktx (through `Ahwoo.BRUTAL.Ktx` 2026.10.2) writes pixel depth 0 for 2D textures and a `KTXwriter` key/value entry. [V] measured on the test fixtures.
- Asked for one layer, it writes `layerCount` 1, which makes an array texture. `layerCount` 0 means a plain texture. [V] measured.

**The zstd decoder**
- The BCL's static `ZstandardDecoder.TryDecompress` allocates nothing managed per call. [V] measured: `Ktx2FileTests.ReadHeaderAndDecodeLevel_AfterWarmUp_AllocateNothing`.

## 3. Zip against `.cpack`

- .NET 11's `ZipCompressionMethod` has `Stored`, `Deflate` and `Deflate64`. There is no Zstandard (ZIP method 93). [V] measured by reflection on the .NET 11.0.0 reference assembly.
- Four threads reading entries of one `ZipArchive` at once threw on 2685 of 8000 reads. [V] measured.
- **Bench, 4096 stored entries of 16 KiB, warm file cache, median of 30 samples** [V] measured:

| Benchmark | Time | Allocated |
| --- | --- | --- |
| `Packs.OpenCpack4096` | 622.8 µs | 786,873 B |
| `Packs.OpenZip4096` (`ZipFile.OpenRead`, then index by name) | 2.12 ms | 3,455,884 B |
| `Packs.ReadCpack16K` | 3.60 µs per entry | 0 B |
| `Packs.ReadZip16K` | 4.76 µs per entry | 128 B |

- **Bytes beyond the entries** [V] measured:
  - zip: 466,966 B, a local header and a central directory record per entry;
  - `.cpack`: 12,732 B, the header and the compressed table of contents. At 16 KiB, entries need no padding.
- A zip entry's data starts after a local header of variable length, so alignment needs `zipalign`-style padding in the extra field. [S] https://developer.android.com/tools/zipalign

## 4. SharpFuzz under .NET 11

**Licence, version and requirements**
- MIT. Version 2.3.0 was published on 2026-06-16, for `netstandard2.0`. [V] https://www.nuget.org/packages/SharpFuzz ; https://github.com/Metalnem/sharpfuzz
- Instrumenting needs .NET 8 or later. [V] README.
- AFL runs on Linux and macOS; native Windows uses libFuzzer. [V] README.

**The instrumenting tool**
- `SharpFuzz.CommandLine` 2.3.0 (MIT) ships `net8.0`, `net9.0` and `net10.0` builds. On a machine with only .NET 11 it needs roll-forward: the tool manifest sets `rollForward`. [V] package contents.
- It instrumented the .NET 11 `CaelithasEngine.Core.dll`, and the instrumented harness ran both targets on their seeds. [V] measured.
- Apache Thrift hit the older 2.2.0 tool's pin to .NET 9. [S] https://thrift.apache.org/lib/netstd.html

**Running under AFL**
- The harness calls `Fuzzer.OutOfProcess.Run` from `Main`.
- `afl-fuzz` runs `dotnet <harness>.dll` with `AFL_SKIP_BIN_CHECK` set, because only the IL is instrumented. [V] `scripts/fuzz.ps1` in the SharpFuzz repository.
- On GitHub runners, `AFL_SKIP_CPUFREQ` and `AFL_I_DONT_CARE_ABOUT_MISSING_CRASHES` skip checks that need root. [V] https://aflplus.plus/docs/fuzzing_in_depth/
- `-V <seconds>` ends a run after that long. The nightly job checks the flag exists before it relies on it. [M]
- Crashes land in `<out>/default/crashes/`, which the job uploads. [V] AFL++ documentation.
