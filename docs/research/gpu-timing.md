# GPU timing, screenshots and image comparison research (CaelithasEngine)

Date: 2026-12-11. Legend: [V] = fetched and checked this session; [M] = from memory, re-verify.

## 1. Timestamp queries

### Findings
- A timestamp query latches the timer once earlier commands have finished the named stage, then writes it to the pool. Timestamps are valid on a queue family only if `timestampValidBits` is non-zero. Ticks become nanoseconds by multiplying with `timestampPeriod`. [V] https://docs.vulkan.org/spec/latest/chapters/queries.html (via search summary)
- Check `timestampPeriod > 0`. Use `VK_QUERY_RESULT_64_BIT`: 32-bit results can wrap in under a second at a 1 ns period. Mask results to `timestampValidBits` before subtracting if the count is below 64. Timestamps from different queues are not comparable. [V] https://docs.vulkan.org/samples/latest/samples/api/timestamp_queries/README.html
- Khronos's sample resets the pool at the start of the command buffer, writes only top-of-pipe and bottom-of-pipe, and warns that other stages often give misleading values because some implementations cannot latch at every stage. [V] same page.
- The sample uses `VK_QUERY_RESULT_WAIT_BIT` for simplicity and says it can stall real applications. For per-frame use it advises `WITH_AVAILABILITY_BIT`, polling, and writing a new timestamp only once the old result is available. [V] same page.
- Vulkan 1.3 floor gives us `vkCmdWriteTimestamp2` (synchronization2) with `VkPipelineStageFlags2`, and core `vkResetQueryPool` (host query reset, promoted in 1.2, feature `hostQueryReset`). [M] https://registry.khronos.org/vulkan/specs/latest/
- Calibrated timestamps: `VK_KHR_calibrated_timestamps` lets us sample two time domains almost at once (device plus host clock). Host domains are `CLOCK_MONOTONIC(_RAW)` on Linux and `QUERY_PERFORMANCE_COUNTER` on Windows. The call returns a `maxDeviation`. Query domains with `vkGetPhysicalDeviceCalibrateableTimeDomainsKHR`. [V] https://docs.vulkan.org/refpages/latest/refpages/source/VK_KHR_calibrated_timestamps.html (lists the commands; domain detail [M])
- Tracy uses it for GPU zones: `TracyVkContextCalibrated`, or `TracyVkContextHostCalibrated` when the device domain plus a host domain are offered. The plain constructor falls back to a slower calibration with submit-and-wait. [V] https://github.com/wolfpld/tracy (manual section on GPU profiling, via search)

### Recommendation
- One `VkQueryPool` per frame slot, `2 * maxScopes` queries, reset on the host with `vkResetQueryPool` when the slot's fence has signalled, before its commands are recorded. No `WAIT_BIT`.
- Read slot N's results when slot N is reused (two frames old), with `WITH_AVAILABILITY_BIT | 64_BIT`. If a query is unavailable, drop that frame's sample and count the drop. Never block.
- Graph scope = begin timestamp at `ALL_COMMANDS` before the pass's barriers, end timestamp at `ALL_COMMANDS` after, so a span includes its own barriers. Stay with top/bottom semantics (`ALL_COMMANDS` is the cheapest honest stage with sync2).

### Gotchas
- Presentation-engine waits are not in a pass span. Report frame GPU time as first begin to last end, not as the sum of passes.

## 2. Accuracy and presentation

### Findings
- Tile-based GPUs split vertex/tiling work and fragment work and schedule them independently. Arm's Vulkanised 2023 talk says per-draw timestamps inside a pass are misleading; put timestamps at pass boundaries. [V] https://vulkan.org/user/pages/09.events/vulkanised-2023/vulkanised_2023_getting_started_on_mobile_and_best_practices_for_arm_gpus.pdf (via search summary)
- Barriers decide whether passes overlap, so a span can include waiting or overlapped work. Arm's guide lists good barrier stage choices to allow overlap. [V] https://support.arm.com/documentation/101897 (via search summary)
- NVIDIA: timestamps are stable within a run but can differ between runs because boost clocks follow temperature and power. `SetStablePowerState` (D3D12) locks to base clock but not memory clock. For Vulkan and comparisons lock clocks with `nvidia-smi --lock-gpu-clocks` and `--lock-memory-clocks`; Nsight Graphics GPU Trace locks to base by default. [V] https://developer.nvidia.com/blog/advanced-api-performance-setstablepowerstate and https://docs.nvidia.com/nsight-graphics/UserGuide/gpu-trace-overview.html (via search) (Not used here: since 2026-12-17 no session changes a GPU's clocks, power limits or driver settings, a maintainer's rule recorded in [nature-foundation.md](../plans/nature-foundation.md).)
- AMD: stable clocks via Radeon GPU Profiler/driver "profiling" power state. [M] https://gpuopen.com/rgp/ (not checked)
- Tracy is BSD 3-clause. [V] https://raw.githubusercontent.com/wolfpld/tracy/master/LICENSE. Unreal `stat gpu` shows a per-pass tree from always-on timestamp scopes (RDG events). [M] https://dev.epicgames.com/documentation/en-us/unreal-engine/

