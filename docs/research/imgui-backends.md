# Dear ImGui backends: our renderer, an SDL3 platform backend, nav, colour, tests, fonts

Date: 2026-12-11. Legend: [V] = fetched and checked this session; [M] = from memory, re-verify.

Scope: M1 slices 1a (platform backend) and 8 (ImGui renderer) in [m1-first-light.md](../plans/m1-first-light.md); design in [ui-and-input.md](../design/ui-and-input.md), [ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md), [ADR 0014](../adr/0014-glfw-first-for-platform.md).
Sources: Dear ImGui `master` (1.93.x) from github.com/ocornut/imgui: `docs/BACKENDS.md`, `docs/FONTS.md`, `docs/CHANGELOG.txt`, `imgui.h`, `imgui.cpp`, `backends/imgui_impl_{vulkan,sdl3,glfw,null}.cpp`. BRUTAL: NuGet `ahwoo.brutal.imgui*` 2026.10.3 (READMEs, XML docs, notices).

## 0. What BRUTAL gives us

- **Findings** [V]
  - The native build is Dear ImGui **1.92.2** (docking), with stb compiled in. A separate FreeType adapter package ships `imgui_freetype` natively for win-x64 and linux-x64.
  - The binding exposes `ImTextureData`, `ImTextureStatus`, `ImTextureRef`, `ImGuiBackendFlags.RendererHasTextures`, `ImFontLoader` and `ImGuiConfigFlags.IsSRGB`. The 1.92 texture protocol is usable from C#.
  - Backends: Vulkan and OpenGL renderers and a GLFW platform backend, all "translated to C#". No SDL3 or null backend. No Test Engine.

## 1. Renderer backend

**Findings**
- Flags [V, BACKENDS.md]: `RendererHasVtxOffset` (else 64K vertices per window with 16-bit indices) and `RendererHasTextures`, which the docs say will likely be required of all backends. Without it the atlas is locked [V, `UpdateFontsNewFrame`] and `SetPixelDensity` asserts.
- Texture protocol [V]: each frame walk `draw_data->Textures`; for any `Status != OK`: `WantCreate` (create, upload, `SetTexID`, status OK), `WantUpdates` (upload `UpdateRect` only), `WantDestroy` (free when `UnusedFrames` is high enough, then status Destroyed). At shutdown destroy all of `PlatformIO.Textures`.
- Stock Vulkan backend [V, 1959 lines]:
  - RGBA8 UNORM atlas through a host-visible staging buffer, a one-time command buffer, then `vkQueueWaitIdle` (marked FIXME-OPT). This is the stall to avoid.
  - Vertex and index buffer per frame in flight, grown on demand.
  - Scissor per command: clip minus `DisplayPos`, times `FramebufferScale`, clamped to the target (Vulkan rejects negatives), skipped if empty.
  - Texture id is a `VkDescriptorSet` from `AddTexture(view, layout)`. Bilinear sampling is required [V, BACKENDS.md].
- Render state [V]: alpha blend, no cull, no depth, scissor on, ortho over `DisplayPos`..`+DisplaySize`; handle `UserCallback`.
- Dynamic atlas [V, FONTS.md]: glyphs rasterise on demand and `PushFont(nullptr, size)` changes size at any time. Glyph ranges are obsolete. The atlas starts at 512x128 and grows by new texture plus copy. `TexMinWidth/Height` at start avoid regrowth.
  - So "unbaked sizes stall" now means CPU rasterisation inside `NewFrame` plus an upload, not a hard requirement to pre-bake.
  - Rasterisation runs on the thread that owns the ImGui context. "Atlas grows on a worker" in ui-and-input.md does not match ImGui: the atlas is UI-thread state.

**Recommendation**
- Port the stock backend's structure with our mechanics:
  - Persistent mapped vertex and index buffers per frame in flight (and per viewport), from our allocator, grown by doubling.
  - One pipeline per target format, push constants for scale, translate, paper white.
  - Bindless: the texture id is an index into our sampled-image table. No descriptor set per texture.
- Handle `Textures` at the start of the UI pass. Stage through the transfer queue and timeline semaphore, never `QueueWaitIdle`. Keep a replaced image alive for the frames in flight.
- Pre-warm at Skin load: push each Skin size once in a hidden frame with Latin and digits. The dynamic atlas stays the net for CJK and rare sizes. Set `TexMinWidth/Height` to 2048.

