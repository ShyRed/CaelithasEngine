# The proof: does a shared module break our shaders?

Status: **accepted** by the maintainer, 2026-12-31 ("Yes, compile only"); not run yet. Part of [amd-safe-shaders.md](amd-safe-shaders.md). It compiles on AMD's driver and draws nothing.

**Question:** does another entry point in the module make AMD's compiler lose addresses in our shaders, as AMD-Gfx-Drivers#115 reports? One short job answers it.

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
| **D**, the sham | Two other entry points change places, as many as before stay in front | As A, line by line |

SPIR-V comes from the engine's own `ShaderCompiler`, so with the pinned Slang. The edits were tried on SPIR-V from the SDK's Slang: bodies identical, `spirv-val` content.

## The controls

1. **Does the method see the fault?** P-A must show "reads near address 0". If it doesn't, the null device doesn't behave as the real driver did, and the job says nothing about the rest.
2. **Does it cry wolf?** N must be clean in every variant.
3. **Is it the entry points, or any change?** D. If D differs from A as B does, what helps is luck and not the entry points.
4. **Does it repeat?** Every compile runs twice, without a pipeline cache, and must give the same text.

## How we know that the chip isn't used

1. The variables are set by the script that starts the process, never inside it: `AMDVLK_NULL_GPU=NAVI21:gfx1030`, `VK_LOADER_DRIVERS_SELECT=*amd*`, `VK_LOADER_LAYERS_DISABLE=~all~`.
2. Before it makes a device, the program lists what the driver offers and stops unless there is exactly one, **named `NAVI21:gfx1030`**. The real chip reports a product name such as "AMD Radeon(TM) Graphics".
3. It notes `driverInfo`, which must say "AMD proprietary shader compiler", and the driver's version.
4. It has no window, no swapchain and no queue, and calls no submit. A null device may have no queue at all.
5. Radeon GPU Analyzer isn't used, as it opens the real card first ([why](../research/amd-shader-compiler-spirv.md#the-null-device-in-amds-source)).

What is left: the Windows driver's source is closed, so that its null device never opens the chip is likely, not shown. The job therefore runs under the same conditions as a first draw: nobody else at the computer, files saved.

A second run names the null device of the integrated chip's own generation, if the list has one.

## The job

A headless program of about 200 lines beside `ShaderCode`, which reads the machine code already: 4 shaders x 4 variants (N has only A and C) x 2 runs, with the pipeline layouts of the engine. A few seconds of compiling after the build. It writes one file per compile and a table of `AmdMachineCode`'s findings.

## Reading the result

| P-A | P-B | D | Verdict |
| --- | --- | --- | --- |
| Fault | Clean | As A | **Shown for us.** One entry point per module goes first, as planned |
| Fault | Clean | Clean | Any change moves the fault. The step still helps, but promises nothing: nested addresses go first |
| Fault | Fault | any | **Refuted for this case.** One entry point per module isn't the mend, and no draw before the nested addresses are gone |
| Clean | any | any | The control failed. No verdict; the check needs the real driver, or none |

H and S are read the same way, but only count where A shows a fault. A clean H-A would point to the null address, which no machine code check of today knows: then look in it for a load through the gust address before its test.
