# M1 slices: rendering and UI

Status: slices 6 and 13 done; 5 next · Slices 5 to 14 of the [M1 plan](m1-first-light.md); slices 1a to 4 are in [m1-slices.md](m1-slices.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 5. Device and swapchain

- Device choice per [rendering.md](../design/rendering.md#vulkan-baseline-and-device): a pure function over the capabilities rejects a device, naming the gap. VMA within the memory budget.
- A swapchain per window, recreated on resize, out-of-date and HDR toggle. FIFO, 2 frames in flight, render-finished semaphores per swapchain image, present fences where `swapchain_maintenance1` exists. HDR modes from slice 1b.
- The first `Gpu` tests present to an Xvfb window on lavapipe under validation. The nightly job installs the validation layers and stops accepting exit code 8.
- Answers: do BRUTAL's bindings cover Vulkan 1.4, `EXT_mesh_shader`, `EXT_hdr_metadata` and `swapchain_maintenance1`?
- Measured: acquire and present allocate nothing per Frame; time to first present.
- Research first: the spec's rule for the acquire semaphore after a failed acquire; what the nightly's lavapipe supports (sync2, dynamic rendering, sync validation).
- **Result:** built in `Rendering` ([device-and-swapchain.md](../design/device-and-swapchain.md), split out of rendering.md): `DeviceChoice` with `DeviceInfo` and `GpuMemoryBudget`; `GpuDevice` with VMA; `Swapchain` and the pure `SurfaceFormats` ranking with `HdrMode`; `UseRendering()` with `Renderer`, which clears and presents the main window each Frame until slice 7. Slice 4's question is answered: `UseRendering()` opens the main window through the Platform, which gained `IPlatform.VulkanInstanceExtensions` and `IWindow.CreateVulkanSurface` and stays free of Vulkan types. BRUTAL's bindings cover Vulkan 1.4, `EXT_mesh_shader`, `EXT_hdr_metadata` and `swapchain_maintenance1` (KHR entry points; the EXT shares their structures). Their acquire and present wrappers throw on out-of-date, so the swapchain calls the raw function pointers. Research, added to [render-graph.md](../research/render-graph.md) section 6 and [hdr-output.md](../research/hdr-output.md) section 8: a failed acquire leaves its semaphore unaffected and reusable; a failed present still waits and still signals its present fence. The nightly's lavapipe (Mesa 26.2.4, Vulkan 1.4) has every required feature, and Ubuntu's validation layer 1.4.341 has synchronization validation. The nightly installs the layer and runs every project's `Gpu` tests, and fails when its TRX files count none instead of accepting exit code 8.
- **Measured:** `Client.RunFrame()` with SDL polling, acquire, record, submit and present allocates nothing over 50 Frames, on the RTX 5090 and on lavapipe. Validation with synchronization validation reports zero errors on both. Planting a missing barrier stage gave 10 errors and failed the test. Time to first present, from `UseRendering()` start through window, instance, device and swapchain creation to the first present returning: 228 to 241 ms on the RTX 5090 (Windows, Debug, three runs), 253 ms with validation, and 150 ms on lavapipe in the nightly (Release, with validation, [run 48903405789](https://github.com/ShyRed/CaelithasEngine/actions/runs/48903405789)). Both chose `B8G8R8A8_UNORM` in sRGB non-linear (no HDR display on either) with present fences; NVIDIA gave 3 images, lavapipe 4. Six new test methods: 4 small ones (14 format rows, 8 device rows, 6 budget rows) and 2 `Gpu` tests. That is more than five because the slice adds three public modules: device choice, format choice and the swapchain.

### 6. Shader cache

- Slang compiled at run time. One global session per worker, created and released there in Slang's fixed order: BRUTAL's binding never releases on its own. SPIR-V and reflection stored in the Asset Cache under a key of compiler version, target, entry points, defines and every include's hash.
- The pipeline-cache blob wrapped in our header (adding pointer size and driver version) and validated as pure byte logic. Monolithic pipelines in M1. The permutation table recorded and replayed.
- Tests: a double compile checks that SPIR-V is byte-stable.
- Measured: cold and warm start of a shader set in the Bench.
- Research first: whether the pinned Slang fixes issues 6344 and 6480 (release order); a global session's memory, to cap workers.
- **Result:** built in `Rendering` ([shader-pipeline.md](../design/shader-pipeline.md), split out of rendering.md): `ShaderCompiler` with `ShaderRequest`, `CompiledShader` and `ShaderLayout`; `PipelineCacheBlob` and `GpuIdentity`; a new `CaelithasEngine.Rendering.Tests` project. Research in [shader-cache.md](../research/shader-cache.md). Slang 2026.7 does not fix the release order: 6344 was closed by a docs change and 6480 is open, so every Slang object is released explicitly, the global session last, on its worker thread. A global session costs 140 to 220 ms and about 150 MiB, so workers are capped at a quarter of the cores (1 to 4) and release their sessions when a batch ends. Our `ISlangFileSystem` records every file Slang read or looked for in vain, so the key covers imports, includes and shadowing files without parsing them. The key's Slang version is the pinned native package version, baked in at build, so a warm start loads no Slang. Engine-shipped shaders, the pipeline state in the permutation table and `vkCreatePipelineCache` wait for slice 7.
- **Measured:** the same request on two workers gives byte-identical SPIR-V (PR CI, Linux), and three processes on Windows gave one hash. Editing an include, an import or the module recompiles, and so does adding a `.slang-module` that shadows an import; `\r\n` line endings don't. A source that throws fails only its shader. A warm start reads every shader with no global session. A blob header against golden bytes computed apart in Python, and thirteen kinds of damage or foreign GPU each rejected. Bench on Windows, 16 cores, eight permutations of five modules: `Shaders.ColdStart` about 0.72 s on four workers, `Shaders.WarmStart` about 1.6 ms (two cache reads per permutation), so SHA-256 stays the Asset Cache's hash. Nine new test methods (theory rows aside), more than five because the slice adds two public modules: six behaviours of the compiler, three of the blob.

### 7. Render graph and GPU timings

- A pure plan (order, culled passes, barriers, lifetimes) compiled from declared reads and writes, and an executor that walks it each Frame with static pass callbacks. One graphics queue, pooled targets, the swapchain image imported. Rebuilt only on feature, View count or size class changes.
- The FP16 scene target and the final pass that encodes to sRGB, scRGB or HDR10, with AgX as the default tonemapper unless its HDR fit fails.
- One timestamp query pool per frame slot, read two frames later through availability bits, never waiting. Timing JSON names the GPU, driver and timestamp period.
- Tests: a hazard simulator replays random plans as a property test, the CPU twin of sync validation. A fake recorder pins zero allocations. CPU-computed PQ and scRGB references check the encode.
- Measured: allocation test of recording; pass timings on the local GPU.
- Research first: whether UI composites into the FP16 target before encoding or after it at paper white; AgX parameters for peaks of 400 to 4000 nits.
- **Result:** built in `Rendering` ([render-graph.md](../design/render-graph.md), split out of rendering.md; the final pass in [hdr-output.md](../design/hdr-output.md#the-final-pass)): `RenderGraph`, `RenderPlan`, `GpuTimings` and `OutputColor`; internally pooled targets, a Vulkan recorder, the final pass and the device's `PipelineCache`. The graph owns the Frame, so ImGui and screenshots join by Render Phase, not by the order Features start. Targets start each Frame undefined, and their first barrier waits on the previous Frame's last use. `UseIfWritten` lets the final pass read the UI target only when a pass draws UI. Research in [hdr-ui-and-agx.md](../research/hdr-ui-and-agx.md): the UI composites in the final pass, after the tonemap at paper white and before one encode (the D3D12HDR shape). AgX is Godot 4's structure with Allen Pestaluky's MIT curve, headroom = peak / paper white. One curve fits 400 to 4000 nits, so AgX stays the default. `UseRendering()` now needs `UseAssets()`: the output shader ships embedded and compiles through the shader cache. Slice 6's `VkPipelineCache` is created from the stored blob and stored again at a clean exit. Pipeline state in the permutation table is still open.
- **Measured:** `Client.RunFrame()` through the graph (acquire, scene clear, final pass, present) allocates nothing over 50 Frames on the RTX 5090, with zero synchronization-validation errors, and the fake recorder pins `Execute` at zero bytes. GPU timings on the RTX 5090 (driver 617.14, timestamp period 1 ns, 640 × 360, Debug): scene clear 1.6 µs, final pass 3.5 µs (3.2 to 6.5 µs), 5.2 µs per Frame, 59 of 61 Frames measured and none dropped (the last two are still in flight). The hazard simulator replays 2000 random graphs over two Frames with zero hazards; it caught three planted compiler bugs. The final pass matches `OutputColor` within 1.5 steps in `B8G8R8A8_UNORM`, `B8G8R8A8_SRGB`, `A2B10G10R10_UNORM` (PQ) and FP16 scRGB, for AgX and clip, with and without UI; a planted shader constant failed it. A second start loads the pipeline cache the first stored. Lavapipe cannot: Mesa 26.2.4 reports 20 bytes for its 32-byte header, so nothing is stored. Eight new test methods, more than five because the slice adds three modules: the graph (property, plan dump, compile error, zero-allocation execute), the encode (CPU references, AgX property, GPU match) and the pipeline cache (warm second start).

### 8. ImGui renderer

- Per [ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md) and ImGui 1.92's texture protocol: dynamic rendering, persistent mapped buffers per frame in flight, texture ids as bindless indices, uploads without idling the queue. The vertex shader converts sRGB to linear and applies paper white (1.0 in SDR). The ImGui platform backend adapts `Platform` and Actions.
- Tests run ImGui headless in our own harness, not ImGui's Test Engine (native C++, paid above a turnover), and record draw data on a fake recorder.
- Measured: zero bytes per UI Frame; GPU and CPU cost of the ImGui demo window on the local GPU.
- Research first: whether blending in linear thins text; how 1.92's dynamic atlas behaves at first use of a size.

### 9. UI kit and Skins

- `Ui` controls (`Button`, `Toggle`, `Slider`, `Dropdown`, `List`, `Dialog`, `Tooltip`, `Tabs`) that draw only from the Skin and register focus twins. The usability rules except 6, as revised by [ui-accessibility.md](../research/ui-accessibility.md): an input mode that hides the cursor on pad input, focus restored on back, Cancel-focused dialogs for destructive actions. Light and Dark Skins, UI scale, fonts pre-warmed at Skin load.
- Tests drive headless ImGui with fake input: a focus graph proves every control reachable by pad, keyboard and mouse.
- Answers: the body font and rasterizer. FreeType is not in our packages, and assets.md's allowed licences exclude OFL, which most UI fonts use. Also 7:1 or 4.5:1 contrast for Light and Dark.
- Measured: contrast and text size for both Skins; zero bytes per menu Frame.
- Research first: whether BRUTAL's FreeType adapter loads under NativeAOT; spatial navigation rules in ImGui's nav and where game menus override them.

### 10. Glyphs

- Shapes for Xbox, PlayStation, Switch, generic pad and keyboard and mouse, drawn with ImGui draw lists, never console logos. Family from SDL3's gamepad type, plus the override setting. Keycaps named by keyboard layout. Confirm and Back labels follow the family and the swap setting.
- The `"{Interact} Open"` formatter, cached per string, family and language, and `Ui.Prompt`.
- Measured: a cached prompt allocates nothing; a screenshot per family.
- Research first: what trademark rules allow for console-style face-button symbols; SDL3's labels for Switch and PlayStation face buttons.

### 11. Splash and credits

- The BRUTAL logo before gameplay, scaled but unaltered and legible, with its Provenance recorded. The licence sets no duration; research suggests every launch, skippable after a 1.5 s hold. The opt-out names the written permission it holds ([ADR 0001](../adr/0001-build-on-brutal.md)).
- `Credits` from the packages' notices and the Provenance manifest, whose test fails on a missing entry or a disallowed licence. `NOTICE.txt` and licence texts copied into publish output.
- Measured: the publish output contains every notice (a test on a published sample).
- Research first: the logo files and size rules on BRUTAL's branding page; how shipped games lay out third-party notices.

### 12. Screenshots and Scripted Runs

- A step runner per [editor-and-tools.md](../design/editor-and-tools.md#scripted-runs): `--screenshot`, `--gpu-timing`, `--quit`, `--timeout`, and input steps through the scripted input source. Exit codes 0, 1, 2 and 3.
- Screenshots read the final pass's input into a lazy per-slot buffer and encode on a worker: 8-bit PNG in SDR, 16-bit PQ PNG with a cICP chunk in HDR. Goldens per renderer; CI compares lavapipe with lavapipe.
- Tests: exit codes and step order with a fake renderer; a `Gpu` test screenshots a known clear colour.
- Answers: where steps live, so a Dedicated Server gets `--quit` and `--timeout` too.
- Research first: Mesa's own screenshot tolerance rules; a permissive PNG encoder against our own on `ZLibStream`.

### 13. UI analyzers

- `CE0005` flags non-literal format strings to BRUTAL's printf-style ImGui calls. A new rule flags raw `ImGui.*` calls in screens. Each gets a page in `docs/analyzers/` and analyzer tests on source strings.
- Answers: what counts as a screen for the raw-call rule.
- Research first: how analyzers find call sites through `using static` and aliases without false positives.
- **Result:** `CE0005` and `CE0008` are built in `CaelithasEngine.Generators`, with pages in `docs/analyzers/` and research in [roslyn-analyzers.md](../research/roslyn-analyzers.md). Both match bound symbols resolved once per compilation, so `using static`, aliases and `ImGui.Internal` match and a user type named `ImGui` does not. BRUTAL.ImGui 2026.10 formats the text of twelve wrappers plus `Internal.TextFormatted`; `ImGui.Text` is unformatted and allowed. `CE0005` also flags literals with a lone `%` when the call passes no format arguments. The answer: a Screen is a type that implements `IScreen` (new in `CaelithasEngine.UI`, no members yet; slice 9 adds the drawing member), directly, through a base type, or by being nested in one. An interface fails closed where an attribute fails open. `UI` now runs the analyzers on its own code. Core's package used to put them in `analyzers/dotnet/cs`, which NuGet does not pass on, so a game that got Core through `UI` or `CaelithasEngine` had no rules at all. They now ship through Core's `buildTransitive` targets. With packed packages, a direct and a transitive consumer each got `CE0002` once. Two theory tests (31 rows) on source strings, compiled headless against a stub `IScreen`; mutating either analyzer turns them red.

### 14. Main menu sample

- `CaelithasKingdoms.Game` on `UseGameDefaults()`: splash, then a main menu with Play focused (a placeholder until M2), Settings (Skin, HDR mode with a calibration screen for paper white and peak, UI scale, confirm swap, reduced motion, rebinding with Glyphs), Credits and Quit.
- The exit criterion's Scripted Runs in the nightly `gpu-tests` job, the Game in `aot-publish`, and the HDR checklist.
- Answers ([testing-and-ci.md](../design/testing-and-ci.md#open-questions)): how long a lavapipe Scripted Run of the sample takes.
- Research first: how shipped games lay out HDR calibration screens, and Microsoft's HDR calibration guidance.