**Gotchas:** the atlas can grow mid-frame while recorded draws use the old texture.

## 2. Platform backend for SDL3

**Findings** [V, `imgui_impl_sdl3.cpp`, 889 lines; GLFW file 1126 lines]
- SDL3 backend handles:
  - Events: motion, wheel, buttons, text input, key up and down, window enter and leave (leave delayed one frame), focus, gamepad added and removed.
  - Cursors and clipboard through SDL system cursors and `SDL_Set/GetClipboardText`.
  - Touch only as synthesised mouse events. HDR: not addressed.
- SDL3 gamepad [V]: modes `AutoFirst` (default), auto-all, manual. Hotplug triggers a rescan. Buttons map to `ImGuiKey_Gamepad*`. Triggers and sticks use `AddKeyAnalogEvent`, stick dead zone 8000. Several pads merge by max. `HasGamepad` is set only while a pad is open. It never reads the pad *type*, so it cannot pick glyphs.
- IME [V]: `Platform_SetImeData` stores the request. `UpdateIme` calls `SDL_SetTextInputArea` when visible, `SDL_StartTextInput` when ImGui wants text, `SDL_StopTextInput` otherwise or on focus change. Text arrives as `SDL_EVENT_TEXT_INPUT`.
- Multi-viewport: the SDL3 backend serves **only the main viewport** [V]. It stores window id and native handle, with no window create hooks.
- GLFW backend gaps [V]: it reads only `GLFW_JOYSTICK_1` via `glfwGetGamepadState`, so one pad. No pad type (GLFW gives name and GUID only). No text-input area API in GLFW, so no IME candidate window placement [M]. No HDR or SDR white level.

**Recommendation**
- Do not port either file. M1 owns Platform and Actions, so the ImGui backend is a thin adapter: Platform events in, `io.Add*Event` out. About 300-400 lines [M estimate].
- Feed `ImGuiKey_Gamepad*` from **Actions-level** pad state, not raw SDL or GLFW state. Dead zones (ImGui expects the backend to do them [V, imgui.cpp header]), pad merging and Local Player ownership then live in one place, and SDL3 only has to supply events.
- Put IME on the Platform window interface: `SetTextInputArea`, `StartTextInput`, `StopTextInput` (GLFW stubs them).

## 3. Gamepad navigation

**Findings** [V unless marked]
- Needs `ConfigFlags.NavEnableGamepad` and `BackendFlags.HasGamepad`. imgui.cpp advises "all or nothing" when sharing input with a game, with a combo to toggle.
- `GamepadFaceLeft` doubles as the windowing key (`NavGamepadMenu`); do not bind West in menus.
- Nav is spatial scoring over last frame's items [V, scoring function after Rygorous' gist]. Limits for game menus [M]: no explicit neighbours or groups, odd picks in grids and uneven lists, one-frame lag, focus return by window only.

**Recommendation**
- Keep ImGui nav for mechanics (activate, cancel, scroll, slider tweak). The UI kit owns entry focus, focus return and bumper paging through Actions, as the plan says.
- Ignore mouse position events while a stick is active (ui-and-input.md). Use `ConfigNavCursorVisibleAlways` in pad mode and draw our Skin focus ring, with ImGui's ring made transparent via the nav highlight colour.

## 4. Colour

**Findings**
- `ConfigFlags.IsSRGB` is only a flag "for general application use" [V, changelog, imgui.h]. No backend reads it. ImGui style and vertex colours are 8-bit and written as given; stock backends multiply vertex colour by atlas texel and so assume an sRGB-encoded target [M].
- FONTS.md says correct sRGB blending noticeably affects font quality [V]. Alpha blending of anti-aliased text in a linear target makes light-on-dark text look thinner than the same text blended in sRGB [M].

**Recommendation**
- Convert in the vertex shader: `ImDrawVert.col` sRGB bytes to linear (exact piecewise curve), RGB times paper white (1.0 in SDR), alpha unchanged. Atlas alpha is coverage, not colour. User images: use `R8G8B8A8_SRGB` views so the hardware converts.
- Skin colours stay sRGB in C#, which removes "converted once at Skin load" from ui-and-input.md.
- If thin text shows in linear, try an sRGB-encoded intermediate; decide by gallery images.
- HDR (scRGB FP16 or HDR10): multiply by paper white after linearising. Bright markers use a Skin gain above 1.

