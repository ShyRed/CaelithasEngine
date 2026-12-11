# Shader compilation and caching research (M1 slice 6)

Date: 2026-12-11. Legend: [V] = fetched and checked this session; [M] = from memory, re-verify.

Goes deeper than [rendering.md](rendering.md) section 6. Design: `docs/design/rendering.md`, `docs/design/assets.md`.

## 1. Slang at run time

**Findings**
- Reuse one global session; creating it loads the core module and "can take a significant amount of time". Treat Slang as non-reentrant: each concurrently compiling thread needs its own global session, and front-end calls (module load, `link()`) need external synchronisation if shared. After linking, `getEntryPointCode()` may run concurrently, but this is called experimental. [V] https://shader-slang.org/slang/user-guide/compiling.html
- Release order is still fixed in the pinned Slang 2026.7 (2026-04-21). Issue 6344 (releasing the global session before its sessions crashes in the AST builder) was closed by a docs-only PR, 6479; issue 6480 (sessions should hold a reference) is still open with no PR. The 2026.7 guide says to free the global session after everything created from it. [V] https://github.com/shader-slang/slang/issues/6344 , https://github.com/shader-slang/slang/pull/6479 , https://github.com/shader-slang/slang/issues/6480 , https://raw.githubusercontent.com/shader-slang/slang/v2026.7/docs/user-guide/08-compiling.md . Our probe of the reverse order did not crash, which proves nothing for a use-after-free.
- Ref counts in 2026.7 are atomic (`ComBaseObject`, `RefObject`), but the guide warns this is not uniform across interfaces. [V] https://raw.githubusercontent.com/shader-slang/slang/v2026.7/source/core/slang-com-object.h
- Global session cost, measured on Windows with 2026.7: 140 to 220 ms and about 145 to 180 MiB private memory for the first; about 150 MiB for each more; release returns it. Upstream reports about 196 MiB RSS and 235 ms on Linux (issue 12447), 41.5 MB of serialized core module kept for the session's life (12530), about 200 MiB per session (14797, a sharing prototype halves it, unmerged). [V] https://github.com/shader-slang/slang/issues/12447 , https://github.com/shader-slang/slang/issues/12530 , https://github.com/shader-slang/slang/issues/14797
- BRUTAL answers the slice-plan question: the GC never releases a proxy. `Slang.Release(object)` is the only release, called on the thread using it, in this order: code and diagnostics, components, modules, session, global session. `Slang.GetBuildTagString()` gives `2026.7`. [V] `Brutal.Slang.xml` in `ahwoo.brutal.slang` 2026.10.3.
- Precompiled modules: `IModule::serialize` writes a `.slang-module`; `UseUpToDateBinaryModule` rebuilds if source changed. Maintainers say invalidation is not smart (whitespace edits re-serialise); no cost figures. [V] user guide above, https://github.com/shader-slang/slang/discussions/10770
- `getEntryPointHash` is the built-in backend-output key but has had gaps: sibling entry points ignored (issue 14469), link-time options ignored (13197), include-root dependence (14359), reported collisions. [V] https://github.com/shader-slang/slang/issues/14469
- Reflection: `getLayout(targetIndex)`; the layout lives as long as its component. [V] user guide.
- Determinism: no source promises byte-identical SPIR-V. Measured: the same SPIR-V hash from three processes, from two global sessions in one, and after moving the module to another path. [V, as absence; measured]
- A custom `ISlangFileSystem` (`[GeneratedComClass]`, passed with `Slang.GetComInstance`, which returns a reference we release) sees the module's `#include` and `import` files, and Slang's probes for `.slang-module` first. Paths arrive relative to the importing file, with `/`. [measured]

**Recommendation**
- One global session per compile worker, created on its first miss and released on that worker after the batch, last. Cap workers at a quarter of the cores, 1 to 4 (at most about 700 MiB while compiling). Workers take immutable source and return copied `byte[]` SPIR-V (the blob span dies on release).
- Key on our own hash (section 2), not `getEntryPointHash`. Skip `.slang-module` in M1; measure first in the Bench.
- CI test: compile one request on two workers (two global sessions) and compare bytes. Only per-machine stability matters.

