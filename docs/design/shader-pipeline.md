# Shader pipeline

Status: shader compiler, SPIR-V cache, pipeline-cache blob and permutation table built (M1 slice 6); the device's `VkPipelineCache` created from the stored blob (M1 slice 7) · Package: `CaelithasEngine.Rendering` (`CaelithasEngine.Rendering.Shaders`, `CaelithasEngine.Rendering.Pipelines`)

How Slang shaders become SPIR-V and pipelines without hitches or repeated work. Split out of [rendering.md](rendering.md#shader-pipeline-and-caches). Cited sources and measurements: [shader cache research](../research/shader-cache.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Compiler | Slang at run time, `ShaderCompiler` | One path for every build, and hot reload later. Not built yet: engine shaders are embedded, so an edit needs a build |
| Sessions | One Slang global session per worker, created on its first miss, released on that thread after the batch | Slang is not thread safe; a session holds about 150 MiB |
| Release order | Everything made from a global session first, the global session last | Slang 2026.7 still crashes otherwise (issue 6480 open) |
| Workers | A quarter of the cores, 1 to 4 (`ShaderCompilerOptions.MaxWorkers`) | At most about 700 MiB while compiling |
| SPIR-V key | Every input, each included file's content too ([assets.md](assets.md#asset-cache)) | A missed input serves stale SPIR-V |
| Reflection | Our `ShaderLayout` stored beside the SPIR-V | A warm start never loads Slang |
| Pipeline cache | Driver blob behind our 80-byte header, checked before the driver sees it | A foreign blob crashes some drivers |
| Pipeline cache key | The GPU, its driver and the SPIR-V of every shader of the build | Vulkan can take nothing out of a cache, so one for all builds only grows |
| Pipelines | Monolithic, built at load from the permutation table | M1 has a handful; GPL later |
| Vulkan's shader modules | One entry point each, for every GPU, made for one pipeline and gone after it (`PipelineShader`) | AMD's compiler for RDNA 1 and 2 loses device addresses beside other entry points |

## Compiling

`ShaderCompiler.CompileAll` takes `ShaderRequest`s (a module's Asset name, entry points, defines) and returns one `CompiledShader` per request, at its index. It reads each from the Asset Cache on the calling thread; only misses go to worker threads. A worker creates its global session on its first miss, compiles one SPIR-V module per request (target `spirv_1_6`), and releases code, linked program, composite, entry points, module and session in that order after each compile, then the global session when the batch ends.

The process's first call into Slang runs on one worker while the others wait (`SlangWorker.BindLibrary`, #317). Without that, a NativeAOT cold start can unload Slang while a worker is in it ([native-code.md](native-code.md#first-calls)).

Slang reads every file through our `ISlangFileSystem`, which serves the Asset sources (first match wins) and records each file with its content, line endings normalised to `\n`, and each file it looked for that no source had, such as its probe for a precompiled `.slang-module`. Both lists form the key, so editing a file or adding one that would shadow another compiles again. A source that throws (a locked file, a name that matches only by ignoring case) fails that one shader. The Slang version in the key is the pinned `Ahwoo.BRUTAL.Slang.Native` package version, baked in at build, so a warm start never loads Slang's native library. Entry points need a `[shader("…")]` attribute. A failed shader is not an exception: it returns Slang's diagnostics, logs one warning and is not cached, so a fixed file compiles next time.

A request's `Links` names modules composed with the root before linking, which supply what it declares `extern` (Slang's link-time specialisation; the Shading Presets use it, [shading-presets.md](shading-presets.md#linking)). Each is read through the same file system, so its content is in the key, and the permutation table stores the names.

A request's `Floats` (`ShaderFloats`) asks for precise floats, for kernels the CPU must match ([gpu-noise.md](../research/gpu-noise.md) section 7). The pinned Slang 2026.7 ignores its precise mode, so `SpirvFloats` then decorates every float arithmetic result with `NoContraction` itself; `PreciseKeepDenormals` also asks for `DenormPreserve`, only for devices that report it.

## From SPIR-V to a pipeline

A request compiles to one SPIR-V module with all its entry points, and so it is cached. Vulkan never gets that module. `PipelineShader` makes each pipeline and gives every stage a module of its own, cut down by `SpirvEntryPoint`: the other entry points and their execution modes are left out, and every other word stays. So no shader's result changes on any GPU, the cache keeps its size, and Slang compiles once.

- **Why:** AMD's compiler for RDNA 1 and 2 loses the base of a device address when another entry point stands before the shader's own ([research](../research/amd-shader-compiler.md)). Three shaders of ours lost addresses that way and none of the three does alone ([the proof](../plans/amd-safe-shaders-proof.md#the-result)).
- **For passes:** keep a `PipelineShader` for each compiled shader, name the entry points in the stages and leave `Module` unset. There is nothing to dispose, and any thread may make pipelines from one. `PipelineShader` is the only place that calls `vkCreateShaderModule`.
- **Cost:** the modules live only while their pipeline is made. The driver's pipeline cache misses once, as the modules are new to it. How long pipelines take on real GPUs isn't measured yet.

## Permutations

Each permutation that compiled is recorded. `SavePermutations` stores the table in the Asset Cache at a clean exit; the next run's `Prewarm` compiles or reads every recorded permutation at load, before the first Frame, so the render graph can build their pipelines up front. The table holds shader requests only; pipeline state (formats, blend, depth) joins it later (open question).

## Pipeline cache

`PipelineCacheBlob.Wrap` puts our header in front of `vkGetPipelineCacheData`'s output: magic `CEPC`, format version, header size, pointer size, vendor, device, driver version, pipeline-cache UUID, data length and SHA-256 of the data. `TryUnwrap` checks all of them and the driver's own `VkPipelineCacheHeaderVersionOne`, and any doubt starts an empty cache. The blob is stored in the Asset Cache's per-GPU section under `GpuIdentity.CacheKey`, last writer wins.

**Each set of shaders has its own blob.** The renderer compiles all its shaders in one list before it opens the cache, and their SPIR-V is part of the key. After a change of any shader the first start begins empty and makes its pipelines anew. Then every run of that build adds what it needs to what earlier ones stored, so a run that uses few pipelines loses none. A build with the old shaders finds its blob again. Blobs nobody uses go by the Asset Cache's own rule, the least recently used first once it is over its budget.

- **Why:** the key was once only the GPU and its driver, and the blob kept the pipelines of every shader version. On a development machine with an RTX 5090 it grew from 968 MB to 1,456 MB in two days (2026-12-31). A start took 1.7 to 2.1 s to load it, 6.5 s at the first one after a restart of the computer, and each exit 2.3 s to store it. A smoke run that began empty stored 37 MB, then 40.5 MB, and no more after that.
- **Order:** `CompileAll` gives its results in the order of the list, whichever compiles first, and one source always gives the same SPIR-V. So the key is the same at every start.
- **A game's own pipelines** are neither in the key nor in the blob. A pass that makes some gets the device, but not this cache.
- **An upscaler plug-in** makes its pipelines itself, without this cache, so changing or updating one changes nothing here. The engine's own shaders that feed it are in the list like all others.
- **In CI** nothing changes. Each job starts with an empty Asset Cache, and lavapipe stores no pipelines at all ([below](#open-questions)).
- **A blob over 2 GiB** isn't stored, with a warning in the log, as an Asset Cache entry can't hold it. The next start then loads what was stored before, if anything.
- **What still adds up:** pipelines whose state changes while no shader does, until the next change of a shader.

One cache per GPU is shared by all pipeline workers. The renderer creates it from the stored blob at start and stores it again at a clean exit (`Renderer.Dispose`); `Renderer.PipelineCacheLoaded` tells whether it started warm. Storing after warm-up waits for pipelines built by `Prewarm`. `VK_KHR_pipeline_binary` waits: only Mesa support is confirmed, and we would own its keys.

## Risks

- Slang's SPIR-V is not promised to be byte-stable: a test compiles one request on two workers and compares bytes.
- A Slang update that changes output under the same package version: bump the options version in `ShaderCompiler`.
- A game that pins another `Ahwoo.BRUTAL.Slang.Native` than the engine package was built with keeps the engine's version in the key: run once with `--rebuild-cache`.
- Release order: BRUTAL's proxies are never released by the GC; every release is explicit and ordered.
- Slang declares a sampled integer texture in its element type's 32-bit format (`Texture2D<uint2>` is `Rg32ui`). Loads through a view of another format are undefined, and validation only warns, so a texture with a narrower view declares its format, as `[format("rg8ui")]` on the thin G-buffer's material target.

## Forms a new shader leaves out

AMD's compiler for RDNA 1 and 2 gets some valid SPIR-V wrong ([rules](../plans/amd-safe-shaders.md#rules-for-shader-code)). `ShaderFormTests` reads every shader's SPIR-V on the processor and fails on more than its list allows: addresses taken out of buffers, loads of a whole struct that holds addresses, casts between address types, and any 8- or 16-bit load through an address. A new shader has none. A shader that loses some lowers its row, so the list only gets shorter.

## Tests and measurements

Tests compile real shaders on the CPU, no GPU: layout, warm start without Slang, edits that must and must not recompile, two-worker byte stability, broken shaders, permutation replay, and the blob header against golden bytes and thirteen kinds of damage. The Bench measures `Shaders.ColdStart` and `Shaders.WarmStart`; numbers are in the [M1 slice notes](../plans/m1-slices-rendering-and-ui.md#6-shader-cache).

## Open questions

- Does the pinned lavapipe accept our blob? Answered no (M1 slice 7, nightly run 48955820196): Mesa 26.2.4 writes its 32-byte header but reports 20 bytes written, so the data fails our check. The renderer stores nothing then, and lavapipe starts empty each time, which costs nothing because it caches no pipelines. Re-check when the nightly's Mesa moves on.
- Pipeline state (formats, blend, depth) in the permutation table, and storing the cache after warm-up as well as at a clean exit. The final pass builds its own pipeline per format until then.
- Is SPIR-V byte-stable across OSs? Only per machine matters today.
- Would precompiled `.slang-module` files speed a cold start? (measure)
