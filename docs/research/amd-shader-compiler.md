# AMD's Windows shader compiler and device addresses

Date: 2026-12-31. Why shaders of ours hang RDNA 2 GPUs, and what avoids the whole class instead of one case at a time. The steps are in [amd-safe-shaders.md](../plans/amd-safe-shaders.md), every source with what it says in [amd-shader-compiler-sources.md](amd-shader-compiler-sources.md).

**Issue numbers:** #142, #144, #402, #494, #533 and #597 are ours; #35, #108, #115, #131, #133, #134, #137, #140, #141 and #153 are on AMD's tracker, `GPUOpen-Drivers/AMD-Gfx-Drivers`.

**Legend:** [R] read in the source named. [O] measured by the reporter named, not by us. [W] measured by us before. [G] our guess. Nothing was run for this write-up: no GPU, no driver, no build.

## In short

- **It is a known fault of AMD's compiler, not one of ours alone.** AMD's own tracker holds open reports with our forms, our symptom and, in one case, our machine code [R].
- **One trigger is likely shared by several of our cases:** a SPIR-V module with more than one entry point (AMD-Gfx-Drivers#115). 24 of our 42 shader requests make such modules, and every shader that failed stood behind another entry point in its module.
- **It isn't the only one.** #144 has a cause of its own, and there are reports from modules with one entry point.
- So: one entry point per module first, then no pointers inside buffers, then AMD's real compiler asked before any first draw, which works without an AMD chip.

## 1. What our cases have in common

AMD's Windows driver holds two compilers. RDNA 1 and 2, discrete and integrated, get the one that `driverInfo` calls "AMD proprietary shader compiler" (SCPC); RDNA 3 and 4 mostly get LLPC. The address faults below were seen with the first and not with LLPC, RADV or NVIDIA [O #115, #131, #133, #134]. **So every RDNA 1 and 2 player is at risk, not only those with an integrated GPU.**

| Our case | What is known | Closest report |
| --- | --- | --- |
| #144, negative index | The 32-bit rest of an index is zero-extended: 4 GiB off [W] | None found |
| #402, array of cascades by value, spills | Lost with the copy, fine without [W] | #131: a struct copied to a local, wrong and about 1,000 times slower [O] |
| #494, star above the air | "Invalid read at 0, to 4096 bytes" [W] | #115: the same fault text [O] |
| #533, row read in a branch | The wrong register is added to the address [W] | #115, third case in its comments: live registers reused [O] |
| #597, address out of a row | High half of the address is 0, the base is missing [W] | #115 and AltRaw#1519: the same instructions [O] |
| 2026-12-31, grass by the gusts (never in main) | Hung at the first draw. Its machine code was never read | #115, #131, #153 by form only [G] |

**The entry point fault (#115).** The compiler numbers its temporary registers by a count that depends on the entry points before the one it compiles, so an address can be overwritten with 0 before it is used (the reporter's reading of the driver's intermediate code). An empty entry point declared first is enough. In AltRaw, which uses Slang and Vulkan as we do, swapping only the two `OpEntryPoint` lines of one module made its machine code right. With shared modules 5 of 112 shaders were wrong for RDNA 1 and 2, with one entry point per module none [O, driver 26.11.2].

**Where ours stood:** `scatterPlace` 2nd of 2, `texturedFragment` 2nd of 10, `starVertex` 3rd of 4, `grassBlades` 3rd of 14 [R, our requests]. This fits, and proves nothing: most shaders of ours that work stand behind another one too.

**A mend can be luck.** One reporter found that any change of the source moves the fault, as registers are assigned anew [O]. Our rules "read the row in one place" and "by pointer, not by value" changed the outcome each time, but may have treated the symptom [G].

### Do we break a rule ourselves?

| Question | Finding |
| --- | --- |
| `NonUniform` | Every index into `textures[]` that can vary has it. `ui.slang` has none and needs none, as its index is a push constant. It is about descriptors, so loads through addresses need none [R] |
| Aliasing | Slang marks pointers `AliasedPointer` unless told otherwise, the safe choice [R] |
| 16-bit loads through addresses (#133, #134) | None in our shaders [R] |
| Null addresses | We put null into records and guard with a branch (`layBefore`, `last`, `probe`). Valid, but the driver may read before the branch (#153) [O] |
| Bounds | **A gap of ours.** No robustness feature is switched on, so a bad index into a descriptor isn't caught either. Accesses through device addresses are never bounds-checked, whatever is switched on [R, Vulkan spec] |
| Alignment, `Volatile` | **Open.** Needs our stored SPIR-V as text; asked for, not read |
| Barriers | The validation layer reported nothing in any case [W]. Whether it sees accesses through addresses isn't confirmed |

## 2. Which design avoids the class

| Design | What it avoids | Cost | What it touches |
| --- | --- | --- | --- |
| **One entry point per module** | #115's fault, on every GPU alike | None at run time; more, smaller modules | The shader compiler's output and 28 places that make a module. No shader text |
| **No pointer inside a buffer:** a number into a bound buffer instead | Addresses that the compiler must fetch, move and add up | Unmeasured. AMD's guide counts 4 instead of 2 dwords for a dynamic buffer with robust access | 22 pointer members in 7 structs, about 55 uses |
| **No copy of a struct that holds pointers** | #131, #35 and a comment in #115: members came back as their low half twice | Likely none [G] | 14 copies: `GrassNode` 5, `Sky` 4, `Pose` 3, `CanopyNode`, `CoverNode` |
| **Descriptors with `robustBufferAccess2`** | A wrong index: it reads 0 instead of hanging | Unmeasured on our scenes. NVIDIA lists unchecked root views as faster than checked tables [R] | Binding model; no help for addresses |
| `VK_EXT_pipeline_robustness` | The same, chosen per pipeline | As above | Useful to check only some passes |
| One helper that clamps every index | Our own bad indices | A few instructions a read | It can't help where the compiler loses the base: a reporter says so [O] |
| `VK_EXT_descriptor_buffer`, `descriptor_heap` | Nothing here | DXVK keeps both off for AMD's Windows driver on RDNA 2 [R] | Not now |

**Addresses in push constants alone aren't safe:** #115's broken address came from there. They are fine once the module has one entry point: DXVK prefers them on AMD, and calls them no worse than a descriptor [R].

Descriptors aren't free of faults either (#108, #140), but a chip checks a descriptor's range, so most mistakes end as a wrong picture and not as a hang.

## 3. What stops a bad shader before it runs

| Check | #144 | #402 | #494 | #533 | #597 | 2026-12-31 | Needs |
| --- | --- | --- | --- | --- | --- | --- | --- |
| One entry point per module | no | unknown | likely | possible | likely | possible | nothing |
| Our own check of the SPIR-V's forms | no | yes | yes, if copies of large records count | yes | yes | yes | nothing, an ordinary CI test |
| AMD's real compiler, machine code read | with a new rule | yes, by its spills | unknown | yes | yes | unknown, never read | the driver's file, no chip |
| Radeon GPU Analyzer's offline mode, LLPC | no | no | no | no | no | no | another compiler |
| RADV's compiler on CI | no | no | no | no | no | no | another compiler |
| GPU-assisted validation | no | no | no | no | no | no | it checks our addresses, not what the driver makes of them |

- **AMD's compiler runs without a chip.** With `AMDVLK_NULL_GPU` set, `amdvlk64.dll` offers "null devices" such as NAVI21: they make pipelines and give out machine code, and can't draw. AMD's Radeon GPU Analyzer works that way in its live mode, and AltRaw checks every kernel for RDNA 1 to 4 with it [R].
- **Its licence is a question.** The terms in the Analyzer's package allow use "solely in conjunction with systems or components that include or incorporate AMD processors". Whether a GitHub runner counts is for a person to decide.
- **A check of forms exists elsewhere:** AltRaw's build stops on SPIR-V forms that vendor compilers get wrong, the shared module among them. Ours can be a test in C#, beside `SpirvFloats` and `SpirvInvariance`, which walk SPIR-V already.
- **`ShaderCodeTests` missed the grass** because it makes only some pipelines. It should make all, and fail when a shader request has none.

## 4. What keeps a hang from taking the computer down

**What Windows does** [R, Microsoft]: after 2 s without progress it tries to reset the engine that hangs and writes a report, event 0x141, which is never a blue screen itself. If that reset fails, the hang is promoted to one of the whole GPU. A driver that doesn't return within 5 s then, or more than five GPU hangs in a minute, ends in a blue screen.

**Why did this hang end in a restart when six before it didn't?** Not known, as no crash record could be written. Two guesses:

1. **The job drew on.** Its files show it was still working 30 s after the first hang. A second hang on a chip in recovery is the likeliest difference [G].
2. **The driver's recovery failed.** There are reports of that: on an RX 9070 XT with 26.11.2 it never completes and the desktop freezes (#137); on an RX 6800 XT a bad address froze Windows both times (#141) [O].

**Driver versions:** AMD's notes for 26.11.2 and 26.12.1 (2026-12-16, the newest found) name no fix for these faults; #115, #131, #133, #134 and #153 are open. AMD reproduced #131 and gave it to its compiler team. #35 was called fixed in 2025, and #131 looks the same.

**What helps, by us:** stop everything on that chip after the first loss; one process, one scene; nothing else drawing. `VK_EXT_device_fault` is in use already and names the address afterwards. Smaller submits don't help against a shader that never ends or reads a bad address.

**Advice only, for the maintainer to decide:** a page file on the system drive, so that a crash leaves a record; no change of driver, clocks or timeouts. Microsoft asks users not to change the timeout keys.

## 5. How others handle it

| Project | On AMD's Windows driver |
| --- | --- |
| DXVK | "Supporting it is no longer a priority" since 2.7. Uses addresses for constants from push constants; descriptor heap off |
| vkd3d-proton | Recommends RADV; Windows is for developer tests |
| Godot | Offers device addresses to users' own shaders; no use found in its built-in ones. Leaves robust access off for speed |
| bgfx | No use of device addresses found |
| AltRaw | One entry point per module, a check of forms, AMD's compiler without a chip |
| Unreal, id Tech | No primary source found. Not answered |

No engine was found that follows pointers inside buffers on this driver and reports it as stable. That is an absence, not a proof.

## What would prove this wrong

- Our shaders with one entry point per module still show a missing base in AMD's machine code. #597's branch is the test: all 16 forms had the fault, and none should.
- A shader without nested pointers, with one entry point and clean machine code, hangs the chip. Then the cause lies elsewhere: our data, a barrier or the hardware.
- Our SPIR-V shows a wrong alignment or a missing decoration.
