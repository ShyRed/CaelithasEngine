# Dear ImGui backends: our renderer, an SDL3 platform backend, nav, colour, tests, fonts

Date: 2026-12-11. Legend: [V] = fetched and checked this session; [M] = from memory, re-verify. Bases: `SDL:` = https://github.com/libsdl-org/SDL/blob/15facbae3/, `GLFW:` = https://github.com/glfw/glfw/blob/3.4/.

Scope: M1 slices 1a and 8 in [m1-first-light.md](../plans/m1-first-light.md); design in [ui-and-input.md](../design/ui-and-input.md), [ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md), [ADR 0014](../adr/0014-glfw-first-for-platform.md).
Sources: Dear ImGui `master` (1.93.x), github.com/ocornut/imgui: `docs/{BACKENDS,FONTS}.md`, `docs/CHANGELOG.txt`, `imgui.{h,cpp}`, `backends/imgui_impl_{vulkan,sdl3,glfw,null}.cpp`. BRUTAL: NuGet `ahwoo.brutal.imgui*` 2026.10.3 (READMEs, XML docs, notices).

## 0. What BRUTAL gives us

- **Findings** [V]
  - The native build is Dear ImGui **1.92.2** (docking), with stb compiled in. A separate FreeType adapter package ships `imgui_freetype` natively for win-x64 and linux-x64.
  - The binding exposes `ImTextureData`, `ImTextureStatus`, `ImTextureRef`, `RendererHasTextures`, `ImFontLoader` and `IsSRGB`: the 1.92 texture protocol is usable from C#.
  - Backends: Vulkan and OpenGL renderers and a GLFW platform backend, "translated to C#". No SDL3 or null backend, no Test Engine.

## 1. Renderer backend

**Findings**
- Flags [V, BACKENDS.md]: `RendererHasVtxOffset` (else 64K vertices per window) and `RendererHasTextures`, likely required of all backends. Without it the atlas is locked [V] and `SetPixelDensity` asserts.
- Texture protocol [V]: each frame, walk `draw_data->Textures`; for `Status != OK`: `WantCreate` (create, upload, `SetTexID`, status OK), `WantUpdates` (upload `UpdateRect`), `WantDestroy` (free once `UnusedFrames` is high, status Destroyed). At shutdown destroy all of `PlatformIO.Textures`.
- Stock Vulkan backend [V, 1959 lines]:
  - RGBA8 atlas via a host-visible staging buffer and one-time command buffer, then `vkQueueWaitIdle` (FIXME-OPT): the stall to avoid.
  - Vertex and index buffer per frame in flight, grown on demand. Texture id is a `VkDescriptorSet` from `AddTexture(view, layout)`; bilinear sampling required [V, BACKENDS.md].
  - Scissor per command: clip minus `DisplayPos`, times `FramebufferScale`, clamped to the target (no negatives), skipped if empty.
- Render state [V]: alpha blend, no cull or depth, scissor on, ortho over `DisplayPos`..`+DisplaySize`; handle `UserCallback`.
- Dynamic atlas [V, FONTS.md]: glyphs rasterise on demand, `PushFont(nullptr, size)` resizes any time, glyph ranges are obsolete. The atlas starts at 512x128 and grows by new texture plus copy; `TexMinWidth/Height` avoid that.
  - So an unbaked size costs CPU rasterisation in `NewFrame` plus an upload.
  - Rasterisation runs on the ImGui context's thread: "atlas grows on a worker" in ui-and-input.md is wrong; the atlas is UI-thread state.

**Recommendation**
- Stock structure, our mechanics: persistent mapped vertex and index buffers per frame in flight (and per viewport) from our allocator, grown by doubling; one pipeline per target format, push constants for scale, translate, paper white; bindless, the texture id an index into our sampled-image table.
- Handle `Textures` at the start of the UI pass; stage through the transfer queue and timeline semaphore, never `QueueWaitIdle`; keep a replaced image alive for the frames in flight.
- Pre-warm at Skin load: push each Skin size once in a hidden frame with Latin and digits; the dynamic atlas stays the net for CJK and rare sizes. `TexMinWidth/Height` 2048.

**Gotchas:** the atlas can grow mid-frame while recorded draws use the old texture.

## 2. Platform backend for SDL3

