# M1 plan: First light

Status: done: slices 1a to 14 merged; the HDR checklist (docs/design/hdr-checklist.md) still needs a person on a real HDR panel · The slice plan for milestone M1 of the [roadmap](../design/roadmap.md). Each slice is one pull request with tests passing, docs updated, and a note of what was measured.

## Goal and exit criterion

M1 opens a window and draws the engine's UI in it, in SDR and HDR, driven by Actions and checked by Scripted Runs. No 3D content yet.

**Exit criterion:** `CaelithasKingdoms.Game` shows the BRUTAL splash, then a main menu that is fully usable with gamepad, mouse and keyboard, in SDR and HDR. Measured as:

- Scripted Runs reach every menu item and setting with pad only, keyboard only and mouse only (injected input), screenshot each Skin, and exit with code 0.
- The nightly `gpu-tests` job runs them on lavapipe under Xvfb (SDR) with zero validation errors, and `aot-publish` publishes the Game as NativeAOT on both OSes with zero warnings.
- The HDR encode is checked headless against CPU-computed PQ and scRGB references. A person checks real HDR output with a written checklist: UI at paper white, no clipping, clean SDR fallback. Windows always, Linux if slice 1b found a setup.
- A steady-state menu Frame allocates zero bytes (allocation test). On the local GPU the UI stays within 0.2 ms GPU and 0.5 ms CPU.

## What CI can and cannot check

PR CI has no GPU or display, so it runs only small tests with fakes at the GPU, window and input edges ([testing-and-ci.md](../design/testing-and-ci.md)). Tests marked `Gpu`, which create a real window or Vulkan device, run nightly on lavapipe (software Vulkan) under Xvfb: device creation, swapchains, sync validation, Scripted Runs, and screenshots compared with goldens made on the same pinned Mesa. CI never sees HDR output, a real gamepad, real GPU timings or driver quirks. Those are checked on the local Windows GPU machine and recorded in the slice note.

## Research

Each slice starts from these write-ups. Its "Research first" line names what is still open: the slice session researches that with the `research` skill before coding and adds the answer to the same file.

| Write-up | Feeds slices |
| --- | --- |
| [input-and-actions.md](../research/input-and-actions.md) | 1a, 2, 4, 10 |
| [hdr-output.md](../research/hdr-output.md) | 1b, 5, 7, 14 |
| [render-graph.md](../research/render-graph.md) | 5, 7 |
| [shader-cache.md](../research/shader-cache.md) | 3, 6 |
| [gpu-timing.md](../research/gpu-timing.md) | 7, 12 |
| [imgui-backends.md](../research/imgui-backends.md) | 1a, 8, 9 |
| [ui-accessibility.md](../research/ui-accessibility.md) | 2, 9, 11, 14 |
| [hdr-calibration.md](../research/hdr-calibration.md) | 14 |
| [settings-menus.md](../research/settings-menus.md) | 14 |

Where research shows a better approach than a design doc, the slice named here updates that doc in its pull request:

