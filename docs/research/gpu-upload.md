# GPU upload and residency research (CaelithasEngine) - 2026-12

Date: 2026-12-13. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify.

Scope: M2 slice 11 "GPU upload and residency". Texture format rules: [packs-and-ktx2.md](packs-and-ktx2.md).

## 1. Image transfer granularity and buffer offsets

**Findings**
- [V] `minImageTransferGranularity` is in compressed texel blocks for block formats, in texels otherwise. https://docs.vulkan.org/spec/latest/chapters/devsandqueues.html
- [V] (0,0,0) means whole mip levels only: offsets must be zero and extents must equal the subresource. Same page.
- [V] (Ax,Ay,Az), powers of two: offsets are multiples of A. Width is a multiple of Ax, or x plus width reaches the image width. Same for height and depth. Same page.
- [V] Graphics and compute queues must report (1,1,1). Other transfer queues may report (0,0,0). Same page.
- [V] `vkCmdCopyBufferToImage` valid usage: `bufferOffset` is a multiple of the texel block size (colour formats), a multiple of 4 for depth/stencil, and a multiple of 4 on a family with neither graphics nor compute unless `maintenance11` is enabled. https://registry.khronos.org/vulkan/specs/latest/man/html/vkCmdCopyBufferToImage.html
- [V] `imageOffset` and `imageExtent` must respect the queue family granularity (VUID 07738). https://registry.khronos.org/vulkan/specs/latest/man/html/vkCmdCopyBufferToImage2.html
- [V] `optimalBufferCopyOffsetAlignment` is an optimum, not a rule; one NVIDIA report shows 1. https://registry.khronos.org/vulkan/specs/latest/man/html/VkPhysicalDeviceLimits.html
- [V] `VK_KHR_maintenance11` proposes (1,1,1) on transfer-only queues and drops the multiple-of-4 rule. https://docs.vulkan.org/features/latest/features/proposals/VK_KHR_maintenance11.html
- [V] Real families: an RTX 3080 Laptop report has a transfer-only family (2 queues) at (1,1,1). https://vulkan.gpuinfo.org/displayreport.php?id=35378 . RADV sets (1,1,1) on every family; its SDMA transfer queue needs an experimental flag or a drirc opt-in. https://gitlab.freedesktop.org/mesa/mesa/-/blob/main/src/amd/vulkan/radv_physical_device.c . ANV sets (1,1,1) in one place. https://gitlab.freedesktop.org/mesa/mesa/-/blob/main/src/intel/vulkan/anv_physical_device.c
- [M] AMD proprietary and Windows Intel not checked.

**Recommendation**
- Copy whole-width bands of block rows; band height is a multiple of the granularity height. Align staging slots to 16 (meets block size and the multiple of 4).
- Skip a transfer family that reports any zero component. Fall back to the graphics queue.

**Gotchas**
- The last band may be shorter: `y + height` reaching the image height is allowed. Mips below 4x4 still occupy one whole block.
- RADV hides its transfer family by default and lavapipe has none (section 4).

## 2. Queue family ownership transfers

**Findings**
- [V] Exclusive-sharing resources need an explicit release on the source family and acquire on the destination. Release: `srcQueueFamilyIndex` = source, `dstQueueFamilyIndex` = destination, on a source-family queue. Acquire: same two indices, on a destination-family queue. https://docs.vulkan.org/spec/latest/chapters/synchronization.html#synchronization-queue-transfers
- [V] Release ignores the destination access mask. Acquire ignores the source access mask. Release also ignores `dstStageMask`, acquire `srcStageMask`, unless `VK_DEPENDENCY_QUEUE_FAMILY_OWNERSHIP_TRANSFER_USE_ALL_STAGES_BIT_KHR` (maintenance8) is set. The spec says set the ignored masks to 0. Same page.
- [V] Acquire must match the release range exactly. A semaphore orders them. Before maintenance8, only `ALL_COMMANDS` is a valid stage for these. Same page.
- [V] A layout transition done with a transfer needs equal `oldLayout` and `newLayout` in both barriers. It runs once, between release and acquire. Same page.
- [V] A transfer may be skipped when the content is not needed. After a release without acquire the contents are poison. Same page.
- [V] Khronos example: copy, release barrier (src stage TRANSFER, src access MEMORY_WRITE), semaphore, then on graphics an acquire barrier (dst stage VERTEX_ATTRIBUTE_INPUT, dst access MEMORY_READ). One unified queue needs only a memory barrier. https://github.com/KhronosGroup/Vulkan-Docs/wiki/Synchronization-Examples
- [V] NVIDIA: use the copy queue for work not needed soon; do not use it for work needed at once; the engine is built to saturate PCIe. https://developer.nvidia.com/blog/advanced-api-performance-async-copy
- [V] AMD: a DX12 copy queue helped (about 10% of frame time) only after uploads were double-buffered; shared system memory makes queues contend. https://gpuopen.com/learn/concurrent-execution-asynchronous-queues/

