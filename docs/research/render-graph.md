# Render graph research (CaelithasEngine) - 2026-12

Date: 2026-12-11. Legend: [V] = fetched and checked this session; [M] = from memory, re-verify.

Scope: `docs/design/rendering.md` sections "Render graph", "Swapchains", "Gotchas", "Debug Views and tests". Section 1 of `docs/research/rendering.md` only names Frostbite and Themaister; this goes deeper.

## 1. Graph shape: rebuild per frame or bake rarely

**Findings**
- [V] Themaister's Granite: modules declare passes, reads, writes, sizes and formats. The graph may be declared once at startup, every frame, or when frame structure changes. A "bake" step validates, walks back from the backbuffer to cull, flattens to an order, reorders to widen producer-consumer gaps, maps logical to physical resources, builds aliases and per-pass barrier lists. Per frame, only physical assignment and barrier emission run. Bake costs CPU, and reordering and aliasing can add barriers. https://themaister.net/blog/2017/08/15/render-graphs-and-vulkan-a-deep-dive/
- [V] Unreal RDG is immediate-mode: every frame, setup code adds passes and creates resources, then the graph compiles (cull, transitions, aliasing, async fences), then deferred lambdas record. Lambdas must be side-effect free and captured memory must outlive execution. `r.RDG.ImmediateMode` runs passes inside `AddPass` for debugging, with optimisations off. https://dev.epicgames.com/documentation/en-us/unreal-engine/render-dependency-graph-in-unreal-engine
- [V] AMD Render Pipeline Shaders (MIT in the repo, though one page still mentions an evaluation licence; confirm before use): frontend declares resources and a node sequence, a runtime compiler schedules, a backend emits API commands. It has a barrier generator and an aliasing scheduler. The page says nothing on caching. https://github.com/GPUOpen-LibrariesAndSDKs/RenderPipelineShaders
- [V] Frostbite FrameGraph (GDC 2017): a graph of all passes and resources, built so features stay decoupled. [M] The talk covers per-frame setup, compile, execute. https://www.gdcvault.com/play/1024612/FrameGraph-Extensible-Rendering-Architecture-in

**Recommendation**
- Keep our "rebuild only on change" design, split in two. Plan: pure CPU compile of declarations into an immutable plan (order, culled set, barrier lists, alias map). Executor: per frame, walks the plan and calls pass delegates. Rebuild the plan on feature, View count or size-class change; a resize only recreates targets.
- Pass callbacks must be static delegates or struct interfaces that take a `FrameContext` (no capturing lambdas, per AGENTS.md). Per-frame data goes in the context, never in closures.

**Gotchas**: dynamic pass counts (per-View passes) change the plan; treat View count as a plan key, as the design says. Conditionally skipped passes (disabled feature) still need their alias hand-off barriers [V, Granite].

## 2. Barriers with synchronization2

**Findings**
- [V] Derivation, Granite style: each use gives an invalidate entry (stage, access, layout) and each write a flush entry. Write-only uses transition from UNDEFINED. Read-only uses leave a no-access marker so a later write waits for the read (write-after-read). Per-resource state (last stage, access, layout) drops redundant barriers.
- [V] Khronos examples: one global memory barrier is generally cheaper than many per-resource barriers. Keep per-resource barriers for image layout transitions and queue ownership transfers. Semaphore waits already make memory visible, so extra barriers around them can go. A full pipeline barrier is a debugging tool only. https://github.com/KhronosGroup/Vulkan-Docs/wiki/Synchronization-Examples
- [V] sync2 details: stage and access are in one struct (`VkImageMemoryBarrier2`), and barriers go in one `VkDependencyInfo`. Layouts `ATTACHMENT_OPTIMAL` and `READ_ONLY_OPTIMAL` remove manual colour/depth layout matching. Equal old and new layouts means no transition. `TOP_OF_PIPE` and `BOTTOM_OF_PIPE` are deprecated (use `NONE` / `ALL_COMMANDS` with a `NONE` access mask). `vkQueueSubmit2` signals at the stage you name, so use `ALL_COMMANDS` for the old behaviour. https://docs.vulkan.org/guide/latest/extensions/VK_KHR_synchronization2.html
- [V] Ownership transfer needs a release barrier on the source queue and a matching acquire on the destination, with the same layout transition on both halves, ordered by a semaphore. It may be skipped when contents are discarded (old layout UNDEFINED). Same examples page.
- [V] A transition from UNDEFINED may discard contents; equal layouts preserve them. A transition must follow all prior accesses in the old layout and precede all in the new, else it is a data race. https://docs.vulkan.org/spec/latest/chapters/synchronization.html
- [V] Sync validation is part of the Khronos validation layer (enable via Vulkan Configurator); LunarG has a whitepaper. https://docs.vulkan.org/guide/latest/synchronization.html [M] It reports hazards such as read-after-write, write-after-read and write-after-write. Its multi-queue coverage has been the weakest part; re-check the current SDK notes.