**Findings** [V, `imgui_impl_sdl3.cpp`, 889 lines; GLFW file 1126 lines]
- SDL3 backend handles events (motion, wheel, buttons, text, keys, window enter and leave, focus, gamepad added and removed), cursors, clipboard; touch only as mouse. HDR: not addressed. Multi-viewport: **main viewport only**.
- Gamepad: modes `AutoFirst` (default), auto-all, manual. Buttons map to `ImGuiKey_Gamepad*`; sticks and triggers use `AddKeyAnalogEvent`, stick dead zone 8000; pads merge by max. `HasGamepad` only while a pad is open. It never reads the pad *type* (no glyphs). The GLFW backend reads only `GLFW_JOYSTICK_1`, no type.
- IME: `Platform_SetImeData` stores the request; `UpdateIme` calls `SDL_SetTextInputArea` when visible, `SDL_StartTextInput` when ImGui wants text, else `SDL_StopTextInput`; text arrives as `SDL_EVENT_TEXT_INPUT`.
- `SDL_SetTextInputArea(window, rect, cursor)`: `rect` in window coordinates (NULL clears), `cursor` offset from `rect.x`; 3.2.0+. [V] SDL:include/SDL3/SDL_keyboard.h#L563-L584 Per OS: Windows IMM32 (composition `CFS_RECT`, candidate `CFS_EXCLUDE`) [V] SDL:src/video/windows/SDL_windowskeyboard.c#L738-L800; Wayland `zwp_text_input_v3.set_cursor_rectangle` [V] SDL:src/video/wayland/SDL_waylandkeyboard.c#L236-L263; X11 XIM `XNSpotLocation` [V] SDL:src/video/x11/SDL_x11keyboard.c#L894-L914; IBus and Fcitx `SetCursorLocation` over D-Bus [V] SDL:src/core/linux/SDL_ibus.c#L686-L723. Placement unmeasured.
- GLFW 3.4 has no text-input area, preedit or candidate API, only the char callback. [V] GLFW:include/GLFW/glfw3.h IME PRs 658, 2130 and 2823 (`glfwSetInputMethodCursorPos`) are open. [V, titles only] https://github.com/glfw/glfw/pull/2823
- HDR: SDL3 display `SDL_PROP_DISPLAY_HDR_ENABLED_BOOLEAN`; window `..HDR_ENABLED_BOOLEAN`, `SDL_PROP_WINDOW_SDR_WHITE_LEVEL_FLOAT` (scale giving SDR white) and `SDL_PROP_WINDOW_HDR_HEADROOM_FLOAT` (multiple of SDR white), with `SDL_EVENT_WINDOW_HDR_STATE_CHANGED`; both clamp to 1.0 or more. [V] SDL:include/SDL3/SDL_video.h#L1581-L1593, SDL:src/video/SDL_video.c#L1210-L1226
  - Windows: white level from DisplayConfig `GET_SDR_WHITE_LEVEL` (over 1000; 1.0 = 80 nits); peak from DXGI `MaxLuminance`, only while the output is HDR10. [V] SDL:src/video/windows/SDL_windowsmodes.c#L513-L561
  - Wayland: colour-management-v1 gives headroom = max over reference luminance, white level 1.0. [V] SDL:src/video/wayland/SDL_waylandcolor.c#L170-L179
  - X11: only Gamescope atoms, otherwise none (inferred). [V] SDL:src/video/x11/SDL_x11modes.c#L516-L531
  - GLFW 3.4: no HDR, white level or luminance query. [V] GLFW:include/GLFW/glfw3.h