**Gotchas**: `GetBuildTagString` loads the native library (about 6 ms). Slice 6 keys on the pinned native package version, baked in at build, so a warm start loads no Slang.

## 2. SPIR-V cache keys

**Findings**
- Unreal keys its shader DDC on a hash of all compile inputs including source files, and stores per-shader source hashes. [V] https://dev.epicgames.com/documentation/unreal-engine/debugging-the-shader-compile-process-in-unreal-engine (compiler version GUID: [M]).
- Godot 4.5's shader baker stores only the intermediate format (SPIR-V, DXIL, MIL) in the PCK, never final pipelines. [V] https://docs.godotengine.org/en/stable/tutorials/performance/pipeline_compilations.html
- bgfx and Filament precompile offline (`shaderc`, `matc`). [M]

**Recommendation** (extends assets.md)
Hash, length-prefixed in fixed order: Slang version (slice 6 uses the pinned native package version); our options version; target (SPIR-V version, Vulkan environment); entry point and profile; sorted defines; optimisation and debug flags; content hash of the root and every transitively included file. Record includes through our own `ISlangFileSystem` and store the list beside the SPIR-V; a hit is re-validated by hashing only the listed files. Store our compact reflection table with the SPIR-V so warm starts never load Slang.

**Gotchas**: no timestamps or absolute paths. Normalise `\r\n` before hashing or keys split per OS.

## 3. VkPipelineCache

**Findings**
- Header version one is 32 bytes, little-endian: `headerSize` (u32, 32), `headerVersion` (u32, ONE), `vendorID`, `deviceID` (u32 each), `pipelineCacheUUID` (16 bytes). The spec does not say how drivers treat invalid data. [V] https://docs.vulkan.org/refpages/latest/refpages/source/VkPipelineCacheHeaderVersionOne.html
- Foreign blobs crash some drivers: UUID unchecked, UUID not changed when format changed, errors instead of ignoring, failure on non-null pointer with size zero; truncated and zero-filled files are common. Zeux's remedy: own header (magic, size, hash, vendor, device, driver version, pointer size, UUID), start empty on any doubt, temp plus rename. [V] https://zeux.io/2019/07/17/serializing-pipeline-cache/
- Pipeline creation is internally synchronised, so workers may share one cache; `EXTERNALLY_SYNCHRONIZED_BIT` shifts locking to the app. [V] https://docs.vulkan.org/refpages/latest/refpages/source/vkCreatePipelineCache.html
- `vkMergePipelineCaches`: destination externally synchronised, duplicates should be pruned. [V] https://docs.vulkan.org/refpages/latest/refpages/source/vkMergePipelineCaches.html
- `FAIL_ON_PIPELINE_COMPILE_REQUIRED` (core 1.3) returns `VK_PIPELINE_COMPILE_REQUIRED` and a null handle on a miss. [V] https://docs.vulkan.org/spec/latest/chapters/pipelines.html
- `VK_KHR_pipeline_binary`: app owns per-binary key/data (keys up to 32 bytes), needs a capture flag, lookups may still miss; it does not remove `VkPipelineCache`. [V] https://docs.vulkan.org/features/latest/features/proposals/VK_KHR_pipeline_binary.html Support: RADV (Mesa 24.3), ANV, NVK, PanVK (26.0); NVIDIA proprietary and AMD Windows unconfirmed. [V] https://docs.mesa3d.org/relnotes/26.0.0.html
- NVIDIA: create pipelines asynchronously, use a cache, start general and specialise later. [V] https://developer.nvidia.com/blog/vulkan-dos-donts/
- Fossilize (MIT) records CreateInfo structs, not driver blobs, and replays them to warm caches. [V] https://github.com/ValveSoftware/Fossilize

**Recommendation**
- Keep our wrapper header; add pointer size and driver version (a rebuild costs seconds).
- One cache per GPU shared by all pipeline workers; no per-thread caches or merging in M1.
- Save at clean exit and after warm-up, on one thread. Pass size 0 and null together, never null with a size.
- Do not adopt `VK_KHR_pipeline_binary` yet (Mesa-only confirmed, we would own key handling). Our permutation table is the portable Fossilize-style layer and is testable without a GPU.

