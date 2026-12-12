# ImGui renderer

Status: built in M1 slice 8 for the main window · Packages: `CaelithasEngine.Rendering` (the UI pass, `CaelithasEngine.Rendering.Ui`), `CaelithasEngine.UI` (`ImGuiHost`, `UseImGui()`)

How Dear ImGui reaches the screen: our own renderer ([ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md)), a thin platform adapter, and how both are tested. Split out of [ui-and-input.md](ui-and-input.md#our-imgui-renderer). Cited sources: [ImGui backends research](../research/imgui-backends.md), [UI composite and AgX research](../research/hdr-ui-and-agx.md). The final pass's colour maths: [hdr-output.md](hdr-output.md#the-final-pass).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Seam | Rendering owns the UI pass behind `IUiSource` and `IUiRecorder`, which know nothing of ImGui. `ImGuiHost` in UI is the source | The pass needs the device's internals; the seam lets tests run ImGui with no GPU and test the pass with no ImGui |
| Order | The UI is built inside the UI pass, at `RenderPhase.Ui` | Frame Systems run in Feature start order, and the renderer's runs first. Building in the pass makes that order irrelevant |
| Colour | The UI target stays sRGB-encoded and premultiplied. The final pass linearises it and composites at paper white | ImGui's look is tuned for blending in sRGB space; one place handles paper white for SDR and HDR alike |
| Textures | ImGui 1.92's texture protocol. A texture id is a slot in the pass's update-after-bind array | Fonts grow at run time; bindless needs no descriptor set per texture |
| Uploads | Copies and barriers recorded in the Frame's command buffer before the draws | No queue idle, unlike the stock Vulkan backend |
| Buffers | Vertices, indices and staging in persistent mapped buffers per frame in flight, grown by doubling | Nothing to wait for; no allocation per Frame |
| Input | A thin adapter over `Client.Events` and `IWindow`, not a port of `imgui_impl_sdl3` | One device path for Actions and ImGui, and the fake platform tests both |
| Fonts | The 1.92 dynamic atlas; the Skin's sizes are pre-warmed when the Skin loads ([ui-kit.md](ui-kit.md#fonts-and-scale)) | A size's first use rasterises on the main thread in that Frame |

## The seam and the order

`Renderer.AddUi(IUiSource)` adds the pass named `ui` at `RenderPhase.Ui`, writing the UI target. While the pass records, it calls `IUiSource.Build(IUiRecorder)`. The source hands over the Frame's texture changes first, then `Begin` with the totals, then each draw list and its draws. One source per renderer: a second `AddUi` throws, since every UI shares the one ImGui context.

`UseImGui()` needs `UseRendering()`, creates an `ImGuiHost` for the main window and adds it as the source. `game.ImGui.Add(IImGuiDrawer)` adds a part of the UI. Each Frame the host feeds input, calls `NewFrame`, each drawer in the order added, then `Render`, and walks the draw data. Drawers therefore run inside graph execution, on the main thread, after the scene passes were recorded. They see the same Frame's state as a Frame System would.

## Colour

The fragment shader multiplies the vertex colour by the texture and premultiplies: `(rgb * a, a)`. The blend is `ONE, ONE_MINUS_SRC_ALPHA` into the `R8G8B8A8_UNORM` UI target. Everything stays sRGB-encoded, as ImGui authors its colours, so Skin colours go in unconverted. The final pass decodes the UI to linear and composites it over the tonemapped scene at paper white, then encodes once ([hdr-output.md](hdr-output.md#the-final-pass)).

This replaces the slice plan's first idea, a vertex shader that converts to linear and scales to paper white. Blending in linear light thins dark text on a light panel and makes light text on a dark one bolder ([research, section 7](../research/imgui-backends.md#7-slice-8-linear-blending-and-first-use-of-a-font-size)). The final pass already owns paper white. One consequence: text drawn straight over the scene, with no panel behind it, composites in linear light, so its edges look like linear blending there. An 8-bit target also caps UI at paper white, so the "bright marker up to 2x" idea needs a wider target first.

## Textures

ImGui sets `RendererHasTextures` and `RendererHasVtxOffset`, and asks for RGBA32 atlases. Each Frame, before any draw, the host walks `ImDrawData.Textures`:

- **WantCreate:** create a texture, upload all of it, set its id and mark it OK.
- **WantUpdates:** upload the update rectangle, mark it OK.
- **WantDestroy,** once ImGui has not used it for frames in flight + 1 Frames: destroy it and mark it Destroyed. One that never got an id is only marked.

Ids are resolved per draw with `ImDrawCmd.GetTexID()`, since a texture created this Frame gets its id only then. A texture id is a slot in an array of 1024 combined image samplers, bound partially and updated after bind. Slot 0 is never bound, so `ImTextureID_Invalid` never samples, and a draw with a texture never uploaded is skipped. The pass frees a destroyed slot only after `Swapchain.FramesInFlight` more Frames, so no Frame still in flight samples it.

An upload copies the pixels into the slot's staging buffer and records a barrier to `TRANSFER_DST`, the copy, and a barrier back to `SHADER_READ_ONLY` before the rendering scope. On the one graphics queue these barriers order the copy after earlier Frames' reads, so the queue never idles. A staging buffer that grows mid-Frame is retired until its slot comes round again.

The atlas starts at 512 x 128. A size used for the first time is rasterised on the main thread and uploaded in the same Frame, so no Frame lacks its glyphs, but that Frame costs more. A full atlas becomes a new texture: ImGui moves the Frame's draws to it and asks to destroy the old one. The old idea of growing the atlas on a worker does not fit 1.92. Instead the UI kit bakes the Skin's sizes when the Skin loads.

## Input

`ImGuiHost` feeds ImGui from the Frame's `Client.Events` and the window's state, never from SDL. Every Frame's input reaches ImGui exactly once, even on a Frame that skips rendering (minimised, swapchain out of date) and so never runs the UI pass. A Frame System of the host then queues that Frame's input into ImGui's own input queue, which the next `NewFrame` reads. Without it, a key released or focus lost in such a Frame would stay held.

- Display size and framebuffer scale from `IWindow.Size` and `PixelSize`; focus from `IWindow.Changes`.
- The mouse position once per Frame, or "no mouse" while it is outside the window. A click and a move in one Frame are seen at the final position. ImGui's trickled input queue still keeps press and release in order.
- Letters by the layout's label (`IPlatform.KeyLabel`), so ImGui's Ctrl+Z follows AZERTY. A release sends the key its press sent, even if the layout changed in between. The other keys go by position. Modifier keys also send ImGui's `Mod` keys.
- Gamepads merged across connected pads, after the Actions' own dead zones (`AxisChain.Apply`). `NavEnableGamepad` and `NavEnableKeyboard` are on.
- The **Active Device** (slice 9): while the kit shows a Screen, the mouse position reaches ImGui only while the mouse is the Active Device, and the host sets `IWindow.IsCursorVisible` to match. With no Screen, both are left alone ([ui-kit.md](ui-kit.md#focus-and-the-active-device)). Escape never clears focus, the nav cursor stays on after a click, and pad and Ctrl+Tab window cycling are off, so a Screen keeps its focus.
- Text from `IWindow.Text`. When ImGui wants text input, the host starts the window's text input at ImGui's IME rectangle, and stops it when ImGui no longer wants it.

The host resets `ImString.SharedStorage` at the start of every Frame. BRUTAL's `ImString` copies `char` text into that shared arena and never frees it, so without the reset a long-running UI fills it and throws after about 8 million characters.

Not wired yet: mouse cursor shapes and the clipboard (the platform has no API for them), native draw callbacks (skipped, except "reset render state"), and multi-viewport (the Editor milestone).

## Tests and measurements

- `ImGuiHostTests`: ImGui runs headless on `FakePlatform` with `FakeUiRecorder`, which checks the protocol on every call. Draws name live textures and stay inside their list. Uploads come before `Begin` and inside their texture. No texture is destroyed while a Frame in flight may still sample it. A Frame System stands in for the UI pass and can skip a Frame. The tests cover the demo window, a font size's first use (uploaded in the same Frame), atlas growth, five kinds of input, input from Frames that skip the UI pass, and zero allocations per UI Frame.
- `UiPassTests` (Gpu): a fake source draws two lists with an offset, a scissor and a one-texel update; the read-back pixels match hand-worked premultiplied blending.
- `ImGuiFeatureTests` (Gpu): the demo window for 61 Frames through `UseImGui()`, with zero validation errors including synchronization, zero allocations, and the `ui` pass timed.
- `Ui.ImGuiDemo` (bench): the CPU cost of one Frame of the demo window.
- Font cost (slice 9): loading the Skin font and pre-warming printable ASCII and Latin-1 at two sizes takes about 2 ms, once per Skin, scale or window-height change (`Ui.SkinLoad` minus `Ui.NewContext`). The kit draws only those two sizes, so a menu Frame never rasterises a pre-warmed glyph.
- Measured numbers: [slice 8 result](../plans/m1-slices-rendering-and-ui.md#8-imgui-renderer).

## Open questions

- The pass keeps its own bindless table; [rendering.md](rendering.md) plans one global update-after-bind set. Merge them when the scene's bindless set lands.
- A UI wider than 8 bits, if a Skin wants markers brighter than paper white.
- Cursor shapes and the clipboard, once the platform exposes them.