**Recommendation**
- Transfer queue: copy, release (dst masks 0), signal a semaphore. Graphics submit waits at `ALL_COMMANDS`, then the acquire (src masks 0) moves `TRANSFER_DST` to `SHADER_READ_ONLY`.
- Sample an uploaded image one Frame after its submit (double-buffered). Same queue: one memory barrier, no semaphore.

**Gotchas**
- A transfer-only queue cannot move an image to a shader layout [M]; do it in the graphics-side acquire.
- Never copy into a resource still in flight on graphics; upload to fresh resources.

## 3. Mip selection by screen size

**Findings**
- [V] Unreal's streamer takes, per component, world bounds and texel world sizes, and a viewpoint, and computes the resolution for a good texel-per-pixel ratio. https://dev.epicgames.com/documentation/en-us/unreal-engine/texture-streaming-overview-for-unreal-engine
- [V] An over-budget plan drops one mip at a time; visible mips are kept longest. Same page.
- [V] `r.Streaming.PoolSize` default 1000 (MB). `r.Streaming.MipBias` default 0 (1 drops one mip). `r.Streaming.MinMipForSplitRequest` default 10 (visible mip loads first). `r.Streaming.MaxNumTexturesToStreamPerFrame` default 0 (no limit), only active with `r.Streaming.AmortizeCPUToGPUCopy`. https://dev.epicgames.com/documentation/unreal-engine/unreal-engine-console-variables-reference
- [S] `UTexture` has a static minimum resident mip count (`GMinTextureResidentMipCount`) that is never streamed. https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/Engine/UTexture (found by search, value not read). [M] The default is 7 mips.
- [V] id Tech 5 (van Waveren, SIGGRAPH 2009): a feedback buffer says which pages are needed. If physical pages run out, raise a global feedback LOD bias until the working set fits. A coarse page is upsampled at once and finer data blends in later. Pages are fetched in the background, with free, LRU and locked lists. https://mrelusive.com/publications/presentations/2009_siggraph/05-JP_id_Tech_5_Challenges.pdf
- [M] id Tech 7 talks not checked.

**Recommendation**
- v1 CPU estimate: `level = clamp(floor(log2(maxDim / screenTexels)), 0, tailStart)`, the smallest level at least as large as the on-screen texel count.
- Tail mips (every level at or below 64 px) are always resident and load with the Asset. Move the wanted level one step per Frame, with half-level hysteresis.
- Full pool: raise one global bias, like Unreal's `MipBias` and id's feedback bias. GPU feedback later.

**Gotchas**
- Unreal's docs give the inputs, not a "texel factor" formula. The formula above is ours.

## 4. VK_EXT_memory_budget and lavapipe

