# M1 plan: First light

Status: planned, no slice started · The slice plan for milestone M1 of the [roadmap](../design/roadmap.md). Each slice is one pull request with tests passing, docs updated, and a note of what was measured.

## Goal and exit criterion

M1 opens a window and draws the engine's UI in it, in SDR and HDR, driven by Actions and checked by Scripted Runs. No 3D content yet.

**Exit criterion:** `CaelithasKingdoms.Game` shows the BRUTAL splash, then a main menu that is fully usable with gamepad, mouse and keyboard, in SDR and HDR. Measured as:

- Scripted Runs reach every menu item and setting with pad only, keyboard only and mouse only (injected input), screenshot each Skin, and exit with code 0.
- The nightly `gpu-tests` job runs them on lavapipe under Xvfb (SDR) with zero validation errors, and `aot-publish` publishes the Game as NativeAOT on both OSes with zero warnings.
- A steady-state menu Frame allocates zero bytes (allocation test). On the local GPU the UI stays within 0.2 ms GPU and 0.5 ms CPU.
- A person checks HDR on an HDR display: UI at paper white, no clipping, clean SDR fallback. Windows always, Linux if slice 1b found a setup. The slice note says what was checked.

## What CI can and cannot check

PR CI has no GPU or display, so it runs only small tests with fakes at the GPU, window and input edges ([testing-and-ci.md](../design/testing-and-ci.md)). Tests marked `Gpu`, which create a real window or Vulkan device, run nightly on lavapipe (software Vulkan) under Xvfb: device creation, swapchains, sync validation, screenshots, Scripted Runs. CI never sees HDR output, a real gamepad, real GPU timings or driver quirks. Those are checked on the local Windows GPU machine and recorded in the slice note.

## Slices

| # | Slice | Delivers | Depends on |
| --- | --- | --- | --- |
| 1a | Spike: SDL3 | GLFW or SDL3; ADR 0014 accepted or superseded | — |
| 1b | Spike: HDR swapchain | HDR swapchains and SDR white level on both OSes, in rendering.md | — |
| 2 | Actions | Actions, Action Maps, Bindings, context stack, rebinding rules | — |
| 3 | Asset Cache | `AssetName`, `Handle<T>`, loose files, the Asset Cache | — |
| 4 | Platform and the Frame | `IPlatform`, its adapter and fake, the Frame loop | 1a, 2 |
| 5 | Device and swapchain | Vulkan device, swapchain per window, HDR modes | 1b, 4 |
| 6 | Shader cache | Slang at run time, SPIR-V and pipeline caches | 3 |
| 7 | Render graph and GPU timings | Barriers from declarations, output encoding, pass timings | 5, 6 |
| 8 | ImGui renderer | Our ImGui renderer at paper white | 7 |
| 9 | UI kit and Skins | Controls with focus twins, Light and Dark Skins | 2, 8 |
| 10 | Glyphs | Glyph shapes, family detection, `Ui.Prompt` | 9 |
| 11 | Splash and credits | BRUTAL splash, `Credits`, Provenance, notice files | 9 |
| 12 | Screenshots and Scripted Runs | Steps, exit codes, screenshots, timing JSON | 7 |
| 13 | UI analyzers | `CE0005` and a raw-ImGui rule | — |
| 14 | Main menu sample | The Game meets the exit criterion | 10, 11, 12, 13 |

Slices 1a, 1b, 2, 3 and 13 touch no shared code and start together. Slice 6 runs beside 4 and 5, slice 12 beside 8 and 9, and slices 10 and 11 beside each other. Parallel slices that both add a test project to `CaelithasEngine.slnx` merge one at a time. The spikes' Windows runs share one GPU machine and take turns.

### 1a. Spike: SDL3

