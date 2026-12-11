# Shader compilation and caching research (M1 slice 6)

Date: 2026-12-11. Legend: [V] = fetched and checked this session; [M] = from memory, re-verify.

Goes deeper than [rendering.md](rendering.md) section 6. Design: `docs/design/rendering.md`, `docs/design/assets.md`.

## 1. Slang at run time

**Findings**
- Reuse one global session; creating it loads the core module and "can take a significant amount of time". Treat Slang as non-reentrant: each concurrently compiling thread needs its own global session, and front-end calls (module load, `link()`) need external synchronisation if shared. After linking, `getEntryPointCode()` may run concurrently, but this is called experimental. [V] https://shader-slang.org/slang/user-guide/compiling.html
- Release sessions before their global session; the reverse crashed (sessions did not hold a reference) and reference counting is not atomic. [V] https://github.com/shader-slang/slang/issues/6344 (code fix status unknown).
- BRUTAL answers the slice-plan question: the GC never releases a proxy. `Slang.Release(object)` is the only release, called on the thread using it, in this order: code and diagnostics, components, modules, session, global session. `IGlobalSession.GetBuildTag()` gives e.g. `slang-2026.7`; `LoadModuleFromIRBlob` is bound. [V] `Brutal.Slang.xml` in `ahwoo.brutal.slang` 2026.10.3.
- Precompiled modules: `IModule::serialize` writes a `.slang-module`; `UseUpToDateBinaryModule` rebuilds if source changed. Maintainers say invalidation is not smart (whitespace edits re-serialise); no cost figures. [V] user guide above, https://github.com/shader-slang/slang/discussions/10770
- `getEntryPointHash` is the built-in backend-output key but has had gaps: sibling entry points ignored (issue 14469), link-time options ignored (13197), include-root dependence (14359), reported collisions. [V] https://github.com/shader-slang/slang/issues/14469
- Reflection: `getLayout(targetIndex)`; the layout lives as long as its component. [V] user guide.
- Determinism: no source promises byte-identical SPIR-V across runs or machines, and none reports a failure. Treat as unproven. [V, as absence]

**Recommendation**
- One global session per compile worker, created and released on that worker. Workers take immutable source and return copied `byte[]` SPIR-V (the blob span dies on release).
- Key on our own hash (section 2), not `getEntryPointHash`. Skip `.slang-module` in M1; measure first in the Bench.
- CI test: compile the M1 set twice in one process and in two, compare bytes, on both OSs. Only run-to-run stability matters (the cache is per machine).

**Gotchas**: load the native library lazily on the first miss, so warm starts never pay for it.

## 2. SPIR-V cache keys

**Findings**
- Unreal keys its shader DDC on a hash of all compile inputs including source files, and stores per-shader source hashes. [V] https://dev.epicgames.com/documentation/unreal-engine/debugging-the-shader-compile-process-in-unreal-engine (compiler version GUID: [M]).
- Godot 4.5's shader baker stores only the intermediate format (SPIR-V, DXIL, MIL) in the PCK, never final pipelines. [V] https://docs.godotengine.org/en/stable/tutorials/performance/pipeline_compilations.html
- bgfx and Filament precompile offline (`shaderc`, `matc`). [M]

**Recommendation** (extends assets.md)
Hash, length-prefixed in fixed order: Slang build tag; our options version; target (SPIR-V version, Vulkan environment); entry point and profile; sorted defines; optimisation and debug flags; content hash of the root and every transitively included file. Record includes through our own `ISlangFileSystem` and store the list beside the SPIR-V; a hit is re-validated by hashing only the listed files. Store our compact reflection table with the SPIR-V so warm starts never load Slang.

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

**Findings**
- `File.Move(src, dst, overwrite: true)` (.NET Core 3.0+) throws `UnauthorizedAccessException` if the OS cannot get exclusive access to the destination; across volumes it is copy plus delete, not atomic. [V] https://learn.microsoft.com/en-us/dotnet/api/system.io.file.move
- Windows uses `MoveFileEx` replace and Linux `rename(2)`, atomic within one filesystem; ext4 may leave a zero-length file after power loss without `fsync` first (`FileStream.Flush(true)`). [M]
- Rename atomicity varies by filesystem; the content hash is the real check. [V] zeux.io above.

**Recommendation**
- Write `<name>.<pid>.<random>.tmp` in the destination directory, `Flush(true)`, close, `File.Move(overwrite: true)`. On `IOException` or `UnauthorizedAccessException`, retry a few times briefly (antivirus, indexers), then log once and carry on.
- Content-addressed entries are immutable, so concurrent writers are safe; the per-GPU blob is last-writer-wins.
- Read with plain reads, validate header and hash, delete bad files. Sweep `*.tmp` older than an hour at start.

**Gotchas**: no lock files. Never memory-map a cache file; Windows then refuses the replace.

## 6. Testing without a GPU

**Recommendation**
- GPU-free: key builder (property test: any input change alters the key; define order and line endings do not); cache header codec (golden bytes plus mutations: truncate, flip a byte, zero fill, wrong vendor, version, size above data); atomic write (stale temp cleanup, overwrite, unwritable directory means "no cache"); permutation table round trip; order-stable parallel results (fake compiler, random delays, fake time).
- Slang runs on CPU, so CI can compile the real M1 shaders: assert success, reflection, byte-equal reruns, and zero Slang calls on a warm start. `spirv-val` (SPIRV-Tools, Apache-2.0 [M]) is optional.
- Lavapipe (nightly, Xvfb) can check: real `vkCreatePipelineCache` accepts our blob; header built from real device properties; all M1 pipelines create on a warm cache under validation with no errors; cache data stable on a second run. It cannot show hitches or NVIDIA, AMD or Intel blob behaviour.

## Consequences for M1

**Slice 6 scope**
1. Key builder with include recording, and the SPIR-V plus reflection entry format in the Asset Cache (pure bytes).
2. Compile service: one global session per worker, strict release order, order-stable placement, lazy native load, `--no-cache` and `--rebuild-cache`.
3. Pipeline-cache blob wrapper (header codec with pointer size, driver version, hash), pure and fully tested. `VkPipelineCache` creation stays in slice 7.
4. Permutation table record and replay, pure.
5. Bench cold and warm shader set; CI double-compile determinism test.

**Docs**
- `docs/design/rendering.md`: M1 builds monolithic pipelines at load, GPL later; add pointer size and driver version to the cache header; lazy global session released on its worker in fixed order; `VK_KHR_pipeline_binary` not adopted.
- `docs/design/assets.md` Asset Cache: extend the shader key (target, entry points, transitive include hashes, line-ending normalisation); store reflection and the include list beside SPIR-V.
- Slice plan: the BRUTAL release question is answered (section 1).

**Open for the slice session**
- Is Slang SPIR-V byte-stable run to run and across OSs? If not, hash source only.
- Does the pinned Slang still crash when the global session is released first (issue 6480)?
- Global session creation time and memory; cap on worker count.
- Does `ISlangFileSystem` see every include?
- NVIDIA and Intel Windows GPL and pipeline-binary support (gpuinfo.org); lavapipe GPL in the pinned Mesa; `pipelineCacheUUID` stability.
- fsync and replace behaviour on CI filesystems.