**Recommendation**
- Do not port either file: the ImGui backend is a thin adapter, Platform events in, `io.Add*Event` out (about 300-400 lines [M estimate]).
- Feed `ImGuiKey_Gamepad*` from **Actions-level** pad state, not raw SDL or GLFW state: dead zones ([V, imgui.cpp header]), merging and ownership live in one place.
- Platform window interface: `SetTextInputArea`, `StartTextInput`, `StopTextInput`, over SDL3's calls of the same names.
- Platform reads Windows paper white and peak itself from DisplayConfig and DXGI ([hdr-output.md](../design/hdr-output.md#paper-white-and-peak)). SDL3's Wayland white level is always 1.0, so Linux paper white is a Setting.

## 3. Gamepad navigation

**Findings** [V unless marked]
- Needs `NavEnableGamepad` and `HasGamepad`; imgui.cpp advises "all or nothing" when sharing input with a game.
- `GamepadFaceLeft` is also the windowing key (`NavGamepadMenu`); do not bind West in menus.
- Nav is spatial scoring over last frame's items [V, scoring function after Rygorous' gist]. Limits for game menus [M]: no explicit neighbours or groups, odd picks in grids, one-frame lag, focus return by window only.

**Recommendation**
- Keep ImGui nav for mechanics (activate, cancel, scroll, slider tweak); the UI kit owns entry focus, focus return and bumper paging through Actions.
- Ignore mouse position events while a stick is active. Use `ConfigNavCursorVisibleAlways` in pad mode and draw our Skin focus ring, ImGui's made transparent via the nav highlight colour.

## 4. Colour

**Findings**
- `ConfigFlags.IsSRGB` is only a flag "for general application use" [V, changelog, imgui.h]. No backend reads it. Vertex colours are 8-bit and written as given; stock backends multiply them by the atlas texel, so assume an sRGB-encoded target [M].
- FONTS.md: sRGB blending noticeably affects font quality [V]. Linear-target blending makes light-on-dark text look thinner [M].

**Recommendation**
- Vertex shader: `ImDrawVert.col` sRGB bytes to linear (exact curve), RGB times paper white (1.0 in SDR), alpha unchanged. Atlas alpha is coverage, not colour. User images: `R8G8B8A8_SRGB` views.
- Skin colours stay sRGB in C# (drops "converted once at Skin load").
- Thin text in linear: try an sRGB-encoded intermediate; decide by gallery images.
- HDR (scRGB FP16 or HDR10): multiply by paper white after linearising; bright markers use a Skin gain above 1.

**Gotchas:** do not double-convert on an `_SRGB` swapchain.

## 5. Testing headless

**Findings**
- `imgui_impl_null.cpp` (2025-11-17) is a bare context [V]; not in BRUTAL.
- A test renderer sets `RendererHasTextures` and answers `Textures` itself (`WantCreate` to OK with a fake id), testing the real protocol.
- The loop is plain calls: `DeltaTime`, `DisplaySize`, `Add*Event`, `NewFrame`, build, `Render`, `GetDrawData` [V, imgui.cpp skeleton]; no GPU or window.
- Test Engine [V, licence v1.04]: free for individuals, not-for-profits, education, public open-source derivatives, and entities under 2 million USD turnover; else a 45-day trial, then paid. C++, so it needs a native build and bindings.

**Recommendation**
- No Test Engine in M1 (binding cost, licence ties downstream). Our harness: a test host with its own context, fake clock, a `FakePlatform` calling `Add*Event`, and a recorder copying `ImDrawData` (commands, clip rects, texture ids).
- Assert on kit state (focused, activated), not pixels; run an extra frame for layout lag. Pixels belong to the gallery CLI and lavapipe nightly.

**Gotchas:** one `ImGuiContext` per test; contexts sharing an atlas must agree on `RendererHasTextures` [V, assert]. `NewFrame` allocates natively, invisible to managed tests; count with `SetAllocatorFunctions` [M].

## 6. Font rasterisation and licences

**Findings**
- stb_truetype is the default and "can look blurry at small sizes"; `imgui_freetype` adds auto-hinting and colour emoji [V, FONTS.md], as an `ImFontLoader` since 2025-06-11 [V].
- Licences [M]: Dear ImGui MIT; stb public domain or MIT; FreeType under its own licence (BSD-like, credit clause) or GPLv2 at our choice. BRUTAL's notices list the FreeType adapter apart from FreeType [V].
- Bundled fonts [V]: ProggyClean MIT; Roboto, Droid Sans Apache 2.0; Cousine, Karla OFL 1.1. OFL permits embedding in games, bars selling the font alone, requires the notice [M].

**Recommendation**
- UI fonts via the FreeType loader with light hinting; stb for headless tests (no FreeType native).
- Default Skin font: an OFL face with Latin, Greek, Cyrillic (Noto Sans, Inter), CJK lazy fallback. OFL puts no copyleft on the game; CC0 or MIT faces are rare. Read the reserved-name clause before renaming or subsetting. Record each in Provenance and notices.
- Digits: pick a face with tabular default digits and check in the gallery; ImGui's loader exposes no OpenType features [M].

**Gotchas:** the FreeType native must load under NativeAOT on both OSes.

## Consequences for M1

- **ui-and-input.md, "Fonts and scale":** replace "pre-baked, atlas grows on a worker" with: dynamic atlas on the UI thread, pre-warm at Skin load, transfer-queue uploads.
- **ui-and-input.md, renderer and Gotchas:** the shader converts sRGB to linear and applies paper white.
- **ADR 0011:** add that BRUTAL binds ImGui 1.92.2 with the texture protocol and the stock upload ends in `vkQueueWaitIdle`.
- **Slice 1a:** the ImGui backend adapts Platform and Actions. The Platform window interface gains text-input area, start, stop and HDR state (headroom, SDR white).
- **Slice 8:** the headless harness (section 5) and the pre-warm step; no Test Engine.
- **Open for the slice session:**
  - Does the FreeType package load under NativeAOT, and can an `ImFontLoader` run from C#?
  - Spike (ADR 0020): text-input area and pad types confirmed. Still open: candidate window placement with a real IME, HDR values on an HDR display.
  - Docking viewport hooks the Editor needs, and BRUTAL's backend for them. Final font and licence file.
  - Re-verify the [M] items against the 1.92.2 source.
