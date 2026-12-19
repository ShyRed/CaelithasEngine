# Render graph

Status: built in M1 slice 7 for one graphics queue, with pooled targets, the final pass and GPU timings · Package: `CaelithasEngine.Rendering` (`CaelithasEngine.Rendering.Graph`, `CaelithasEngine.Rendering.Timings`)

How a Frame's GPU work is declared, compiled into a Render Plan and recorded. Split out of [rendering.md](rendering.md#render-graph). Cited sources: [render graph research](../research/render-graph.md), [GPU timing research](../research/gpu-timing.md). The final pass's colour maths: [hdr-output.md](hdr-output.md#the-final-pass).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Ownership | The graph owns the Frame: acquire, every pass, the final encode, present | ImGui (slice 8) and screenshots (slice 12) join by phase, not by the order Features start |
| Order | `RenderPhase` (Scene, PostProcess, Ui, Output, Capture, Present), then the order passes were added | A Feature cannot see another's passes; phases are the contract |
| Plan | `RenderGraph.Compile` is pure: order, culled passes, barriers, lifetimes | The hazard simulator tests it without a GPU |
| Rebuild | Only when `RenderGraph.Version` changes (a pass or target added or removed) | Compiling allocates; Frames must not |
| Culling | Backwards from imported images and `KeepAlive` passes | A pass nobody reads costs nothing |
| Barriers | Derived from declared uses, one `vkCmdPipelineBarrier2` per pass | No hand-written barriers to get wrong |
| Recording | `RenderPlan.Execute<TRecorder>` on a struct recorder, static `PassRecorder` callbacks with a state object | Zero allocations, no virtual calls |
| Targets | Pooled by format, size class and usage; swapchain-sized or fixed, 2D or 3D; VMA, dedicated; no aliasing yet | M1 has a few targets; aliasing waits for a budget that needs it |
| Queues | One graphics queue | Async compute waits for a pass that gains from it |
| Timings | One timestamp query pool per frame slot, read two Frames late through availability bits | Never waits on the GPU |

## Declaring

A Feature adds passes to `Renderer.Graph` with `AddPass(name, phase, record, state)` and declares each use with `Use(resource, access)`. Targets come from `CreateTarget(name, format, size)`, sized by the swapchain, or `CreateTarget(name, format, extent)`, a fixed size that is 3D when its depth is above 1 (slice 17: the Atmosphere's sky-view table and froxels). They start each Frame undefined. The first use in a Frame must be a write, or `Compile` throws and names the pass. `ColorWrite` and `TransferDestination` discard what was there; `StorageWrite` keeps it, since a shader may write only part of the image. `Import` brings in an image the graph does not own, with its layout and stage on entry and its layout on exit. There are two kinds:

- **Handed over each Frame** (`HandedOverEachFrame`, the swapchain image): a semaphore orders it after its last user, so each Frame starts from the declared entry state. The swapchain enters undefined at colour attachment output (the acquire semaphore's wait stage) and leaves in `PRESENT_SRC_KHR`.
- **Kept across Frames** (the default, such as a history buffer or an uploaded texture): it is treated like a target. Each Frame's first use waits on the previous Frame's last use. It must enter and leave in the same defined layout, or `Import` throws. Its entry stage covers the producer before the first Frame. `UseIfWritten` is an optional read: kept only when an earlier pass writes the resource, so the final pass reads the UI target only on Frames with a UI pass.

The renderer declares the Scene Target (`R16G16B16A16_SFLOAT`), the UI target (`R8G8B8A8_UNORM`, sRGB-encoded, premultiplied), the swapchain import and two passes: `scene clear` (Scene) and `output` (Output). `Renderer.AddUi` adds the `ui` pass at `RenderPhase.Ui`, which builds the UI while it records ([imgui-renderer.md](imgui-renderer.md)); slice 12 adds the screenshot pass at `RenderPhase.Capture` ([below](#screenshots)), so screenshots include the UI. `Renderer.AddAtmosphere` adds the `atmosphere` and `sky` passes around `views`, and `sky objects` after `sky`, blending onto the Scene Target and reading depth ([atmosphere-and-sky.md](atmosphere-and-sky.md#gpu-passes)).

Work that outlives a Frame and is rebuilt only on change, such as a body's Atmosphere tables, stays in images its pass owns, in `GENERAL`, with the pass's own barriers, as UI textures do. A graph target would start each Frame undefined.

## Barrier rules

The compiler walks the plan with each resource's state: its layout, its last write (stages and access) and the stages that read it since.

- A layout change, or the first use of a target in a Frame, is an image barrier. A discarding write transitions from `UNDEFINED`.
- A hazard in the same layout (write after write, write after read, read after write) folds into one global memory barrier per pass.
- Source stages are the last write's stages plus every read since; source access is the write's access only, since reads need no flush.
- A target's or kept import's first barrier waits on its last use in the previous Frame, because two Frames are in flight on one queue.
- After the last pass, export barriers move imports to their exit layout. A handed-over image's export has no destination stages, since the semaphore orders what follows. A kept import's export ends at the stages of its first use, so the next Frame's first barrier chains onto it.
- Visibility is tracked as (stages, access) pairs, never as two separate unions.

The [hazard simulator](../../tests/CaelithasEngine.Rendering.Tests/Graph/HazardSimulator.cs) is an independent model of execution chains, availability, visibility and layout transitions. It is stricter than Vulkan: it never widens stage masks, and an image barrier orders only its own image. Like the compiler, it carries kept imports across Frames, and it treats a transition from `UNDEFINED` as discarding content. Separately, a theory written from the spec's tables checks `ResourceAccesses`, which both the compiler and the simulator read. Shader uses cover the vertex, fragment and compute stages.

## The Frame

`Renderer.RenderFrame`, on the main thread:

1. Compile, if the graph changed: before acquiring, so a broken graph leaves no image acquired. The GPU goes idle and the timings take the new pass list.
2. Acquire. Skip the Frame if the window is minimised or the swapchain is out of date.
3. Prepare, if the plan or the swapchain generation changed: the GPU goes idle, the pool resolves targets at the swapchain's size, and the final pass picks its pipeline for the swapchain format. A resize recreates targets, not the plan.
4. Bind the swapchain image, reset the slot's query pool, execute the plan, submit and present.

## GPU timings

`Renderer.Timings` (`GpuTimings`) writes a timestamp at `ALL_COMMANDS` before each pass and after the last, so n passes take n + 1 queries. Each frame slot has its own pool, reset with `vkCmdResetQueryPool` at the start of the slot's command buffer, not the host `vkResetQueryPool` the [research](../research/gpu-timing.md) prefers. The host reset needs the `hostQueryReset` feature, which the device does not enable yet. The command reset needs no feature and runs in queue order after the results were read. It costs one command per Frame. A slot's results are read when it comes round again, after its fence: `64_BIT | WITH_AVAILABILITY`, masked to `timestampValidBits`, never `WAIT`. A Frame with any query unavailable is dropped and counted. A queue without timestamps reports `IsSupported = false` and zeros.

With `MeasureViewParts` set, twelve more queries per pool time the first View's steps inside the `views` pass (early draw, pyramid, late cull, late draw, foliage pyramid, cull and draw, GTAO, solid and foliage shading, finish), read by `LastViewPartMilliseconds(ViewPart)`; the forest's measurement needs them, as one pass holds most of a Frame (M3 slice 23).

`GpuTimings.Report()` gives mean, min and max per pass in milliseconds, and `ToJson()` names the GPU, the driver, the timestamp period and whether clocks were locked (null: not known yet). Scripted runs write it next to their screenshots.

## Screenshots

`Renderer.TakeScreenshot(path)` returns a `ScreenshotHandle` the caller polls, not a `Task` ([threading.md](threading.md)): it finishes when the PNG is written, or with the reason it could not be. The first request adds a pass named `screenshot` at `RenderPhase.Capture`, which uses the swapchain image as `TransferSource` and is kept alive; a Scripted Run with `--screenshot` adds it at `Build()`, so the plan and its timings stay the same for the whole run.

- **What is read:** the encoded output image after the final pass, so the screenshot shows the UI and the HDR encoding the display gets. The [research](../research/gpu-timing.md) suggested the final pass's input, but slice 7 moved the UI composite into the final pass, so its input has no UI. That image is the swapchain's, at the window's size, unless `RenderingOptions.OutputSize` (`--output-size`, N4c) gives the Frame an output target of its own size, in the swapchain's format (resolved like a size class, so an HDR toggle keeps the plan), which a `present` pass at `RenderPhase.Present` blits into the window, letterboxed. A swapchain without transfer-source usage cannot be read (the request fails, naming why); the output target always can.
- **Recordings:** `Renderer.Record(folder, frames)` copies every presented Frame the same way into a numbered PNG sequence, into slot buffers grown and a pool of arrays made when it starts, written by two encoder threads of its own, so its Frames allocate nothing and its PNGs never queue ahead of streaming ([research](../research/nature-engine-captures.md)).
- **Per slot:** each frame slot has a host-visible buffer, created at its first request and grown when needed. The pass records `vkCmdCopyImageToBuffer` and a copy-to-host barrier (a fence alone does not make device writes visible to the host). One request is served per Frame.
- **Never waits:** when the slot comes round again, after its fence, the renderer copies the bytes out and hands an immutable `Screenshot` to a Streaming worker (`AssetLibrary.QueueFileWork`), which encodes and writes the file and finishes the handle. Between requests the pass records only its barriers and allocates nothing. Dispose queues copies still in flight and fails requests no Frame served; the Asset library, disposed after the renderer, writes the queued files before it returns.

## Tests and measurements

- `RenderPlanProperties`: 2000 random graphs replayed over two Frames by the hazard simulator, with the swapchain, a kept texture import and up to four targets. Every plan that compiles has zero hazards, every read sees its writer (the second Frame's texture holds the first Frame's last write), and culled passes are not kept alive. Planted bugs it caught: a missing read in the source stages, a missing read-after-write barrier, a target that forgot the previous Frame, a kept import reset each Frame, and transitions from `UNDEFINED` that drop content.
- `RenderGraphTests`: one exact plan dump, with and without a UI pass, and `Execute` with a fake recorder that allocates nothing.
- `PresentTests` (Gpu): 61 Frames under synchronization validation, zero errors and zero allocations, every pass timed; a second start loads the stored pipeline cache, except on lavapipe ([shader-pipeline.md](shader-pipeline.md#open-questions)).
- `OutputPassTests` (Gpu): the final pass writes each output format as `OutputColor` computes it.
- `ScreenshotRunTests` (Gpu): a Scripted Run screenshots a clear colour, which decodes to the `OutputColor` value and matches the renderer's golden, and writes timing JSON with the screenshot pass in it.
- Measured numbers: [slice 7 result](../plans/m1-slices-rendering-and-ui.md#7-render-graph-and-gpu-timings).

## Open questions

- Pipeline state (formats, blend, depth) in the permutation table, so `Prewarm` can build pipelines before the first Frame. The final pass builds its own per format for now.
- Aliasing transient targets, once a target budget needs it.
- Async compute and transfer queues, with queue ownership transfers.
- Secondary command buffers for big passes on the `Frame` scheduler.
- How to detect locked clocks for `clocksLocked`.
- A plan change waits for the GPU to go idle. That is fine at start and for settings, but too slow if the Editor toggles passes every Frame.