**Findings**
- [V] `heapBudget[i]`: guideline for how much the process can use before allocations may fail or slow down; may change with other system activity. `heapUsage[i]`: estimate of what this process allocated from the heap. Values are not invariant. Budget is non-zero and at most the heap size for heaps below `memoryHeapCount`. https://registry.khronos.org/vulkan/specs/latest/man/html/VkPhysicalDeviceMemoryBudgetPropertiesEXT.html
- [V] The spec gives no refresh interval. VMA reads it once per `vmaSetCurrentFrameIndex` call to avoid a query per allocation, and says `budget - usage` is what can probably be allocated. `vmaGetHeapBudgets` is cheap enough for every frame. https://github.com/GPUOpen-LibrariesAndSDKs/VulkanMemoryAllocator/blob/master/include/vk_mem_alloc.h
- [V] VMA: going over budget can stall, fail with `VK_ERROR_OUT_OF_DEVICE_MEMORY` or cause a TDR. Same file.
- [V] DXGI `QueryVideoMemoryInfo` gives a per-process budget; a process over it is likely to stutter. https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_4/nf-dxgi1_4-idxgiadapter3-queryvideomemoryinfo . [M] Vulkan on WDDM maps to it; Linux NVIDIA and AMD use driver estimates.
- [V] Lavapipe (`lvp_device.c`): `EXT_memory_budget` on; one heap, size = total RAM on 64-bit; `heapBudget[0]` = available system memory (0 on failure); `heapUsage[0]` = `mallinfo2().uordblks` plus llvmpipe's memory file size. https://gitlab.freedesktop.org/mesa/mesa/-/blob/main/src/gallium/frontends/lavapipe/lvp_device.c
- [V] Lavapipe sets `textureCompressionBC = true` and reports one queue family (graphics, compute, transfer), 2 queues, granularity (1,1,1). Same file and `lvp_private.h`.

**Recommendation**
- Read the budget once per Frame. Textures get 60%, meshes 15%, render targets 25% of `min(heapBudget, heapSize)` for the device-local heap, minus `heapUsage` of non-pool objects. Evict least recently wanted levels, highest first, past 90% of a share (down to 80%).
- Leave 10% headroom for swapchain, pipelines and driver. Without the extension use 80% of the heap size [M].
- Lavapipe's heap is host RAM and its budget moves with the whole system: cap the pools at 1 GiB in CI.

**Gotchas**
- Lavapipe has no dedicated transfer family: tests take the fallback path. A fake queue-family list is needed to test the transfer path.
- Budget can fall below usage after another process starts: evict then, do not allocate.
- Render targets cannot be evicted; lower render scale first. [M]

## 5. Per-Frame upload budget

**Findings**
- [V] Unreal caps streamed 2D textures per frame (`r.Streaming.MaxNumTexturesToStreamPerFrame`, off by default) and temporary update memory (`r.Streaming.MaxTempMemoryAllowed`). https://dev.epicgames.com/documentation/en-us/unreal-engine/texture-streaming-configuration-in-unreal-engine
- [V] AMD and NVIDIA: DMA copies overlap graphics only with lead time (section 2).
- Calc: 8 MiB in 2 ms is 4.2 GB/s, well below PCIe 3.0 x16 (about 12 GB/s [M]). It holds two 2048 px BC7 base levels.

**Recommendation**
- Keep 8 MiB and 2 ms. Stop the Frame's upload when either runs out.
- A 4096 px BC7 base mip is 16 MiB: split it into bands over several Frames. Tails load with the Asset, outside the budget.
- Make both numbers settings; measure with [gpu-timing.md](gpu-timing.md).

**Gotchas**
- Tests use a fake clock for the time cap.
- Ring size: 2 to 3 Frames of budget (about 24 MiB) [M].

## 6. Default Asset Cache budget

**Findings**
- Calc: one 2048x2048 BC7 level is 4 MiB (16 B per 4x4 block). The full chain is 5,592,432 B, about 5.33 MiB. 2 GiB holds 512 base levels or 383 full chains.
- [V] Unreal's local derived data cache is age-based: legacy files are deleted after 8 days, and the page gives no default size cap (a sample log shows 512 MB). https://dev.epicgames.com/documentation/en-us/unreal-engine/using-derived-data-cache-in-unreal-engine
- [S] Steam shader caches in user issues run from tens of MB to several GB (1.9, 3.8, 9.4 GB); no Valve page gives a size. https://github.com/ValveSoftware/steam-for-linux/issues/13647 , .../8076 , .../7408

**Recommendation**
- Keep 2 GiB: 383 full-chain atlases cover a forest zone. Make it a setting and add an age rule (30 days unused) beside the size rule, as Unreal does.

**Gotchas**
- The repo note "about 4 MiB each with mips" undercounts: it is 5.33 MiB with the chain. If the Asset Cache holds the zstd-compressed KTX2, the size on disk is smaller.