**Recommendation**
- Plan output per pass: one `VkDependencyInfo` with at most one global memory barrier plus image barriers only for layout changes. Batch all barriers before a pass into one `vkCmdPipelineBarrier2`.
- Single graphics queue in M1 (no ownership transfers). Design the declaration to carry a queue field now (the design doc already does), but compile errors for any non-graphics queue until M3. For async compute later, prefer concurrent sharing for the few cross-queue resources (Granite's choice).

**Gotchas**: write-after-read hazards are the classic omission: the plan must remember the last readers. Depth with stencil needs both aspects in the barrier. Layout-sensitive resources (images) and buffers differ: buffers need no layout, only the global barrier. Timestamp writes (`vkCmdWriteTimestamp2`) take a stage and need the same care as barriers.

## 3. Transient resources and aliasing

**Findings**
- [V] Granite aliases resources with matching size and format and non-overlapping lifetimes. Ownership moves along a ring; at each hand-off the layout resets to UNDEFINED and barrier state is copied. History or feedback images are excluded. Aliasing can add barriers, so it pays under memory pressure.
- [V] Unreal's transient allocator shares memory between non-overlapping lifetimes and lowers peak memory against a pool; code must not assume contents persist. It can be switched off with a console variable.
- [V] VMA: size and alignment are the maximum across the aliasing resources, and memory types are the intersection (empty means no aliasing). Use `vmaCreateAliasingImage` / `...2` (with offset) to bind onto an existing allocation, or `vmaBindImageMemory2` at offsets. GPU work on aliasing resources must not overlap, memory barriers enforce that, and the first barrier on the next user starts from `UNDEFINED`. https://gpuopen-librariesandsdks.github.io/VulkanMemoryAllocator/html/resource_aliasing.html (MIT)

**Recommendation**
- M1 (UI only, one FP16 scene target, one swapchain image): do not alias. A pool of render targets keyed by (format, extent, usage) with reuse across frames covers it. The saving would be a few MB.
- Do compute lifetimes in the plan from M1 (it is cheap and tests well), and expose "peak transient bytes with and without aliasing" as a plan statistic. Switch aliasing on in M2, when the Hi-Z pyramid, shadow cascades, GTAO and bloom chains arrive. A switch (like Unreal's) keeps a bisection path.


## 4. Testing without a GPU

**Findings**
- [V, search snippets only] Hobby-scale repos share one pattern: compile is a pure CPU step giving an inspectable plan, execution replays it, tests assert the plan: `sarpsenturk/orion-engine` issues 1-2, `DarkenedGit/DarkEngine6` PR 43 (includes a fuzz test against an independent model).

**Recommendation**
- Behaviour tests on the public graph interface, per AGENTS.md: declare passes, compile, assert (a) pass order respects dependencies, (b) unused pass culled, (c) barrier list per pass (stage, access, layout), (d) first use transitions from UNDEFINED, (e) final swapchain transition to present, (f) resize keeps the plan and recreates targets.
- A model-based property test: generate random DAGs, compile, then replay the plan on a tiny hazard simulator that tracks last writer and readers per resource. Assert no read-after-write, write-after-read or write-after-write hazard without a covering barrier. This is the CPU twin of sync validation and replaces many examples (one property test, as AGENTS.md prefers).
- Fake command recorder: an `IPassRecorder`-like struct interface implemented by a fake that stores commands in a preallocated array. Test that executing the plan emits barrier calls in plan order and that recording allocates nothing (allocation counter, warm run).
- Real validation stays in the nightly lavapipe run with sync validation on. [M] Lavapipe supports Vulkan 1.3 but check `synchronization2` and dynamic rendering support in the Mesa version CI uses.


## 5. Final output pass and the swapchain image

**Findings**
- [V] Granite designates one backbuffer resource as the graph output and runs a final blit if the backbuffer size differs from the swapchain size.
- [V] Khronos: semaphores for render-finished should be per swapchain image (indexed by the acquired image index), not per frame in flight, because `vkQueuePresentKHR` cannot signal a fence. Acquire semaphores, fences and command buffers stay per frame in flight. `VK_EXT_swapchain_maintenance1` adds a present fence and safe teardown. https://docs.vulkan.org/guide/latest/swapchain_semaphore_reuse.html

**Recommendation**
- The swapchain image is an imported resource, bound per frame after acquire. Its declared first use is a write (UNDEFINED to `ATTACHMENT_OPTIMAL`, load op clear or don't care) and its final state is `PRESENT_SRC_KHR`. The plan expresses the final transition as a pass-less "export" so tests can check it.
- The output pass reads the FP16 scene target (sampled), applies scale (render scale, bilinear or the later upscaler) and encodes to sRGB, HDR10 or scRGB, then the UI pass draws over it in the swapchain format. Per ADR 0011 the UI is linear at paper white, so order is scene -> UI composite in linear -> encode. Keep UI in the FP16 target and encode once, or draw UI after encode with its own encode; this is an open question (below).

**Gotchas**: out-of-date on acquire or present means skip the frame and recreate, with the semaphore not consumed on failure (spec wording checked in section 6). Minimised windows give a zero extent: skip the frame. Screenshot readback needs the encoded image copied before present, with its own barrier from the plan.


## Consequences for M1

M1 scope: single graphics queue, plan/executor split, barriers from declarations, timestamps, imported swapchain, encode pass, pooled targets. M2: aliasing, history, per-View, secondary buffers. M3: async compute.

- `docs/design/rendering.md` "Render graph": state the plan/executor split, "no capturing lambdas in pass callbacks", "single graphics queue until M3", "aliasing in M2, pooled targets in M1" and the imported swapchain image with per-image render-finished semaphores. Add the swapchain semaphore rule to "Swapchains" (it currently says only "2 frames in flight").
- `docs/plans/m1-first-light.md` slice 7: add the hazard-simulator property test and the plan dump; say aliasing is out of scope; the "fake command recorder" test is the allocation test.

**Open for the slice session**
- Where does UI composite relative to the encode pass in HDR (draw in the FP16 target then encode, or encode then draw UI at paper white)? Decide with the ImGui slice.
- ~~Does the lavapipe version in nightly CI support sync2, dynamic rendering and sync validation?~~ Yes: section 6.
- Current sync validation coverage of multiple queues (needed before M3).

## 6. Acquire failure and the nightly's lavapipe (slice 5, 2026-12-12)

**Acquire semaphore after a failed acquire.** The WSI chapter says: "If vkAcquireNextImageKHR does not successfully acquire an image, semaphore and fence are unaffected" ([wsi.adoc](https://github.com/KhronosGroup/Vulkan-Docs/blob/main/chapters/VK_KHR_surface/wsi.adoc)). The semaphore passed in had to be unsignalled with nothing pending (VUID-vkAcquireNextImageKHR-semaphore-01286 and -01779, [refpage](https://docs.vulkan.org/refpages/latest/refpages/source/vkAcquireNextImageKHR.html)), so after `VK_ERROR_OUT_OF_DATE_KHR` or `VK_TIMEOUT` it is still reusable, also after recreating the swapchain. `VK_SUCCESS` and `VK_SUBOPTIMAL_KHR` both submit the signal, which must then be waited on. A Frame abandoned after a successful acquire must consume the signal with a submit that waits on it before reuse (common practice; no primary source states it). The Khronos guide's rule: acquire semaphores per frame slot, render-finished semaphores per swapchain image ([swapchain semaphore reuse](https://docs.vulkan.org/guide/latest/swapchain_semaphore_reuse.html)).

**Present that fails.** For `VK_ERROR_OUT_OF_DATE_KHR` and `VK_ERROR_SURFACE_LOST_KHR` "the set of queue operations is still considered to be enqueued", so the present's wait semaphores are still waited on ([vkQueuePresentKHR](https://docs.vulkan.org/refpages/latest/refpages/source/vkQueuePresentKHR.html)). A present fence attached under `swapchain_maintenance1` still signals; section 8 of the [HDR research](hdr-output.md) covers it.

**Lavapipe in the nightly.** The nightly run [48899375649](https://github.com/ShyRed/CaelithasEngine/actions/runs/48899375649) on ubuntu-latest (Ubuntu 26.04) logged `llvmpipe (LLVM 22.1.2, 256 bits)`, Vulkan 1.4.354, Mesa 26.2.4. In Mesa's [lvp_device.c](https://gitlab.freedesktop.org/mesa/mesa/-/blob/mesa-26.2.4/src/gallium/frontends/lavapipe/lvp_device.c) lavapipe reports Vulkan 1.4 when built on LLVM 10 or later and turns on `synchronization2`, `dynamicRendering`, `timelineSemaphore`, `bufferDeviceAddress`, the descriptor indexing features, `drawIndirectCount`, `shaderDrawParameters`, `samplerAnisotropy` and `multiview`. `multiDrawIndirect` follows an llvmpipe capability. It offers `VK_EXT_memory_budget`, `VK_EXT_hdr_metadata`, `VK_EXT_mesh_shader` and both `swapchain_maintenance1` extensions. The WSI extensions exist only in builds with a window system, which Ubuntu's has.

**Sync validation.** Ubuntu 26.04's `vulkan-validationlayers` is 1.4.341.0 ([packages](https://packages.ubuntu.com/search?keywords=vulkan-validationlayers&searchon=names&suite=all&section=all)). Its [layer manifest](https://github.com/KhronosGroup/Vulkan-ValidationLayers/blob/vulkan-sdk-1.4.341.0/layers/VkLayer_khronos_validation.json.in) has synchronization validation, off by default. An app turns it on with `VkValidationFeaturesEXT` and `VK_VALIDATION_FEATURE_ENABLE_SYNCHRONIZATION_VALIDATION_EXT`, and a shell with `VK_LAYER_ENABLES` set to the same name. No layer setting fails the process, so the app counts errors in its own debug-utils messenger.

The slice 5 result: device choice accepts lavapipe, and the nightly's `Gpu` tests present under validation and sync validation with zero errors ([m1-slices-rendering-and-ui.md](../plans/m1-slices-rendering-and-ui.md), slice 5).
