# GPU driver and vendor workarounds

Every quirk of a GPU vendor, driver or software renderer that the engine works around, or knows about and has not yet worked around. CI renders on lavapipe only, so most of these cannot show there: a workaround without a row looks like pointless code and gets tidied away, and the bug returns on hardware nobody tests until a player does.

**Rule:**
- A workaround for a specific vendor, driver or renderer gets a row here in the same change.
- The code carrying the workaround names its row's issue in a comment.
- A row is removed only when its "When to remove" condition is met and its guard passes on the affected GPU without the workaround.

Test machines are the RTX 5090, the AMD integrated GPU (RDNA) and a laptop RTX 3070 (115 W) ([nature-calibration.md](../research/nature-calibration.md)). "Guard" names the test that catches a regression and where it must run.

## Worked around

| Quirk | Seen on | Cause | Workaround | Guard | When to remove | Links |
| --- | --- | --- | --- | --- | --- | --- |
| Device lost seconds after Play | AMD Windows driver 26.11.2, RDNA 2 iGPU | The shader compiler splits a constant off a device-address index into the load's immediate offset and zero-extends the 32-bit rest. A negative rest reads 4 GiB away. | Build device-address indices from non-negative terms: `scatter.slang` `third()` and the slot index; a warning in `terrain.slang`; the rule in [rendering.md](rendering.md) | `GpuScatterTests` grass, on an AMD GPU (lavapipe and NVIDIA compute the address correctly) | Keep the non-negative form even after an AMD fix: it costs nothing | #144, #152, #153 |
| Renderer fails to start: `vkCreateDescriptorPool` returns `VK_ERROR_UNKNOWN` | AMD Windows driver 26.11.2 | The driver reports the update-after-bind descriptor limits as 0xFFFFFFFF ("no limit"). The Vulkan bindings expose these uint32 limits as signed ints, so they read as -1. | Compare device limits as unsigned: `MaterialTable.TextureCapacity`, and the image limits in `GpuDevice` | `MaterialCapacityTests` (headless, with AMD's value as a row) | When the bindings expose uint32 limits as unsigned | #147 |
| Impostor bake goldens differ by 1 px between CI runners | lavapipe on Intel and on AMD GitHub runners | The sRGB store's rounding into an sRGB-format target differs between the runners' CPUs | Encode sRGB in the shader into a UNORM target: `impostor-bake.slang`, decoded in `impostor-resolve.slang` | The `impostor-*` goldens on CI's sharded runners | Keep: explicit encoding is byte-identical everywhere | #125 |
| Gpu tests crash (SIGSEGV) in the cloud trace | Mesa lavapipe (llvmpipe) on CI's Ubuntu runners | A null load inside the JIT-compiled shader when threads return early, divergently, before the march; a shader holding two marches fails to compile | `clouds.slang`: `layerSpan` picks its result with selects and `trace` has no early return; the uncovered pixels are traced by `edgeMain`, not inside `reprojectMain` | `AtmosphereTests` and `ExposureTests` on lavapipe (the PR tier's Gpu shards) | When CI's Mesa runs the early-return form without crashing; `edgeMain` may stay | #250 |
| A plain indirect draw draws nothing, or too few commands | Mesa 26.2.4 lavapipe (CI's renderer) | A plain `vkCmdDrawIndexedIndirect` keeps the count buffer of the last `vkCmdDrawIndexedIndirectCount` in the renderer's state and takes its count (`handle_draw_indirect` in Mesa's `lvp_execute.c`) | Every indirect draw in the Views pass is counted, for a fixed number of commands too ([gpu-culling.md](gpu-culling.md#pass-order)): `TerrainDraw.DrawPhase`, `GrassDraw.DrawPair` | `GpuScatterTests` grass on lavapipe: the blades drawn without foliage before them | When CI's Mesa resets the count; the counted form may stay | #311 |
| The start-up Parity Probe times out in a process's first Renderer, so `NoiseParity` is `Failed` | Mesa lavapipe (llvmpipe) on CI's Ubuntu runners | llvmpipe compiles a shader for the CPU at its first dispatch, not when the pipeline is created: 1 to 3 s inside the 2 s wait | `Renderer.NoiseProbeCpuTimeout`: a CPU device gets 30 s; a GPU keeps 2 s, which still catches a hung one | `NoiseProbeTests` run alone (`gpu-tests.yml -f classes="NoiseProbeTests"`), so its Renderer is the first | When lavapipe compiles at pipeline creation | #358 |
| Some drivers crash on a pipeline cache from another driver or device | Various (defensive) | A foreign or stale `VkPipelineCache` blob is undefined input to the driver | A header with vendor, device, driver version, UUID and the data's SHA-256 wraps the blob. It is checked before use, and on any mismatch the cache starts empty ([shader-cache.md](../research/shader-cache.md), section 3) | `PipelineCacheBlobTests` (headless) | Keep | — |

## Known, not yet worked around

| Quirk | Seen on | What is known | Guard | Links |
| --- | --- | --- | --- | --- |
| Transmittance table at 42 dB against its 80 dB floor | AMD Windows driver 26.11.2, RDNA 2 iGPU | The other four atmosphere tables pass. lavapipe and the RTX 5090 reach about 140 dB, so it is not float noise. It is suspected to be float controls or a precision loss in `exp`/`sqrt` or a large-radius ray-sphere intersection under AMD's compiler. The floor is not loosened. | `AtmosphereTests.The_GPU_tables_match_the_CPU_reference_within_a_PSNR_floor`, on an AMD GPU | #146 |