### Recommendation
- Own overlay and JSON in M1: a small ring and an ImGui table. No third-party profiler dependency in M1. Tracy (BSD-3, commercial-safe) is the candidate for a later "export zones to Tracy" option behind a build flag, since our scope ids already map to GPU zones.
- Always-on cost is two queries per pass, around a few hundred microseconds of GPU-timeline cost at most for dozens of passes [M]. Measure it in the Bench tool (`tools/CaelithasEngine.Bench`) with scopes on and off; budget: under 0.1 ms per frame.
- Document that numbers are only comparable on the same machine, same clocks, same driver. The scripted-run JSON records GPU name, driver version, `timestampPeriod` and whether clocks were locked (unknown by default).

## 3. Lavapipe

### Findings
- Lavapipe has supported `VK_EXT_calibrated_timestamps` since Mesa 21.1 and lists it as done in Mesa's feature matrix. [V] https://docs.mesa3d.org/relnotes/21.1.0.html (via search). KHR name on lavapipe: not confirmed.
- The exact `timestampPeriod` and `timestampValidBits` it reports were not confirmed (Mesa source fetch was blocked). I recall `timestampValidBits` 64 and a period of about 1 ns, with values taken from the CPU clock. [M] https://gitlab.freedesktop.org/mesa/mesa/-/blob/main/src/gallium/frontends/lavapipe/lvp_device.c

### Recommendation
- The nightly `Gpu` test asserts plumbing only: every scope returned an available result, ticks are monotonic (`end >= begin`), the JSON has all pass names in graph order, and `timestampPeriod > 0`. It never asserts durations, ratios or budgets.

## 4. Screenshot readback and encoding

### Findings
- Readback is `vkCmdCopyImageToBuffer` into a `HOST_VISIBLE | HOST_CACHED` buffer, then a host read after the frame's fence or timeline value completes. Copying the swapchain image needs `TRANSFER_SRC` usage on it, which not every surface offers. [M] https://registry.khronos.org/vulkan/specs/latest/ (surface capabilities `supportedUsageFlags`)
- Formats we will meet: `B8G8R8A8_SRGB/UNORM` (SDR), `A2B10G10R10_UNORM` (HDR10, PQ), `R16G16B16A16_SFLOAT` (scRGB). [M]
- PNG Third Edition (W3C Recommendation, 24 June 2025) adds the `cICP` chunk. PQ is signalled with code points 9, 16, 0, 1. It also adds `mDCV` and `cLLI` chunks. `cICP` must precede `PLTE` and `IDAT`. [V] https://www.w3.org/TR/png-3/ and https://www.w3.org/news/2025/portable-network-graphics-png-specification-third-edition-is-now-a-w3c-recommendation
- Encoders: .NET's BCL `ZLibStream` (MIT) is enough for a small own PNG writer (signature, `IHDR`, `cICP`, `IDAT`, `IEND`, CRC32 from `System.IO.Hashing` or a table). It is trim and AOT safe, no reflection. Alternatives: stb_image_write (public domain/MIT) and tinyexr (BSD-3, used by NVIDIA FLIP) for EXR. [M] https://github.com/nothings/stb, https://github.com/syoyo/tinyexr

