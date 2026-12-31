# Device and swapchain

Status: built (M1 slice 5); a Frame clears the main window until the render graph (slice 7) draws it · Package: `CaelithasEngine.Rendering` (`CaelithasEngine.Rendering.Devices`, `CaelithasEngine.Rendering.Swapchains`)

How the renderer picks a GPU, opens the main window and presents into its swapchain without stalls, allocations or validation errors. Split out of [rendering.md](rendering.md#vulkan-baseline-and-device). HDR format choice: [hdr-output.md](hdr-output.md). Cited sources: [render graph research](../research/render-graph.md) section 6 and [HDR research](../research/hdr-output.md) section 8.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Device check | `DeviceChoice.Gap` is a pure function over a `DeviceInfo`; it names every missing requirement | Testable without a GPU; the player's log says what to upgrade |
| Device order | A device named in `RenderingSettings.Device`, then discrete, integrated, virtual, CPU; ties go to more device-local memory. `--device <name>` (`RenderingOptions.RequiredDevice`) requires a match and fails at start without one | The strongest GPU by default, a manual override for laptops; a measuring run on a machine with two GPUs never falls back to the other one unnoticed |
| Memory | VMA with `VK_EXT_memory_budget`; `GpuMemoryBudget.Fits` keeps use within 90% of the budget | The OS evicts or fails beyond the budget |
| Main window | `UseRendering()` opens it through the Platform and asks the window for its surface | The renderer knows the swapchain it needs; Platform stays free of Vulkan types |
| Present | FIFO, 2 Frames in flight, acquire semaphores and fences per Frame slot, render-finished semaphores per swapchain image. `RenderingSettings.VSync` false presents uncapped: immediate, else mailbox, else FIFO | The Khronos rule for semaphore reuse; FIFO is the only mode every device offers. Measuring runs present uncapped, so the GPU does not idle under vsync and change its clocks between Frames; a driver's own Frame-rate cap still holds (N4a) |
| Present fences | `swapchain_maintenance1` (KHR, else EXT) when the device has it; otherwise a queue wait before recreating | Tells when a present's semaphore and the old swapchain are free |
| Recreate | On `WindowChanges.Resized` or `DisplayChanged`, out-of-date or suboptimal, and a change of `Renderer.Hdr` | One path for every reason |
| Device loss | Any `VK_ERROR_DEVICE_LOST` marks `GpuDevice.IsLost`, and so does a wait that runs out; the Frame throws and every later wait is skipped. A slot's fence is reset only at the submit that signals it | A Frame that failed before its submit left a reset fence nothing would signal, and dispose hung on it (#142): a crashed run must end, not hang. The [Run Log](run-logs.md) gets the GPU, its driver and the call that saw the loss |
| Waits | One limit for every wait on the GPU, dispose included: `RenderingOptions.WaitLimit`, by default 10 s, or 60 s on a software renderer ([below](#when-the-gpu-hangs)) | A GPU that hangs may never report a loss: an AMD driver let `vkWaitForFences` wait for ever (#142). Windows resets a GPU after 2 s, so nothing that will finish takes 10 |
| Careful submits | Off by default: `RenderingOptions.CarefulSubmits`, `Renderer.CarefulSubmits` at run time, `--careful-submits` ([below](#when-the-gpu-hangs)) | A new shader's first draws: nothing more is sent to a GPU that hangs, and the pass has a name |
| Instance | One per `GpuDevice`. The first one to end leaves an empty instance behind until the process ends, and so does the first with validation | The Vulkan loader unloads the layers with the last instance, and an overlay that patched them crashes the next renderer ([gpu-workarounds.md](gpu-workarounds.md), #429) |
| Validation | `RenderingOptions.Validation` or `--validation`: the Khronos layer with synchronization validation, errors counted by our messenger | The layer cannot fail a process; tests assert the count is zero |

## Device

Optional, each with a fallback: mesh shaders, ray query, pipeline libraries, shader objects, HDR colour spaces, fragment shading rate, a transfer queue.

Required (else the device is rejected, naming the gap): Vulkan 1.3, `dynamicRendering`, `synchronization2`, `timelineSemaphore`, `bufferDeviceAddress`, descriptor indexing (runtime arrays, update-after-bind, partially bound, non-uniform sampled-image indexing), `drawIndirectCount`, `drawIndirectFirstInstance`, `multiDrawIndirect`, `shaderDrawParameters`, `shaderInt64` (the GPU Scatter's hash), `shaderDemoteToHelperInvocation` (what `discard` compiles to; every 1.3 device has it), `samplerAnisotropy`, `multiview`, `VK_EXT_memory_budget`.

`GpuDevice.Create` creates the instance with the Platform's surface extensions, `VK_EXT_swapchain_colorspace`, `VK_KHR_get_surface_capabilities2` and each `surface_maintenance1` (KHR and EXT) it offers. The device then takes the `swapchain_maintenance1` whose surface extension is on, KHR first, or goes without present fences. It creates the main window's surface first, so "can present to this window" is part of each `DeviceInfo`. `DeviceQuery` reads properties, heaps, the first graphics queue family that can present, and the features through one `vkGetPhysicalDeviceFeatures2` chain. Extension feature structures join the chain only when the device lists the extension. A machine with no acceptable device fails at start with `NotSupportedException`, listing each device and its gap. The log names every rejected device too.

The device enables exactly the required features plus each optional one it offers, such as `VK_EXT_hdr_metadata`, `swapchain_maintenance1` and, for Crash Reports, `VK_AMD_buffer_marker` and `VK_EXT_device_fault`. `GpuDevice.EnabledFeatures` says which. Mesh shaders are only detected (`DeviceFeatures.MeshShader`) until the mesh shading path enables them in M3. One graphics queue serves everything until async compute (M3).

BRUTAL's Vulkan bindings (Ahwoo.BRUTAL.Vulkan 2026.10.3) cover Vulkan 1.4 core (`VkPhysicalDeviceVulkan14Features`, push descriptors, host image copy, `vkCmdBindIndexBuffer2`), `VK_EXT_mesh_shader` (all three draw calls and the feature structure), `VK_EXT_hdr_metadata` and `swapchain_maintenance1`. For the last one only the KHR entry points are loaded; the EXT shares their structure types, so either extension works. Its wrappers for acquire and present throw on `VK_ERROR_OUT_OF_DATE_KHR`, so `Swapchain` calls the raw function pointers and handles the result itself. VMA's binding has `vmaGetHeapBudgets`.

## Swapchain

`Swapchain.TryBeginFrame` returns `false` for a minimised or zero-sized window and for an out-of-date acquire, and the Frame is skipped. Otherwise it waits for the slot's fence and the slot's last present fence, acquires, and hands out a command buffer from the slot's pool, reset once per Frame. `EndFrame` resets the slot's fence and submits with `vkQueueSubmit2`: wait on the acquire semaphore at colour attachment output, signal the image's render-finished semaphore and the slot's fence, then present.

- **A failed acquire** leaves its semaphore unsignalled with nothing pending, as the spec says, so the slot reuses it after recreating. A suboptimal acquire is used and then recreates, because its semaphore will signal.
- **A failed present** still waits on its semaphore and still signals its present fence, so out-of-date after present only marks the swapchain stale.
- **Recreating** waits for every slot's fence and present fence, or for the queue to go idle without present fences. It then passes the old swapchain as `oldSwapchain` and destroys it. The extent follows the surface, or the window's `PixelSize` when the surface leaves it to the app. It asks for one image more than the minimum, colour attachment plus transfer source (for screenshots, `Swapchain.CanCopyFrom`) and transfer destination when allowed, and opaque composite alpha when offered. `Swapchain.Generation` counts recreations.
- **A lost device** ends the run: no Frame starts on it, and dispose destroys without waiting. The run's exception, or a Scripted Run's exit code 3, reports it, and the Crash Report says what the GPU was at ([run-logs.md](run-logs.md#how-it-works)). No recovery is attempted.
- **HDR metadata** is set on each HDR swapchain when the device has `VK_EXT_hdr_metadata`, from the window's `DisplayInfo` ([hdr-output.md](hdr-output.md#fallback-and-change)).

Between acquire and present, the Rendering Feature's Frame System walks the render graph's plan ([render-graph.md](render-graph.md#the-frame)). Features that draw, such as the ImGui renderer (slice 8), add passes to the graph by Render Phase, so the order Features start in does not matter.

## When the GPU hangs

**Every wait has the same limit** (`GpuDevice.WaitForFences`): a Frame's fence, recreating the swapchain, every wait for an idle GPU and dispose. Running out marks the device lost, and the run ends as at any loss, with its Crash Report.

- **`vkDeviceWaitIdle` takes no limit.** So `GpuDevice.WaitIdle` first gives each queue an empty submit with a fence and waits for that. Only then does it call `vkDeviceWaitIdle`, for the presents.
- **In parts of 1 s.** The limit counts the parts, so a computer that sleeps or a debugger that holds the process uses up one part, not the limit.
- **A hidden window is no hang.** A compositor may hold its images back, so `vkAcquireNextImageKHR` and a present's fence may run out while the GPU is well. Then the Frame draws nothing and the next one asks again. Only if a Frame sent before isn't done either is the device lost.
- **Without a limit still:** what Vulkan gives none, `vkQueueSubmit2`, `vkQueuePresentKHR` and, without present fences, `vkQueueWaitIdle` after the Frames are done.

**Careful submits** are for the first draws of new shaders. The Frame is recorded as ever, but into one command buffer for each pass, and these are sent one at a time: one Frame on its way, a wait after each submit. Before each submit its name is in the Run Log and on the disk (`RunLog.FlushToDisk`), since a computer that goes down loses what the system still held. The Crash Report says `seen by vkWaitForFences for pass views of Frame 0`.

- **What it can't do:** stop the hang. A shader that reads a wrong address does so in a submit of its own too, and that one read is enough. It only keeps more work from piling up behind it. Inside a pass nothing is split: the `views` pass is one submit with the ground, the grass and every mesh.
- **What it costs:** the CPU, the GPU and the disk wait for each other at each of some 15 to 40 passes, so a Frame takes many times as long (not measured). `GpuTimings` counts those waits: never measure with it. Off, it costs one comparison a pass.
- **The whole Frame is recorded before the first submit,** as a pass may write memory that an earlier one's commands read.

## Tests and measurements

- Small tests: `DeviceChoice` (each gap and the order), `GpuMemoryBudget` (the 90% rule), and `SurfaceFormats` (each OS's recorded format lists and every forced mode).
- `Gpu` tests (`PresentTests`) open a real window under validation with synchronization validation. They check that Frames present with zero errors and zero allocations per Frame, and that resize and an HDR mode change recreate the swapchain. Four fake the driver: a submit that reports a lost device, a recording that fails, and a submit that never finishes, with and without careful submits; the Frame fails and dispose returns, and all but the failed recording mark the device lost. A careful Frame of `AtmosphereTests`' dawn shows the same picture as an ordinary one. The nightly runs them on lavapipe under Xvfb ([ci-pipeline.md](ci-pipeline.md)).
- Time to first present (from `UseRendering()` start to the first present returning) is `Renderer.FirstPresentTime`, logged once. Numbers are in the [slice 5 result](../plans/m1-slices-rendering-and-ui.md#5-device-and-swapchain).

## Open questions

- Frame pacing beyond FIFO: `VK_KHR_present_wait2` and mailbox for low latency, after the render graph.
- Does any target GPU need a separate present queue? None seen yet; the device is rejected if no graphics family can present.
- Abandoning a Frame after a successful acquire is not possible today: `EndFrame` always submits. The render graph must keep that true or consume the semaphore.
