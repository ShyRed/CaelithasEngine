# What Slang makes of our shaders, and what one module per entry point costs

Date: 2026-12-31. The measured part of [amd-shader-compiler.md](amd-shader-compiler.md), whose issue numbers and marks it uses. Everything here ran on the processor: `slangc`, `spirv-dis` and `spirv-val` of the Vulkan SDK 1.4.363.0. No driver was loaded.

**Limit:** the SDK's Slang is 2026.17, the engine pins 2026.7 (package `Ahwoo.BRUTAL.Slang.Native` 2026.10.3). **They differ in one form that matters:** the engine's Slang loads whole structs with addresses in 12 entry points of main, the SDK's in 2 ([below](#main-today)). So the column for whole structs holds for the SDK's Slang only. Settings are those of `SlangWorker`: profile `spirv_1_6`, precise floats where the request asks for them, the Photoreal preset linked, entry points in the request's order.

## The forms, case by case

"Addresses" are loads of an address out of a buffer, "followed" the loads and stores that use one.

| Shader | State | Behind | Addresses | Followed | Whole struct with addresses | Pointer casts |
| --- | --- | --- | --- | --- | --- | --- |
| `grassBlades` | hung, 2026-12-31 | 2 | 9 | 54 | 0 | 0 |
| `grassBlades` | its first mend | 2 | 3 | 14 | 0 | 0 |
| `starVertex` | #494, lost | 2 | 0 | 0 | **1** | 0 |
| `starVertex` | #494, mended, as in main | 2 | 0 | 0 | **1** | 0 |
| `texturedFragment` | #402, lost | 1 | 7 | 73 | 0 | 4 |
| `texturedFragment` | #402, mended | 1 | 7 | 73 | 0 | 5 |
| `texturedFragment` | #533, wrong | 1 | 9 | 75 | 0 | 8 |
| `texturedFragment` | #533, mended | 1 | 8 | 61 | 0 | 5 |
| `litTexturedFragment` | #597, lost | 1 | 9 | 62 | 0 | 6 |

**What this says:**

- **We break no rule that shows in the text.** `spirv-val` accepts all nine modules, and main's four. Every access through an address is marked as aligned to 4 or 8 bytes, never more than the data gives. There are no 8- or 16-bit loads, and `NonUniform` stands where textures are picked.
- **Slang writes neither `AliasedPointer` nor `Volatile`.** The specification no longer asks for the first. We need the second nowhere, as no shader waits for another to write.
- **A struct "copied" in our source is a whole load in the engine's SPIR-V.** The SDK's newer Slang loads `GrassNode` field by field, and only `Sky s = sky[view]` in `sky-objects.slang` whole. The engine's loads both whole, with two addresses each: the form that a comment in #115 reports as broken. It is in main today.
- **The mends of #402 and #494 hardly changed the SPIR-V.** For #494, 35 of 1,686 operations of `starVertex` differ, and the struct load stayed. That fits the report that any change moves the fault, and it means those mends promise nothing for the next change [G].

## Main today

At 3ba38044, the shaders that take the most addresses out of buffers. "Followed" counts the loads and stores that use one.

| Shader | Behind | Addresses | Followed | Pointer casts |
| --- | --- | --- | --- | --- |
| `waterPrepassVertex` | 2 | 17 | 39 | 2 |
| `waterFragment` | 1 | 13 | 172 | 2 |
| `prepassVertex`, `standInPrepassVertex` (ground) | 4, 6 | 11 | 15, 9 | 2 |
| `texturedFragment` | 1 | 9 | 69 | 6 |
| `cardFragment`, `grassPress` | 11, 5 | 4 | 35, 2 | 1, 0 |
| `grassBlades`, `grassCards` | 2, 4 | 3, 2 | 14, 9 | 0 |
| `starVertex`, `skyObjectsFragment` | 2, 1 | 0, and the whole `Sky` | | 0 |