## 4. Avoiding hitches

**Findings**
- GPL parts: vertex input, pre-raster, fragment shader, fragment output. Fast-linked pipelines may be up to about 50% slower; keep them under about 10% of frame work; optimise in the background with `LINK_TIME_OPTIMIZATION` (libraries need `RETAIN_LINK_TIME_OPTIMIZATION_INFO`). Specialisation constants go with the stage, not at link. With dynamic rendering, formats go in the fragment-output library. [V] https://docs.vulkan.org/features/latest/features/proposals/VK_EXT_graphics_pipeline_library.html
- Khronos: prefer pipelines fully known ahead of time, cut permutation counts, use dynamic state and independent descriptor sets; fast linking was true on NVIDIA, AMD and Intel desktop; Valve supplied lavapipe support. [V] https://www.khronos.org/blog/reducing-draw-time-hitching-with-vk-ext-graphics-pipeline-library
- Mesa: RADV GPL 23.1; ANV GPL 23.2 (first behind `ANV_GPL`); NVK GPL and shader objects 24.1; ANV shader objects 25.3; lavapipe has shader objects, and a third-party report says GPL runs there. AMD Windows GPL since Adrenalin 24.2.1. [V] https://www.phoronix.com/news/NVK-ESO-GPL-Support , https://www.phoronix.com/news/Intel-ANV-Graphics-Pipeline-Lib , https://github.com/doitsujin/dxvk/issues/3859 . NVIDIA and Intel Windows coverage: not confirmed (gpuinfo.org unreachable).
- Godot 4.4: precompile known pipelines at load; ubershader first, variants later. [V] Godot page above.

**Recommendation**
- M1 has a handful of pipelines: build all at load on workers into the shared cache, monolithic. No GPL or shader objects in M1.
- Define the `PipelineKey` and permutation table now (shader hashes, formats, state), so GPL or ubershaders slot in later.

**Gotchas**: lavapipe is a CPU device and cannot show hitches.

## 5. Atomic writes

Built by the Asset Cache (slice 3): temp file, `Flush(true)`, `File.Move(overwrite: true)`, validate on read, sweep old temp files. Findings and sources: [asset-cache.md](asset-cache.md). Never memory-map a cache file; Windows then refuses the replace. [V] https://learn.microsoft.com/en-us/dotnet/api/system.io.file.move

## 6. Testing without a GPU

**Recommendation**
- GPU-free: key builder (property test: any input change alters the key; define order and line endings do not); cache header codec (golden bytes plus mutations: truncate, flip a byte, zero fill, wrong vendor, version, size above data); atomic write (stale temp cleanup, overwrite, unwritable directory means "no cache"); permutation table round trip; order-stable parallel results (fake compiler, random delays, fake time).
- Slang runs on CPU, so CI can compile the real M1 shaders: assert success, reflection, byte-equal reruns, and zero Slang calls on a warm start. `spirv-val` (SPIRV-Tools, Apache-2.0 [M]) is optional.
- Lavapipe (nightly, Xvfb) can check: real `vkCreatePipelineCache` accepts our blob; header built from real device properties; all M1 pipelines create on a warm cache under validation with no errors; cache data stable on a second run. It cannot show hitches or NVIDIA, AMD or Intel blob behaviour.

## Consequences for M1

Slice 6 built sections 1 to 3 and the permutation table of section 4; design decisions are in `docs/design/rendering.md` and `docs/design/assets.md`.

**Answered by slice 6** (above): release order, global session cost and worker cap, include visibility, run-to-run stability. Measured in the Bench (Windows, 16 cores): eight permutations cold in about 0.72 s on four workers, warm in about 1.6 ms.

**Still open**
- SPIR-V stability across OSs (only per machine matters).
- NVIDIA and Intel Windows GPL and pipeline-binary support (gpuinfo.org); lavapipe GPL in the pinned Mesa; `pipelineCacheUUID` stability.
- fsync and replace behaviour on CI filesystems.
