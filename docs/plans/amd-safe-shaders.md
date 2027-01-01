# Plan: shaders that AMD's compiler can't break

Status: **accepted** by the maintainer, 2026-12-31. Steps 1 to 6 are built, and [the AMD integrated GPU draws again](#the-first-run-2027-01-01). Evidence: [amd-shader-compiler.md](../research/amd-shader-compiler.md) and [our SPIR-V](../research/amd-shader-compiler-spirv.md).

**Goal:** no shader of ours hangs an RDNA 1 or 2 GPU, and a bad one is found before it is drawn. One way of working for every shader instead of one workaround per crash.

## The design

1. **One entry point per SPIR-V module,** for every GPU. It removes the one trigger that is reported, repeated by others and present in most of our modules.
2. **No null address.** What isn't there gets the address of a small buffer of zeros, and a flag says so.
3. **No pointer inside a buffer.** A record holds a number, and the shader uses it as an index into a buffer that is bound: by a descriptor, or by an address in a push constant.
4. **Checks that need no luck:** the SPIR-V's forms on every pull request, and AMD's own machine code for every pipeline before a first draw.

The first two are small and can be tested without a chip. The third is the larger work, and pays off even if AMD mends its compiler.

## Rules for shader code

1. An address comes from a push constant or a binding, never out of a buffer.
2. No null address, not even behind a branch.
3. Read fields through the pointer. Never load a whole struct that holds an address.
4. An index into an address is built from unsigned terms.
5. No cast between pointer types, and no 8- or 16-bit loads through an address.
6. What several branches need of a row is read once, before them.

Rules 1, 3 and 5 are checked by a test. 2, 4 and 6 are for the review.

## The checks and where they run

| Check | Where | Needs |
| --- | --- | --- |
| **Forms:** one entry point per module; no address loaded from a buffer and followed; no load of a struct with addresses; no pointer cast; no narrow load | Every pull request, an ordinary test over every shader request | Nothing: Slang runs on the processor |
| **Machine code:** every pipeline the engine can make, compiled by AMD's driver for null devices of RDNA 1 and 2, read by `AmdMachineCode` | By hand on a development machine before a first draw; on CI only if the licence allows it | AMD's `amdvlk64.dll`, no chip |
| **First draw** | One scene in one process on the real chip | The procedure below |

The forms test (`ShaderFormTests`) starts with a list of today's places, which may only get shorter. `AmdMachineCode` asks of every address whether both its halves belong together ([step 5](#step-5-machine-code-for-all-pipelines)).

## Steps

**Before them:** [the proof](amd-safe-shaders-proof.md), one short compile-only job. It showed the fault in three of our shaders, and none in them with one entry point per module, so the order stands.

Each step is one pull request. S is up to a day of a session's work, M two or three, L more.

| # | Step | Files | Size | Risk |
| --- | --- | --- | --- | --- |
| 1 | **One entry point per module.** Cut the compiled module down for each use, as `SpirvFloats` and `SpirvInvariance` edit it today. Bodies keep every bit; the cache and Slang's work stay as they are | New `Shaders/SpirvEntryPoint.cs`; one helper that makes modules, for the 28 places that do it now | M | Low. Goldens must not change |
| 2 | **A hang stays small** (below): built, see [device-and-swapchain.md](../design/device-and-swapchain.md#when-the-gpu-hangs) and [gpu-tests.md](../design/gpu-tests.md#after-a-lost-gpu) | `GpuTestLock.cs`, `Swapchain.cs`, `GpuDevice.cs`, `RenderingFeature.cs` | M | Low |
| 3 | **No null addresses** | `GrassDraw.cs`, `InteractionField.cs`, `GpuScatter.cs`, `ViewPass.Cull.cs` (a cascade's View), their shaders' tests for null | S | Low |
| 4 | **Forms test** with its shrinking list | `tests/CaelithasEngine.Rendering.Tests/Shaders/` | S | None |
| 5 | **Machine code for all pipelines, without the chip** ([below](#step-5-machine-code-for-all-pipelines)); every entry point is made in a test already | `ShaderCode.cs`, `ShaderCodeTests`, `AmdMachineCode`, `gpu-tests.yml` | M | Its run starts AMD's compiler, on a named start signal only |
| 6 | **No whole load of a struct with addresses:** `Sky`, `GrassNode`, `CanopyNode` and `CoverNode` are read through their pointers, field by field. 12 entry points; the forms list then shows 0 for all | `sky-objects.slang`, `grass.slang`, `canopy.slang`, `ground-cover.slang` | S | Low: the same arithmetic |
| 7 | **Water and ground:** the three river buffers, the terrain's row, the casts | `water.slang`, `terrain.slang`, `TerrainDraw*.cs` | M | Medium: the largest shaders |
| 8 | **Grass, sky and canopy:** their records hold numbers instead of addresses, the gusts come from bindings | `grass.slang`, `ground-cover.slang`, `sky-objects.slang`, `canopy.slang`, their passes | M | Medium: hot code |
| 9 | **The View's ten addresses** become bindings | `instances.slang` and what includes it, `ViewPass*.cs` | L | Medium: every drawing pass |
| 10 | **Robust access for descriptors:** measure, then on everywhere, on AMD only, or in tests | `GpuDevice.cs` | S | Cost unknown |

**Most at risk in main today** ([counts](../research/amd-shader-compiler-spirv.md#main-today)):

1. `starVertex` and `skyObjectsFragment`: a load of a whole struct with addresses, and lost before.
2. The water: `waterPrepassVertex` takes 17 addresses out of buffers, `waterFragment` 13 and follows them 172 times.
3. The ground: `prepassVertex` 11, `texturedFragment` 9, with several casts, and lost or wrong twice before.
4. The grass: its large shaders take one to three addresses out of buffers each. It loads no struct with addresses whole any more, and gets no null address.

They draw today, so main's form works by its present register assignment, not by a rule. Any change to them is a new shader.

**The grass that bends by the gusts** waits for steps 1 to 6. Its mend still sits behind two entry points and still gets a null address when no air is set.

Costs are measured in steps 7 and 9, on the RTX 5090 and on the AMD integrated GPU, before and after. More than 2 % of a Frame on either goes back to the maintainer.

## Step 2: a hang stays small

Today every pass of a Frame goes in one submit, two Frames may be on their way, and the wait for a Frame has no limit. After a loss the next test makes a new renderer on the same chip.

| Change | What it does | Where |
| --- | --- | --- |
| **The first loss ends the process,** with an exit code of its own, and leaves a mark. No `Gpu` test starts while the mark is there; a person removes it | No second hang on a chip that is recovering, the likeliest reason for the restart | Tests, always |
| **The wait for a Frame gets a limit** of 10 s, then the device counts as lost | A hang ends the program instead of standing still | Engine, always; 60 s on a software renderer |
| **Careful mode:** one Frame on its way, one submit per pass, and a wait after each | The next work isn't sent once something hangs, and the log names the pass | An option, for first draws on AMD only, as it is slow |

**What it can't do:** shorter submits don't stop a shader that reads a wrong address: that one read is enough. They only keep more work from piling up behind it. So careful mode is for checks, and splitting a player's Frame gains too little for its cost.

## Step 5: machine code for all pipelines

The proof showed that a null device compiles as the chip's driver does, and that `AmdMachineCode` missed a fault. The engine can't start on a null device: it has no surface and can't present [R, PAL]. So its pipelines are recorded elsewhere and made again there.

| Part | What it does | Needs |
| --- | --- | --- |
| **a. A reader that follows the addresses:** built | Walks every path of the machine code, across labels and branches. Each address of a load or store must come from both halves of one 64-bit address on **every** path that reaches it. Else it is a finding: "0 on one path", "half of another", or "can't follow" | Nothing. Its test cases are short pieces in the driver's form |
| **b. The recording:** built (`PipelineRecording`) | `ShaderCode` stands before Vulkan's functions already. It writes down each pipeline as Vulkan gets it: modules, layouts, constants, formats, samples. The PR tier's `Gpu` tests do it on the software renderer and keep the file with its commit | Nothing. No pipeline depends on the GPU's vendor, only on formats and samples |
| **c. The replay:** built (`NullDeviceTests`), run on main ([below](#main-on-the-null-device-2026-12-31)) | An explicit test makes every recorded pipeline on a null device and hands the machine code to the reader. It refuses a recording of other shaders than the checkout's, any device but the one named, and a stage that gave no machine code | AMD's driver: the maintainer's yes, and a start signal for each run |

**Rules for a and c:**

- **The reader was tried on the proof first:** A, C and E of P, H and S and H's D had to have findings, and every B, every F, S's D and all of N none. It is so. Then each of the 656 accesses of the clean texts was broken in turn, by a 0 and by another pointer's half, and the 89 where each thread has an address of its own also by a 0 for some threads only: it found every one. Scalar loads are checked too; only the driver's own tables may take their high half from the program counter.
- **A 0 isn't always a fault:** the compiler may fill a register for threads that never use it. The reader follows a single thread and its masks, and so tells most of these apart. A finding means a person reads that place. If it is false, the reader learns the form, with a row right and one wrong in `ShaderCodeTests`.
- **Every form a Graphics Quality uses is recorded:** the mist's and the clouds' levels, the scatter with and without its probe, each Shading Preset, one and four samples. A constant that only ever has one value fails the test. It found the scatter's probing form, which nothing had checked before.
- **Two null devices:** `RAPHAEL:gfx1036` for RDNA 2, whose code was that of `NAVI21:gfx1030` in all 20 texts, and `NAVI10:gfx1010` for RDNA 1, not tried yet.
- **The driver's own cache** goes to a folder of the run (`AMD_VK_PIPELINE_CACHE_PATH`, by the Linux source), so nothing old answers and nothing is left on the system drive. Windows' driver obeys: the first run's went there, and the user's got nothing new.

**Order:** a, then b, each a pull request that needs no AMD driver. Then one run of c on main, which is the check that the first draw waits for. Findings are mended, or their place is reached another way, before anything draws.

### Main on the null device, 2026-12-31

`RAPHAEL:gfx1036`, driver 26.12.1: 237 pipelines, all 399 stages told, none refused, no submit, 99 s, and nothing went down. **No wrong address is left in main**, as far as the reader sees. What it named at first was read by hand and was false each time, and the reader follows all of it since:

| Shader | Findings | Why they were false |
| --- | --- | --- |
| `skyCloudsMain` | 33 | Registers ran out, so addresses wait in single lanes of vector registers (`v_writelane`) |
| `skyCloudsTraceMain` | 1 | A product stands between the two halves of a sum. It leaves the carry alone, as AMD's manual says |
| `reduceSamples` | 1 | A multisampled image's second descriptor lies in a window of its own, whose upper half the driver writes into the shader as a number |
| The noise probe, which runs at every start | 136 | Spilled registers in the thread's own memory, which is no device address |

The reader had a hole too: a comparison between the two halves of a sum destroys the carry, and it didn't see that. Main has no such place.

**Not covered:** RDNA 1, FSR's shaders, a game's own, and indices. ImGui has none of its own: `ui.slang` draws its lists.

**Later runs:** the same check for the very commit that will be drawn, whenever a new or changed shader first draws on an AMD GPU.

## First run on the AMD chip

Only once steps 1 to 6 are in main, and with the maintainer's yes for that day. **That includes the whole of step 5:** the stricter reading of AMD's machine code, not only that all pipelines are made. Step 6 is among them since the forms test showed those loads in the grass: AMD itself reproduced a hang with a struct of addresses taken whole (AMD-Gfx-Drivers#131).

1. Nobody else uses the computer, all files are saved, and no other GPU job runs or waits.
2. The machine code check is clean for the very commit that will be drawn.
3. **main first,** in careful mode: one process, the smallest scene, 64 x 48 pixels, 10 Frames. Then a wait of 2 minutes, and a look for new event 0x141 reports.
4. One pass more each time: terrain, sky, water, trees, grass. Each in its own process, started by hand after the one before ended well.
5. New shaders only after all of main has passed.
6. **At the first loss, hang or report, everything stops.** No second try, not even of another scene. The computer is restarted before that chip draws again.

### The first run, 2027-01-01

**The chip draws again.** All 13 steps were good at a170ef00, on an AMD integrated GPU (RDNA 2), driver 26.12.1: the compiler alone, the menu, a generated body's ground, sea and orbit, the stars from space and from the ground, trees, shadows and flat clouds, the grass, then Low as a whole at 1280 x 720, and a walk without careful submits. No hang, no new report. Each picture was compared with the RTX 5090's.

**What it showed:**

- **The null device compiles as the chip does:** of 473 stages 471 were the same text. `reduceSamples` differed in the driver's own number, as foreseen. The noise probe was another shader: this GPU keeps denormals, which CI's software renderer doesn't offer, so the recording had only the other form. It has both since, and the chip's text was read before anything drew.
- **The grass with the gusts draws** in modules of their own. Together with the proof that makes the shared module the likeliest cause of the hang of 2026-12-31. It isn't shown by a counter-test, as nobody draws the old form again.

**What it didn't:** Medium and above on this chip, RDNA 1, other drivers, and long play. Fires, a torch, people and a horse near by drew there the same day, first small and with careful submits, and Low was measured: every place under 33.3 ms p95 ([numbers](nature-results-igpu-final.md#a-week-later-2027-01-01)).

## Decided by the maintainer, 2026-12-31

1. The order stands, with step 1 for every GPU.
2. AMD's compiler may run on a development machine for the proof, compile only, with a null device: files saved, nobody playing. Its later runs for step 5 are asked for again.
3. CI doesn't fetch AMD's driver. The [licence](../research/amd-shader-compiler-spirv.md#the-licence) covers a machine with an AMD processor and leaves GitHub's machines unclear.

## What would prove the approach wrong

- A shader that keeps all rules and shows clean machine code still hangs the chip.
- AMD's machine code for main, with one entry point per module, still shows lost addresses.
- The bound buffers cost so much that Low misses its 33.3 ms on the AMD integrated GPU.

## Left out on purpose

- Radeon GPU Analyzer's offline mode, LLPC and RADV as judges: they are other compilers and don't have these faults.
- A workaround only for AMD: two paths double what must be tested, and step 1 costs others nothing in a Frame.
- New drivers, clocks or Windows timeouts: no driver found names a fix.
