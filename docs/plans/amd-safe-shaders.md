# Plan: shaders that AMD's compiler can't break

Status: **proposed**, 2026-12-31. Waits for the maintainer's yes. Until then no job runs on any GPU. Research and evidence: [amd-shader-compiler.md](../research/amd-shader-compiler.md).

**Goal:** no shader of ours hangs an RDNA 1 or 2 GPU, and a new one is found out before it is drawn, not after. One way of working for every shader instead of one workaround per crash.

## The design

1. **One entry point per SPIR-V module.** The engine's shader compiler hands out a module per entry point, for every GPU. It removes the one trigger that is reported, repeated by others and present in most of our modules.
2. **No pointer inside a buffer.** A record holds a number, and the shader uses it as an index into a buffer that is bound: by a descriptor, or by an address in a push constant. The compiler then never has to fetch an address and carry it through a shader.
3. **Checks that need no luck:** the SPIR-V's forms on every pull request, and AMD's own machine code for every pipeline before a first draw.

Why this order: the first step is small, touches no shader text and can be tested without a chip. The second is the larger work and pays off even if AMD mends its compiler, as such shaders are easier for every compiler.

## Rules for shader code

1. An address comes from a push constant or a binding, never out of a buffer.
2. Read fields through the pointer. Never copy a struct that holds a pointer or an array.
3. No null address, not even behind a branch: bind a small buffer of zeros.
4. An index into an address is built from unsigned terms.
5. No cast between pointer types, and no 8- or 16-bit loads through an address.
6. What several branches need of a row is read once, before them.

Rules 1, 2 and 5 are checked by a test. 3, 4 and 6 are for the review, and the machine code check covers what they miss.

## The checks and where they run

| Check | Where | Needs |
| --- | --- | --- |
| **Forms:** one entry point per module; no pointer loaded from a buffer and followed; no load of a struct with pointers or arrays; no pointer cast; no narrow load | Every pull request, an ordinary test over every shader request | Nothing: Slang runs on the processor |
| **Machine code:** every pipeline the engine can make, compiled by AMD's driver for null devices of RDNA 1 and 2, read by `AmdMachineCode` | By hand on a development machine before a first draw; on CI only if the licence allows it | AMD's `amdvlk64.dll`, no chip |
| **First draw** | One scene in one process on the real chip | The procedure below |

The forms test starts with a list of today's places, which may only get shorter.

`AmdMachineCode` knows two faults by their look. It gets the general question instead: does every address in a load or store come from a full 64-bit address, both halves of the same one? What it can't follow counts as a finding.

## Steps

Each is one pull request. S is up to a day of a session's work, M two or three, L more.

| # | Step | Files | Size | Risk |
| --- | --- | --- | --- | --- |
| 1 | **One entry point per module.** Drop the other `OpEntryPoint`s and their execution modes from the compiled SPIR-V, as `SpirvFloats` and `SpirvInvariance` edit it today. Function bodies keep every bit, so the pre-pass still matches the shading | New `Shaders/SpirvEntryPoint.cs`; one helper that makes modules, used by the 28 places that do it now | M | Low. Goldens must not change |
| 2 | **Stop after the first loss.** A test process that loses a device leaves a mark, and every later `Gpu` test refuses to start until a person removes it | `tests/Common/GpuTestLock.cs` | S | Low |
| 3 | **Forms test** with its shrinking list | `tests/CaelithasEngine.Rendering.Tests/Shaders/` | S | None |
| 4 | **Machine code for all pipelines, without the chip:** null devices, every pass, the general address check | `Devices/ShaderCode.cs`, `ShaderCodeTests`, `AmdMachineCode`, each pass's pipelines reachable from the test | M | Starts AMD's compiler, so it needs the maintainer's yes. No chip is used |
| 5 | **Grass:** `GrassNode` and `GrassView` hold slot numbers, no copies of either; the gusts from bindings | `grass.slang`, `ground-cover.slang`, `GrassDraw.cs`, `GroundCover.cs` | M | Medium: hot code |
| 6 | **Sky and canopy:** four copies of `Sky`, one of `CanopyNode` | `sky-objects.slang`, `canopy.slang`, their passes | S | Low |
| 7 | **Ground and water:** the terrain's row and the three river buffers | `terrain.slang`, `water.slang`, `TerrainDraw*.cs` | M | Medium: the largest shaders |
| 8 | **The View's ten pointers** become bindings | `instances.slang` and what includes it, `ViewPass*.cs` | L | Medium: every drawing pass |
| 9 | **Robust access for descriptors:** measure, then decide whether on everywhere, on AMD only, or in tests | `GpuDevice.cs` | S | Cost unknown |

**Most at risk today:** the grass. `grassBlades` and `grassCards` stand 3rd and 5th of 14 in their module, copy `GrassNode` with its two pointers, and follow them. They have drawn for weeks, so main's form works by its present register assignment, not by a rule. Next: `sky-objects.slang` and `ground-cover.slang` (copies), then `terrain.slang` and `water.slang`.

**What was in progress:** the grass that bends by the gusts waits for steps 1 to 4. Its mend moves addresses into push constants, which is right, but isn't enough while its module holds 14 entry points.

Costs are measured once in step 5 and once in step 8, on the RTX 5090 and on the AMD integrated GPU, before and after. A step that costs more than 2 % of a Frame on either goes back to the maintainer.

## The first proof, before anything draws

After step 1, compile #597's branch for a null device, once as it is and once with one entry point per module. All 16 forms showed the missing base before.

- **None shows it after:** the shared module was the cause there, and the order above stands.
- **Some still show it:** step 1 isn't the mend. Steps 5 to 8 move ahead of any draw on that chip.

## First run on the AMD chip

Only once steps 1 to 4 are in main, and with the maintainer's yes for that day.

1. Nobody else uses the computer, all files are saved, and no other GPU job runs or waits.
2. The machine code check is clean for the very commit that will be drawn.
3. **main first:** one process, the smallest scene, 64 x 48 pixels, 10 Frames. Then a wait of 2 minutes, and a look for new event 0x141 reports.
4. One pass more each time: terrain, sky, water, trees, grass. Each in its own process, each started by hand after the one before ended well.
5. New shaders only after all of main has passed.
6. **At the first loss, hang or report, everything stops.** No second try, not even of another scene. The computer is restarted before that chip draws again.

## Questions for the maintainer

1. Is the order right, with step 1 for every GPU?
2. May AMD's compiler run on a development machine without using its chip (step 4 and the first proof)?
3. May CI fetch AMD's driver file? Its terms speak of "systems or components that include or incorporate AMD processors", which leaves GitHub's machines unclear. Recommended: no, until someone who may decide it has read them.

## What would prove the approach wrong

- A shader that keeps all rules and shows clean machine code still hangs the chip.
- One entry point per module doesn't remove the fault in the first proof.
- The bound buffers cost so much that Low misses its 33.3 ms on the AMD integrated GPU.

## Left out on purpose

- Radeon GPU Analyzer's offline mode, LLPC and RADV as judges: they are other compilers and don't have these faults.
- A workaround only for AMD: two paths double what must be tested, and step 1 costs others nothing.
- New drivers, clocks or Windows timeouts: no driver found names a fix.