### Recommendation
- (Superseded in slice 12: the final pass now composites the UI, so screenshots read the swapchain image; see [render-graph.md](../design/render-graph.md#screenshots).) Read back from the render target feeding the final scale pass (before the swapchain), not from the swapchain. That is resolution-independent of the window and survives surfaces without `TRANSFER_SRC`. The design says "screenshots come from the renderer's own frames", which fits.
- One readback buffer per frame slot, created lazily on the first request and kept. A screenshot request arms the slot; the encode runs on a worker thread from an immutable copy (owner-thread rule), then the buffer is free. The frame never waits.
- M1 formats: SDR as 8-bit sRGB RGBA PNG (swizzle BGRA on copy-out). HDR as 16-bit PNG, PQ-encoded, with `cICP` 9/16/0/1 (convert scRGB to BT.2020 PQ on the worker thread in integer or float maths). Defer EXR.

### Gotchas
- `HOST_COHERENT` is not guaranteed on cached memory: call `vkInvalidateMappedMemoryRanges` before reading.

## 5. Comparing screenshots across GPUs

### Findings
- Mesa's older trace CI compared exact checksums per device. I found no tolerance there, and in 2026 lavapipe and llvmpipe jobs moved to a new snapshot-comparison tool whose rules were not checked. [V] https://docs.mesa3d.org/relnotes/26.2.0.html and https://docs.mesa3d.org/ci/local-traces.html (via search)
- Skia Gold (used by Chromium and Flutter) defaults to exact matching and offers `fuzzy` (max different pixels plus a per-pixel delta limit) and `sobel` (ignore edge pixels). Flutter uses 20 pixels, calling the value arbitrary. [V] https://pkg.go.dev/go.skia.org/infra/gold-client/go/imgmatching and https://chromium.googlesource.com/chromium/src.git/+/4eef337a54cd51af5d2d12a1dd32f5581ef265d4/docs/gpu/gpu_pixel_testing_with_gold.md
- NVIDIA FLIP (BSD-3) gives a perceptual error map and mean error; HDR-FLIP exists. The repo gives no thresholds. [V] https://github.com/NVlabs/flip
- Rasterisation differs in rounding, derivatives, MSAA patterns, texture filtering and `fma` use between GPUs. UI drawing (our own ImGui renderer, text via Glyph atlas) is mostly integer-aligned quads, so outputs are close but not identical. [M]

### Recommendation
- No cross-vendor threshold in CI. Goldens are keyed per renderer: `lavapipe` goldens are pinned to a Mesa version in the nightly image. Real-GPU runs happen on the local machine and produce screenshots for human or advisory review.
- Comparison for the pinned lavapipe set: fuzzy, own implementation, about 30 lines: fail if more than 0.1% of pixels differ by more than 2/255 in any channel, or any pixel differs by more than 16/255 (proposed, tune against first nightly noise). Write a diff PNG as a CI artefact on failure.
- Advisory cross-GPU check (local, not CI): FLIP mean error, with a first guess of 0.02 to flag review [M, untested]. Calibrate by running lavapipe against the Windows GPU on the same Scripted Run and recording the numbers in the slice note.

### Gotchas
- HDR cannot run on lavapipe/Xvfb. HDR output is a local check only.

## Consequences for M1

- `docs/plans/m1-first-light.md` step 12: answer the open threshold question with the per-renderer goldens plus fuzzy rule above; add FLIP as local advisory only. Add "readback from the final-pass input, lazy per-slot buffer, encode on a worker, 8-bit sRGB PNG; HDR as 16-bit PQ PNG with cICP".
- Same plan, GPU timing item (around line 94): add per-slot query pool, host reset, availability-bit read two frames later, drop-and-count when unavailable, no calibrated timestamps required.
- `docs/design/rendering.md` (Swapchains/Render graph): note scope stages (`ALL_COMMANDS` begin/end around barriers) and that screenshots read the pre-swapchain target.
- `docs/design/editor-and-tools.md`: resolve the open question; JSON schema gains GPU name, driver, `timestampPeriod`, clock-lock flag, dropped-sample count. Possibly an ADR if per-renderer goldens are adopted as policy; also update `docs/design/testing-and-ci.md`.
- Open for the slice session: lavapipe's real limits (run `vulkaninfo`); whether `VK_KHR_calibrated_timestamps` is worth enabling in M1; measured scope overhead; the actual fuzzy numbers after the first nightlies; own PNG writer versus a vetted library; EXR timing; Mesa's new snapshot tool's tolerance rules.