**With the engine's own Slang,** `ShaderFormTests` counts every shader. Its list has 44 entry points with at least one of the forms. New against the table: `outlinePrepassVertex` takes 11 addresses out of buffers and `prepassVertex` of `mesh.slang` 7. Twelve entry points load a whole struct with addresses: eight of the grass's (`grassTiles`, `grassBlades`, `grassCards`, `grassPress`, and the blades' and cards' vertex shaders, two of them twice), `canopySplat`, `groundCoverSplat`, `starVertex` and `skyObjectsFragment`. In return `grassBlades` takes only one single address there.

## The null address in the hung shader

The test that hung the chip draws the grass before it sets any air. The shader then gets address 0 for the gust map, behind `if (settings->gusts != nullptr)`. #153 describes exactly that on the same driver and chip family: the compiler reads through the null address before the branch, and the device is lost 6 times in 6. **This is the best single explanation for 2026-12-31 [G]**, and the first mend keeps it: the address moved to a push constant, but is still 0 behind a branch.

## One entry point per module

Two ways, tried on `grass.slang` with its 14 entry points:

| | One shared module, as today | Slang alone, once per entry point | The shared module, cut down |
| --- | --- | --- | --- |
| Entry points, functions | 14, 14 | 1, 1 | 1, and unused functions unless dropped |
| Size | 377 KB | 501 KB in 14 files | 377 KB in the cache, as today |
| Compile time, with the program's start each time | 0.68 s | 4.3 s | 0.68 s |
| The shader's body | | Same number of operations, another order in 12 of 14 | **Identical** in both shaders compared |

- **Slang's own output is a true single module:** `grassBlades` alone holds one function, 4 global variables and 3 capabilities. In the shared module there are 78 and 8.
- **Cutting down is the better way.** It drops the other `OpEntryPoint` lines and their execution modes and touches nothing else, so no picture can change on any GPU. Slang's separate compile may give the pre-pass and the shading other bits, and those must agree. `spirv-val` accepts the cut modules.
- **Count:** the engine's requests come to 198 entry points in 47 modules, with both Shading Presets. One each means 198 `VkShaderModule`s, which are needed only while pipelines are made.
- **Not measured, as it needs a driver:** how long pipelines take. Each stage hands the driver the same code as today or less. The driver's pipeline cache misses once, as the modules are new to it.

**Who relies on shared modules today:** 28 places make one module and name several entry points in it. `GrassDraw` takes its compute shaders from the first preset's module. `SpirvInterface.InputLocations` reads one entry point's inputs out of a shared module, which works for a cut one too. No pipeline needs two stages from the same module.

## The null device in AMD's source

- With `AMDVLK_NULL_GPU` set to anything, `Instance::DetermineNullGpuSupport` turns null mode on, a misspelt name included, and the platform is made by `NullDevice::Platform`. Its `ConnectToOsInterface` returns success and opens nothing. Its queue's submit does nothing: "We don't have hardware to submit to" [R, xgl and PAL].
- **What a run can check:** the device's name is then the null device's own, such as `NAVI21:gfx1030`, and never the card's product name [R].
- **The limit:** that source is of the Linux driver. Windows' is closed. It obeys the same variable: in two runs of [the proof](../plans/amd-safe-shaders-proof.md) it offered the named null device alone and compiled 40 pipelines each time [W]. That it never opens the chip is likely, not shown.
- **What it can't do:** it has no surface and can't present, so the engine's renderer can't start on it [R, `ndDevice.cpp`, `ndQueue.cpp`].
- **It keeps a cache on the disk,** one file per device, in the user's `AMD/VkCache` folder [W]. The same pipeline made twice is therefore compiled once.
- **Not through Radeon GPU Analyzer:** its `GetTargetGPUNames` calls `ListAdapters` before it sets the variable, so it opens the real card once [R].

## The licence

AMD's software agreement grants to "install, copy, and reproduce the Software solely in Object Code form in conjunction with systems or components that include or incorporate AMD processors", and forbids passing the software on and disassembling it.

| Where | Reading, not legal advice |
| --- | --- |
| A developer's machine with an AMD processor and AMD's driver installed | Inside the words: the driver is there and used on such a system. The machine code is of our shaders, given out by AMD's own extension |
| CI on GitHub's machines | Unclear: the processor may be Intel's or AMD's, the driver would be downloaded and the agreement accepted for each run, and a copy in our repository or cache may count as passing it on |