**Gotchas:** do not double-convert on an `_SRGB` swapchain.

## 5. Testing headless

**Findings**
- `imgui_impl_null.cpp` (2025-11-17) is a context with no input or output [V]; not in BRUTAL.
- Without `RendererHasTextures` the atlas is locked [V]. A test renderer should set the flag and answer `Textures` itself (mark `WantCreate` as OK with a fake id), which tests the real protocol.
- The loop is plain calls: `DeltaTime`, `DisplaySize`, `Add*Event`, `NewFrame`, build, `Render`, read `GetDrawData` [V, imgui.cpp skeleton]. No GPU or window.
- Test Engine [V, licence v1.04]: free for individuals, not-for-profits, education, public open-source derivative software, and legal entities under 2 million USD turnover. Otherwise a 45-day trial, then paid. C++ with scripts, so it needs a native build and bindings.

**Recommendation**
- Skip the Test Engine for M1 (binding cost, licence ties for downstream users). Build our harness: a test host with its own context, fake clock, a `FakePlatform` that calls `Add*Event`, and a recorder that copies `ImDrawData` (commands, clip rects, texture ids).
- Assert on kit state (focused control, activated this frame), not pixels. Run an extra frame for layout lag. Pixels belong to the gallery CLI and lavapipe nightly.

**Gotchas:** one `ImGuiContext` per test; contexts sharing an atlas must agree on `RendererHasTextures` [V, assert]. `NewFrame` allocates natively, invisible to managed allocation tests; count via `SetAllocatorFunctions` [M].

## 6. Font rasterisation and licences

**Findings**
- stb_truetype is the default and "can look blurry at small sizes". `imgui_freetype` adds auto-hinting and colour emoji (FreeType 2.10+) [V, FONTS.md]. It is an `ImFontLoader` since 2025-06-11 [V].
- Licences [M, re-verify]: Dear ImGui MIT; stb public domain or MIT; FreeType under the FreeType Licence (BSD-like, credit clause) or GPLv2 at our choice. BRUTAL's notices list the FreeType adapter apart from FreeType itself [V].
- Bundled font licences [V]: ProggyClean MIT; Roboto, Droid Sans Apache 2.0; Cousine, Karla SIL OFL 1.1. OFL permits embedding in games; it bars selling the font alone and requires the notice [M].

**Recommendation**
- UI fonts through the FreeType loader with light hinting; keep stb for headless tests so they need no FreeType native.
- Default Skin font: an OFL face with Latin, Greek and Cyrillic (Noto Sans or Inter), CJK as a lazy fallback. OFL puts no copyleft on the game, only the notice. CC0 or MIT faces are rare; do not require them. Do not rename or subset without reading the reserved-name clause. Record each in Provenance and the notices file.
- Digits with fixed advance: choose a face whose default digits are tabular, and check in the gallery. ImGui's loader does not expose OpenType features [M].

**Gotchas:** the FreeType native must load under NativeAOT on both OSes. Check before M1 closes.

## Consequences for M1

- **ui-and-input.md, "Fonts and scale":** replace "pre-baked, atlas grows on a worker" with: dynamic atlas on the UI thread, pre-warm at Skin load, uploads through the transfer queue.
- **ui-and-input.md, renderer and Gotchas:** shader converts sRGB to linear and applies paper white. Drop "converted once at Skin load".
- **ADR 0011:** add that BRUTAL binds ImGui 1.92.2 with the texture protocol, and that the stock upload ends in `vkQueueWaitIdle`.
- **Slice 1a:** the ImGui backend is an adapter over Platform and Actions. Add text-input area, start and stop to the Platform window interface.
- **Slice 8:** add the headless harness (section 5) and the pre-warm step. Test Engine out of scope.
- **Open for the slice session:**
  - Does the FreeType package load under NativeAOT, and can an `ImFontLoader` run from C#?
  - Does linear blending thin the text? Decide by gallery.
  - SDL3 pad type and text-input area on both OSes (the spike).
  - Which docking viewport hooks the Editor needs, and what BRUTAL's backend does for them.
  - Final font and licence file.
  - Re-verify the [M] items against the 1.92.2 source.