- `spikes/m1-sdl3/`: an SDL3 window, Vulkan surface and our own ImGui platform backend for SDL3 (BRUTAL ships one only for GLFW), beside the same app on GLFW.
- Windows runs locally. Linux runs in a temporary workflow on the spike branch with lavapipe and Xvfb: start-up, one frame and NativeAOT, with SDL's virtual joysticks for pad types. No real pads or HDR there.
- Answers ([ui-and-input.md](../design/ui-and-input.md#open-questions)): does SDL3 become the default? Measure pad type accuracy on the pads at hand, HDR and SDR white queries, the backend's size and missing features (cursors, clipboard, IME, gamepad navigation) and zero AOT warnings.

### 1b. Spike: HDR swapchain

- `spikes/m1-hdr/`: raw Vulkan on BRUTAL's bindings. Lists surface formats and colour spaces, presents a PQ test pattern at known nits in HDR10 and scRGB, and falls back to SDR.
- Windows runs locally; HDR10 appears only with Windows HDR on, so the session asks the user whether an HDR display is attached. Linux: a temporary workflow proves the SDR fallback on Xvfb and tries a headless Wayland compositor with colour management. Real Linux HDR needs a machine with an HDR display and a colour-managed compositor; without one the answer is "unverified, SDR fallback".
- Answers: is the SDR white level (paper white) available through GLFW, or only through SDL3 or DXGI?

### 2. Actions

- In `Core`, headless: Action kinds, Action Maps, Bindings per device family, the context stack (`Push`, `Pop`), the axis chain (dead zone, curve, scale, invert) with the default dead zones, held inputs cleared on focus loss.
- Device input arrives as plain structs defined here; slice 4 produces them. One Local Player owns all devices.
- Rebinding rules without UI: listen for the next input, reserved keys, conflicts, differences saved as Settings.
- Measured: sampling Actions allocates nothing per Frame; a property test of the axis chain.

### 3. Asset Cache

- `AssetName`, `Handle<T>` with fallback until ready, the loose-file source. Packs, import and streaming wait for M2.
- The cache per [assets.md](../design/assets.md#asset-cache): keys, header validation, temp file plus rename, a per-GPU section, LRU budget, `--no-cache` and `--rebuild-cache`, and it never fails a start.
- Answers: how engine-shipped Assets (default font, BRUTAL logo) reach a game: embedded resources or files copied by `buildTransitive` targets.
- Measured: golden keys; corrupt, foreign and concurrent writes rebuild; a cache hit in the Bench.

### 4. Platform and the Frame

- `IPlatform` with the adapter slice 1a chose: windows, displays (size, refresh, scale, HDR state), keyboard, mouse and gamepads into slice 2's structs. Microphones, clipboard and file dialogs wait.
- A headless fake platform ships in the package. One contract suite runs against it (PR CI) and the real adapter (`Gpu`, nightly).
- The main-thread Frame loop, `FrameContext` and `ProcessRoles.Client`. Answers: does the loop live in `Core`, so `TestHost` can step Frames, or in `Platform`? Recorded in [app-host.md](../design/app-host.md).
- Measured: polling and translating device input allocates nothing per Frame.

### 5. Device and swapchain

- Device choice per [rendering.md](../design/rendering.md#vulkan-baseline-and-device): a missing required feature rejects the device, naming the gap. A pure function over the capabilities decides, so tests need no GPU. VMA within the memory budget.
- A swapchain per window, recreated on resize, out-of-date and HDR toggle. FIFO, 2 frames in flight, HDR modes from slice 1b, paper white and peak nits as Settings.
- The first `Gpu` tests present to an Xvfb window on lavapipe under validation. The nightly job installs the validation layers and stops accepting exit code 8.
- Answers: do BRUTAL's bindings cover Vulkan 1.4 and `EXT_mesh_shader`?
- Measured: acquire and present allocate nothing per Frame; time to first present.

### 6. Shader cache

- Slang compiled at run time, SPIR-V stored in the Asset Cache by content hash, parallel compile with order-stable results, the permutation table pre-warm.
- The pipeline-cache blob wrapped in our header and validated before a driver sees it, as pure byte logic. Creating the `VkPipelineCache` lands with slice 7.
- Answers: does BRUTAL's Slang binding release a global session explicitly?
- Measured: cold and warm start of a shader set in the Bench.

### 7. Render graph and GPU timings

- Passes declare reads, writes and queues. The graph orders them, derives barriers and layouts, culls unused passes, and sizes targets by class. Rebuilt rarely, recorded with zero allocations.
- The FP16 scene target and the final pass that encodes to sRGB, HDR10 or scRGB. Answers: PBR Neutral or AgX as the default tonemapper.
- A GPU timestamp scope per pass, read back per frame slot.
- Tests: graph order and barriers on CPU fakes, recording through a fake command recorder.
- Measured: allocation test of recording a graph; pass timings on the local GPU.

### 8. ImGui renderer

- Per [ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md): dynamic rendering, persistent mapped buffers per frame in flight, scissor per command, linear colours, UI at paper white (1.0 in SDR). The ImGui platform backend from slice 1a feeds input.
- Tests run ImGui headless and record draw data on a fake recorder.
- Measured: zero bytes per UI Frame; GPU and CPU cost of the ImGui demo window on the local GPU.

### 9. UI kit and Skins

- `Ui` controls (`Button`, `Toggle`, `Slider`, `Dropdown`, `List`, `Dialog`, `Tooltip`, `Tabs`) that draw only from the Skin and register focus twins. Usability rules 1 to 5 and 7 to 10 from [ui-and-input.md](../design/ui-and-input.md#usability-rules). Light and Dark Skins, UI scale, font sizes baked at start.
- Tests drive headless ImGui with fake input: pad, keyboard and mouse reach every control, B goes back, hover never moves pad focus.
- Answers: which body font and rasterizer? FreeType is not in our packages, and assets.md's allowed licences exclude OFL, which most UI fonts use.
- Measured: contrast 7:1 and 3:1 for both Skins; zero bytes per menu Frame.

### 10. Glyphs

- Shape tables for Xbox, PlayStation, Switch, generic pad and keyboard and mouse, drawn with ImGui draw lists. Family from the adapter (SDL3 types or GLFW name heuristics) plus the override setting. Keycaps named by keyboard layout.
- The `"{Interact} Open"` formatter, cached per string, family and language, and `Ui.Prompt`.
- Measured: a cached prompt allocates nothing; a screenshot per family.

### 11. Splash and credits

- The BRUTAL logo before gameplay, scaled but unaltered, from BRUTAL's branding page with its Provenance recorded. The opt-out names the written permission it holds ([ADR 0001](../adr/0001-build-on-brutal.md)).
- `Credits` from the packages' notices and the Provenance manifest, whose test fails on a missing entry or a disallowed licence. `NOTICE.txt` and licence texts copied into publish output.
- Answers: may input skip the splash, and after how long?
- Measured: the publish output contains every notice (test on a published sample).

### 12. Screenshots and Scripted Runs

- A step runner per [editor-and-tools.md](../design/editor-and-tools.md#scripted-runs): `--screenshot`, `--gpu-timing`, `--quit`, `--timeout`, and input steps that inject pad, keyboard or mouse input through the platform seam. Exit codes 0, 1, 2 and 3.
- Screenshots read back from the renderer's own frame slots. Pass timings written as JSON.
- Tests: exit codes and step order with a fake renderer; a `Gpu` test screenshots a known clear colour.
- Answers: where steps live, so a Dedicated Server gets `--quit` and `--timeout` too, and which screenshot comparison threshold holds across GPUs.

### 13. UI analyzers

- `CE0005` flags non-literal format strings to BRUTAL's printf-style ImGui calls. A new rule flags raw `ImGui.*` calls in screens. Each gets a page in `docs/analyzers/` and analyzer tests on source strings.
- Answers: what counts as a screen for the raw-call rule.

### 14. Main menu sample

- `CaelithasKingdoms.Game` on `UseGameDefaults()`: splash, then a main menu with Play (a placeholder until M2), Settings (Skin, HDR mode, paper white, UI scale, rebinding with Glyphs), Credits and Quit.
- The exit criterion's Scripted Runs in the nightly `gpu-tests` job, and the Game added to `aot-publish`.
- Answers ([testing-and-ci.md](../design/testing-and-ci.md#open-questions)): how long a lavapipe Scripted Run of the sample takes.

## Not in M1

High Contrast Skin, the on-screen keyboard, string tables and the UI gallery CLI come with the screens that need them. Multi-viewport, the pass timing overlay, microphones, clipboard and file dialogs wait for the Editor (M8) and Voice Chat (M6). Several Local Players and pad joining wait for splitscreen (M5). Views, cameras, culling and 3D content start in M2.
