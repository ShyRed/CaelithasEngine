# Sources: AMD's Windows shader compiler and device addresses

Read on 2026-12-31 for [amd-shader-compiler.md](amd-shader-compiler.md). "Reported" means by the person who wrote it, not checked by us.

## AMD's driver tracker (GPUOpen-Drivers/AMD-Gfx-Drivers)

| Issue | State | What it says |
| --- | --- | --- |
| [#115](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/115) | open, 2026-10-18 | An address from push constants loses its base when an earlier `OpEntryPoint` stands in the module. RDNA 2 integrated GPU, 26.8.1; the RX 7900 XTX beside it (LLPC) is right. Slang engine, read at 0x0, precision 0x1000 |
| [#115, first comment](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/115#issuecomment-6526427489) | | One entry point: a struct of four pointers in one `OpLoad` gives members 1 to 3 as their low half twice. Loading each by itself is right |
| [#115, second comment](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/115#issuecomment-6617370442) | | RX 6700 XT and Radeon 610M: one entry point per module avoids the loss. Two more faults: `OpPtrAccessChain` then `OpBitcast` drops the offset; live registers reused in inlined calls. Clamping doesn't help |
| [#35](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/35) | closed 2025-08-12 | Addresses copied to a local struct crash or freeze the system, RX 6700 XT. AMD: reproduced, fix ready |
| [#131](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/131) | open, 2026-11-19 | The same form on 26.11.2, RX 6800. AMD: the hang shows with SCPC only, LLPC is fine; ticket with the compiler team |
| [#133](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/133), [#134](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/134) | open | 16-bit loads through addresses drop or mix the address's halves. #133's author also got two blue screens, one in `amdkmdag.sys` |
| [#153](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/153) | open, 2026-12-24 | A load through a null address runs before the branch that guards it: lost 6 of 6 times, 0 of 6 with a real buffer. 26.12.1, RDNA 2 integrated GPU |
| [#108](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/108) | open | RX 5600 XT, Slang: half an address used as a texture index; removing an entry point that never runs avoided it |
| [#140](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/140), [#141](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/141) | open | RX 6800 XT, ray tracing: a descriptor read from the wrong registers; a wrong address by the order of stages. #141's page fault left Windows unresponsive twice |
| [#137](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/137) | open | RX 9070 XT: after one engine timeout recovery never completes on 26.11.2, and the desktop freezes minutes later; 26.10.2 recovered |
| [#122](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/122) | open | After a non-uniform texture sample, loads through addresses take vector registers; the same data in a uniform or storage buffer doesn't |
| [#144](https://github.com/GPUOpen-Drivers/AMD-Gfx-Drivers/issues/144) | open | RX 6800: folding a specialization constant turns a condition round. Another class, noted because we use such constants. Not to be mixed up with our own #144 |

## AltRaw / AlcedoStudio (Slang, Vulkan)

- [Issue 1519](https://github.com/zidage/AltRaw/issues/1519): machine code from null devices NAVI10 and NAVI21, 26.11.2. Form A: the address is 0. Form B: the high half is 0 and the low half only the offset, as in our #597. Swapping the two `OpEntryPoint` instructions alone mends it. No run on a real chip.
- [Pull request 1520](https://github.com/zidage/AltRaw/pull/1520): one module per kernel. Before: 4 of 103 kernels and 1 of 9 newer ones wrong. After: 0 of 112, on both devices.
- [Pull request 1594](https://github.com/zidage/AltRaw/pull/1594): a check of SPIR-V forms in the build. Its rule V1 (`record->array[i]` reads element 0) is for Polaris and Vega.
- [`amd_vulkan_check.py`](https://github.com/zidage/AltRaw/blob/main/scripts/amd_opencl/amd_vulkan_check.py) (Apache-2.0): how the null devices are used. AMD's package holds two driver branches, and RDNA 1 and 2 come from the second.

## AMD: tools, driver, guides

- `AMDVLK_NULL_GPU` in [xgl's `vk_instance.cpp`](https://github.com/GPUOpen-Drivers/xgl/blob/dev/icd/api/vk_instance.cpp) (`DetermineNullGpuSupport`) and in [Radeon GPU Analyzer's `beVulkanBackend.cpp`](https://github.com/GPUOpen-Tools/radeon_gpu_analyzer/blob/master/source/utils/vulkan/backend/beVulkanBackend.cpp).
- [Radeon GPU Analyzer](https://github.com/GPUOpen-Tools/radeon_gpu_analyzer): "Vulkan" mode compiles through AMD's driver, which its releases bundle; "Vulkan offline" uses a static compiler, and AMD points to the live mode for results that match reality. That the static one is LLPC is our reading, not stated there. Terms of the bundled driver: `EULA.txt`, section 2. It opens the installed driver before it sets the variable (`GetTargetGPUNames`, `ListAdapters`).
- PAL's null device: [`platform.cpp`](https://github.com/GPUOpen-Drivers/pal/blob/dev/src/core/platform.cpp) and [`nullDevice/`](https://github.com/GPUOpen-Drivers/pal/tree/dev/src/core/os/nullDevice) (`ndPlatform.cpp`, `ndQueue.cpp`); the device's name in xgl's `vk_physical_device.cpp`.
- [AMD's software agreement](https://www.amd.com/en/legal/eula/amd-software-eula.html), which the driver's release notes link.
- [RDNA performance guide](https://gpuopen.com/learn/rdna-performance-guide/): root descriptors have less validation, and reading outside them can hang the GPU; dynamic buffers cost 2 dwords, 4 with robust access.
- Release notes [26.12.1](https://www.amd.com/en/resources/support-articles/release-notes/RN-RAD-WIN-26-12-1.html) and [26.11.2](https://www.amd.com/en/resources/support-articles/release-notes/RN-RAD-WIN-26-11-2.html).

## Khronos

- [Vulkan, Features, robust buffer access](https://vulkan.lunarg.com/doc/view/1.4.304.1/windows/antora/spec/latest/chapters/features.html): "Buffer accesses through buffer device addresses are not bounds-checked."
- [Vulkan's SPIR-V environment](https://github.com/KhronosGroup/Vulkan-Docs/blob/main/appendices/spirvenv.adoc): `VUID-StandaloneSpirv-PhysicalStorageBuffer64-04708` and `-06314` (every access needs `Aligned`, a multiple of its largest scalar), `VUID-RuntimeSpirv-PhysicalStorageBuffer64-06315` (the address must be that aligned).
- [SPIR-V](https://registry.khronos.org/SPIR-V/specs/unified1/SPIRV.html): `NonUniform`, `AliasedPointer`, `RestrictPointer`, and aliasing.

## Slang

- [Issue 14139](https://github.com/shader-slang/slang/issues/14139): the pointer marks can't be set by attribute, and by its reading pointers become `AliasedPointer` by default. The SPIR-V of our shaders from 2026.17 holds no such mark.
- [Issue 9620](https://github.com/shader-slang/slang/issues/9620): entry points keep their names once a module has several.
- [Issue 14752](https://github.com/shader-slang/slang/issues/14752): at its default level Slang inlines every call, so a helper's loads are copied to each place that calls it.

## Microsoft

- [Timeout detection and recovery](https://learn.microsoft.com/en-us/windows-hardware/drivers/display/timeout-detection-and-recovery), [its registry keys](https://learn.microsoft.com/en-us/windows-hardware/drivers/display/tdr-registry-keys), [0x141](https://learn.microsoft.com/en-us/windows-hardware/drivers/debugger/bug-check-0x141---video-engine-timeout-detected).

## Other engines

- DXVK: [2.7's notes](https://github.com/doitsujin/dxvk/releases/tag/v2.7), [issue 5837](https://github.com/doitsujin/dxvk/issues/5837) (descriptor heap off for AMD on Windows), `dxvk_device.cpp` (`LowerInBoundsCbvToBda`), `dxvk_device_info.cpp`.
- [vkd3d-proton's README](https://github.com/HansKristian-Work/vkd3d-proton).
- Godot: `rendering_device_driver_vulkan.cpp` and [`RenderingDevice`](https://docs.godotengine.org/en/stable/classes/class_renderingdevice.html). For Godot and bgfx, "no use found" rests on GitHub's code search.
- NVIDIA: [descriptors](https://developer.nvidia.com/blog/advanced-api-performance-descriptors/): root views are fast, with "no bounds checking"; a true `buffer_reference_align` allows wider loads.
- RADV without a chip: [Mesa 26.0.0's notes](https://docs.mesa3d.org/relnotes/26.0.0.html). Sources disagree on which version drops `RADV_FORCE_FAMILY`.

## Not found

Unreal's and id Tech's handling of this driver; measured costs of `robustBufferAccess2` on RTX or RDNA 2; any fixed driver version for #115; whether synchronization validation follows device addresses.
