# The proof: does a shared module break our shaders?

Status: **done**, 2026-12-31, with the maintainer's yes ("Yes, compile only"). Part of [amd-safe-shaders.md](amd-safe-shaders.md). It compiled on AMD's driver and drew nothing.

**Verdict: shown for us.** Another entry point in front makes AMD's compiler lose addresses in three of our shaders, as its machine code shows. With one entry point per module, as main has it now, none of the three shows the fault.

**Question:** does another entry point in the module make AMD's compiler lose addresses in our shaders, as AMD-Gfx-Drivers#115 reports?

## The result

Two runs on driver 26.12.1 (0x800161, "AMD proprietary shader compiler"): one for the null device `NAVI21:gfx1030`, one for `RAPHAEL:gfx1036`, the integrated GPU's generation. Each compiled 40 pipelines in 9 seconds, with no submit, and nothing went down. **Both gave the same machine code, byte for byte.**

Faults that `AmdMachineCode` counts, by variant ([below](#the-variants)):

| Shader | A, as it was | B, alone | C, an empty one in front | D, two others swapped | E, the sham | F, ours first |
| --- | --- | --- | --- | --- | --- | --- |
| **P** `litTexturedFragment` | 2 | **0** | 2 | - | 2 | **0** |
| **H** `grassBlades` | 14 | **0** | 16 | 14 | 14 | **0** |
| **S** `starVertex` | 0, one by hand | **0** | as A | as B | as A | **0** |
| **N** `cullNodes` | 0 | - | 0 | - | 0 | - |

- **P:** A is, instruction for instruction, what the driver gave on the real chip the day before. So the null device compiles as the chip's driver does.
- **H, the shader that hung:** it wrote each blade of grass, 12 stores, and read two gust texels through addresses whose high half is a plain 0. That fits the hang of 2026-12-31 without any null address of ours. It was never drawn again, so it stays the likeliest cause and not a shown one.
- **S:** the count misses it. On one of four paths the sky record's address is set to 0, on the other three it is right, and a later read goes through it unguarded: #494's "invalid read at 0". In B that read uses the address itself.
- **Which entry point stands in front matters too, not only how many.** In S, D swaps the two in front, and the fault is gone. In H, D swaps two behind, and nothing changes. So a shared module that works does so by luck.

**What it doesn't show:**

- "0 faults" meant none of the two kinds that `AmdMachineCode` knew then, and S showed that it missed some. **The reader that follows addresses** (step 5a) was tried on the same machine code since: it finds S's fault, 23 places in H-A instead of 14, and nothing in any B, any F, S-D and N. It doesn't look at indices or offsets.
- #402 and #533 weren't tried, and #144 has another cause.
- Only four shaders, from before their mends. It doesn't say that main's shaders are right.
- Whether a chip draws them well: nothing was drawn.

## The shaders

| Key | Entry point | From | What is known |
| --- | --- | --- | --- |
| **P**, the old case | `litTexturedFragment` | #597's branch at 22c43221, `FINE_LIGHT` | The real driver (26.12.1) left the base out in all 16 forms. The only case whose fault we have seen in machine code |
| **H**, the hung one | `grassBlades` | The gust grass before its mend | Machine code never read |
| **S** | `starVertex` | Main before #494's mend | Lost the device; machine code showed no spill |
| **N**, the healthy one | `cullNodes` | `terrain-cull.slang` in main | A module of its own already, never failed |

## The variants

Each is made from the same compiled SPIR-V by editing only the entry point lines. The shader's body stays the same, which is checked.

| Variant | What changes | If #115 is our cause |
| --- | --- | --- |
| **A** | Nothing: the module as the engine makes it | Fault |
| **B** | Every other entry point is dropped | **Clean** |
| **C** | B, with an empty entry point put before it | Fault may return |
| **D** | Two other entry points change places, as many as before stay in front. Needs three | As A, if only their number counts |
| **E**, the sham | An empty function is added that is no entry point | As A, line by line |
| **F** | Ours moves to the front, the others stay | **Clean** |

SPIR-V comes from the engine's own `ShaderCompiler`, so with the pinned Slang. The edits were tried on SPIR-V from the SDK's Slang: bodies identical, `spirv-val` content.

## The controls

1. **Does the method see the fault?** P-A must show "reads near address 0". If it doesn't, the null device doesn't behave as the real driver did, and the job says nothing about the rest.
2. **Does it cry wolf?** N must be clean in every variant.
3. **Is it the entry points, or any change?** E. If E differs from A as B does, what helps is luck and not the entry points.
4. **Does it repeat?** The second null device answers this. Compiling twice within a run doesn't: the driver keeps its own cache on the disk, one file per device, and the second time took a quarter of the first.

All four held. D was the sham at first, but P has no third entry point for it. E and F were added before a run gave any machine code.

## How we know that the chip isn't used

1. The variables are set by the script that starts the process, never inside it: `AMDVLK_NULL_GPU` with the null device's name, `VK_LOADER_DRIVERS_SELECT=*amd*`, `VK_LOADER_LAYERS_DISABLE=~all~`.
2. Before it makes a device, the program lists what the driver offers and stops unless there is exactly one, **with that name**. The real chip reports a product name such as "AMD Radeon(TM) Graphics".
3. It notes `driverInfo`, which must say "AMD proprietary shader compiler", and the driver's version.
4. It has no window, no swapchain and no queue, and calls no submit. A null device may have no queue at all.
5. Radeon GPU Analyzer isn't used, as it opens the real card first ([why](../research/amd-shader-compiler-spirv.md#the-null-device-in-amds-source)).

What is left: the Windows driver's source is closed, so that its null device never opens the chip is likely, not shown. The job therefore runs under the same conditions as a first draw: nobody else at the computer, files saved.

## The job

A headless program beside `ShaderCode`, which reads the machine code already: 4 shaders in up to 6 variants, each twice, with the pipeline layouts of the engine. It wrote one file per compile and `AmdMachineCode`'s findings. It isn't in main: step 5 builds what stays.

## Reading the result

Set before the runs. The first row is what came out.

| P-A | P-B | E | Verdict |
| --- | --- | --- | --- |
| Fault | Clean | As A | **Shown for us.** One entry point per module goes first, as planned |
| Fault | Clean | Clean | Any change moves the fault. The step still helps, but promises nothing: nested addresses go first |
| Fault | Fault | any | **Refuted for this case.** One entry point per module isn't the mend, and no draw before the nested addresses are gone |
| Clean | any | any | The control failed. No verdict; the check needs the real driver, or none |

H and S are read the same way, but only count where A shows a fault. A clean H-A would point to the null address, which no machine code check of today knows: then look in it for a load through the gust address before its test.