- **ui-and-input.md, Actions** (slice 2): stick dead zone 0.2 and trigger 0.1 instead of 0.15 and 0.05, after Microsoft's XInput constants and Godot. Bindings stored as physical keys. A `TextEntry` Action Map, so typed text never fires an Action.
- **ui-and-input.md, Glyphs** (slice 10): the pad family comes from SDL3's gamepad type, which reads vendor and product ids and Steam Input's real type, not name heuristics. Glyphs never draw console logos.
- **ui-and-input.md, usability rules** (slice 9): rule 4 makes a dialog with Cancel focused the default, because the Xbox Accessibility Guidelines advise against required holds. Rule 7 becomes a share of window height. Rule 8's 7:1 is stricter than their 4.5:1: slice 9 decides between 7:1 for every Skin and 7:1 for High Contrast only. Rule 9 lets reduced motion keep fades.
- **ui-and-input.md, fonts and colour** (slices 8, 9): Dear ImGui 1.92 builds its font atlas on the UI thread at run time, so "pre-baked, grown on a worker" becomes "pre-warmed at Skin load". The shader converts sRGB to linear and applies paper white.
- **ADR 0011** (slice 8): BRUTAL's stock Vulkan backend waits for the queue to go idle on texture uploads, one more reason for our own renderer.
- **rendering.md, render graph and swapchains** (slices 5, 7): a pure plan and a per-frame executor. One graphics queue until M3. Pooled targets in M1, aliasing in M2. Render-finished semaphores per swapchain image, not per frame in flight.
- **rendering.md, HDR output** (slices 5, 7): Microsoft recommends scRGB on Windows; HDR10 stays for Linux. `Platform` reads paper white from DisplayConfig on Windows, whatever library owns the window, and the engine owns the value. AgX adapts to peak luminance and PBR Neutral does not, so AgX leads as default tonemapper, written fresh because Blender's is GPL.
- **rendering.md and assets.md, shaders** (slice 6): monolithic pipelines in M1. The shader key adds target, entry points and every include's hash. Slang sessions are released on their worker in a fixed order.
- **editor-and-tools.md and testing-and-ci.md, screenshots** (slice 12): goldens per renderer instead of one threshold across GPUs. CI compares lavapipe with lavapipe only.

## Slices

| # | Slice | Delivers | Depends on |
| --- | --- | --- | --- |
| 1a | Spike: SDL3 | SDL3 for Platform; ADR 0020 supersedes ADR 0014 | — |
| 1b | Spike: HDR swapchain | HDR swapchains and paper white on both OSes, in rendering.md | — |
| 2 | Actions | Actions, Action Maps, Bindings, context stack, rebinding rules | — |
| 3 | Asset Cache | `AssetName`, `Handle<T>`, loose files, the Asset Cache | — |
| 4 | Platform and the Frame | `IPlatform`, its adapter and fake, the Frame loop | 1a, 2 |
| 5 | Device and swapchain | Vulkan device, swapchain per window, HDR modes | 1b, 4 |
| 6 | Shader cache | Slang at run time, SPIR-V and pipeline caches | 3 |
| 7 | Render graph and GPU timings | Plan and executor, output encoding, pass timings | 5, 6 |
| 8 | ImGui renderer | Our ImGui renderer at paper white | 7 |
| 9 | UI kit and Skins | Controls with focus twins, Light and Dark Skins | 2, 8 |
| 10 | Glyphs | Glyph shapes, family detection, `Ui.Prompt` | 9 |
| 11 | Splash and credits | BRUTAL splash, `Credits`, Provenance, notice files | 9 |
| 12 | Screenshots and Scripted Runs | Steps, exit codes, screenshots, timing JSON | 7 |
| 13 | UI analyzers | `CE0005` and a raw-ImGui rule | — |
| 14 | Main menu sample | The Game meets the exit criterion | 10, 11, 12, 13 |

Slices 1a, 1b, 2, 3 and 13 touch no shared code and start together. Slice 6 runs beside 4 and 5, slice 12 beside 8 and 9, and slices 10 and 11 beside each other. Parallel slices that both add a test project to `CaelithasEngine.slnx` merge one at a time. The spikes' Windows runs share one GPU machine and take turns.

The detail of each slice, with its "Research first" line, is in [m1-slices.md](m1-slices.md) (slices 1a to 4), [m1-slices-rendering-and-ui.md](m1-slices-rendering-and-ui.md) (slices 5 to 8), [m1-slices-ui-kit.md](m1-slices-ui-kit.md) (slices 9 to 11) and [m1-slices-ui-and-sample.md](m1-slices-ui-and-sample.md) (slices 12 to 14).

## Not in M1

High Contrast Skin, the on-screen keyboard, string tables, screen narration and the UI gallery CLI come with the screens that need them. Multi-viewport, the pass timing overlay, microphones, clipboard and file dialogs wait for the Editor (M8) and Voice Chat (M6). Several Local Players and pad joining wait for splitscreen (M5). Views, cameras, culling, memory aliasing and 3D content start in M2.
