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
  - Scissor per command: clip minus `DisplayPos`, times `FramebufferScale`, clamped, skipped if empty.
- Render state [V]: alpha blend, no cull or depth, scissor on, ortho over `DisplayPos`..`+DisplaySize`; handle `UserCallback`.
- Dynamic atlas [V]: glyphs rasterise on demand on the UI thread; details in section 7. "Atlas grows on a worker" in ui-and-input.md is wrong.

**Recommendation**
- Stock structure, our mechanics: persistent mapped vertex and index buffers per frame in flight (and per viewport) from our allocator, grown by doubling; one pipeline per target format, push constants for scale, translate, paper white; bindless, the texture id an index into our sampled-image table.
- Handle `Textures` at the start of the UI pass; stage via the transfer queue and timeline semaphore, never `QueueWaitIdle`; keep a replaced image for the frames in flight.
- Pre-warm at Skin load: push each Skin size once in a hidden frame with Latin and digits; the dynamic atlas stays the net for CJK and rare sizes. `TexMinWidth/Height` 2048.

**Gotchas:** the atlas can grow mid-frame. Corrected 2026-12-12 (section 7): recorded draws keep the old `ImTextureData`, which stays valid until the next `NewFrame`; resolve texture ids at render time.

## 2. Platform backend for SDL3

**Findings** [V, `imgui_impl_sdl3.cpp`, 889 lines; GLFW file 1126 lines]
- SDL3 backend handles events (motion, wheel, buttons, text, keys, window enter and leave, focus, gamepad added and removed), cursors, clipboard; touch only as mouse. HDR: not addressed. Multi-viewport: **main viewport only**.
- Gamepad: modes `AutoFirst` (default), auto-all, manual. Buttons map to `ImGuiKey_Gamepad*`, sticks and triggers use `AddKeyAnalogEvent` (dead zone 8000), pads merge by max. It never reads the pad *type*. GLFW's reads only `GLFW_JOYSTICK_1`.
- IME: `Platform_SetImeData` stores the request; `UpdateIme` calls `SDL_SetTextInputArea` when visible, `SDL_StartTextInput` when ImGui wants text, else `SDL_StopTextInput`; text arrives as `SDL_EVENT_TEXT_INPUT`.
- `SDL_SetTextInputArea(window, rect, cursor)`: `rect` in window coordinates (NULL clears), `cursor` offset from `rect.x`; 3.2.0+. [V] SDL:include/SDL3/SDL_keyboard.h#L563-L584 Per OS [V]: Windows IMM32 (`CFS_RECT`, `CFS_EXCLUDE`), Wayland `set_cursor_rectangle`, X11 XIM `XNSpotLocation`, IBus and Fcitx over D-Bus (files under `SDL:src/video/` and `SDL:src/core/linux/`). Placement unmeasured.
- GLFW 3.4 has no text-input area, preedit or candidate API, only the char callback. [V] GLFW:include/GLFW/glfw3.h IME PRs 658, 2130, 2823 are open [V, titles only].
- HDR: SDL3 display `SDL_PROP_DISPLAY_HDR_ENABLED_BOOLEAN`; window `..HDR_ENABLED_BOOLEAN`, `SDL_PROP_WINDOW_SDR_WHITE_LEVEL_FLOAT` (scale giving SDR white) and `SDL_PROP_WINDOW_HDR_HEADROOM_FLOAT` (multiple of SDR white), with `SDL_EVENT_WINDOW_HDR_STATE_CHANGED`; both clamp to 1.0 or more. [V] SDL:include/SDL3/SDL_video.h#L1581-L1593, SDL:src/video/SDL_video.c#L1210-L1226
  - Windows: white level from DisplayConfig `GET_SDR_WHITE_LEVEL` (over 1000; 1.0 = 80 nits); peak from DXGI `MaxLuminance`, only while the output is HDR10. [V] SDL:src/video/windows/SDL_windowsmodes.c#L513-L561
  - Wayland: colour-management-v1 gives headroom = max over reference luminance, white level 1.0. [V] SDL:src/video/wayland/SDL_waylandcolor.c#L170-L179
  - X11: only Gamescope atoms (inferred). [V] SDL:src/video/x11/SDL_x11modes.c#L516-L531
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
- Nav is spatial scoring over last frame's items [V]. Limits for game menus [M]: no explicit neighbours or groups, odd picks in grids, one-frame lag, focus return by window only.

**Recommendation**
- Keep ImGui nav for mechanics (activate, cancel, scroll, slider tweak); the UI kit owns entry focus, focus return and bumper paging through Actions.
- Ignore mouse position events while a stick is active. Use `ConfigNavCursorVisibleAlways` in pad mode and draw our Skin focus ring, ImGui's made transparent via the nav highlight colour.

## 4. Colour

**Findings**
- `ConfigFlags.IsSRGB` is only a flag "for general application use" [V, changelog, imgui.h]. No backend reads it. Vertex colours are 8-bit and written as given; stock backends multiply them by the atlas texel, so assume an sRGB-encoded target [M].
- FONTS.md: "Correct sRGB space blending will have an important effect on your font rendering quality" [V]. Corrected 2026-12-12: linear blending thins dark-on-light text and does not thin light-on-dark (section 7).

**Recommendation**
- Superseded 2026-12-12 (see [hdr-ui-and-agx.md](hdr-ui-and-agx.md)): the UI draws sRGB-encoded into its own target; the final pass linearises and applies paper white. Atlas alpha is coverage, not colour.
- Skin colours stay sRGB in C#.
- Text blends in the sRGB-encoded UI target (section 7).
- HDR: paper white applies in the final pass; bright markers use a Skin gain above 1.

**Gotchas:** do not double-convert on an `_SRGB` swapchain.

## 5. Testing headless

**Findings**
- `imgui_impl_null.cpp` (2025-11-17) is a bare context [V]; not in BRUTAL.
- A test renderer sets `RendererHasTextures` and answers `Textures` itself (fake ids), testing the real protocol.
- The loop is plain calls: `DeltaTime`, `DisplaySize`, `Add*Event`, `NewFrame`, build, `Render`, `GetDrawData` [V, imgui.cpp skeleton]; no GPU or window.
- Test Engine [V, licence v1.04]: free for individuals, education, public open source and entities under 2 million USD turnover; else trial, then paid. C++, so it needs a native build and bindings.

**Recommendation**
- No Test Engine in M1 (binding cost, licence ties downstream). Our harness: a test host with its own context, fake clock, a `FakePlatform` calling `Add*Event`, and a recorder copying `ImDrawData` (commands, clip rects, texture ids).
- Assert on kit state (focused, activated), not pixels; run an extra frame for layout lag. Pixels belong to the gallery CLI and lavapipe nightly.

**Gotchas:** one `ImGuiContext` per test; shared atlases must agree on `RendererHasTextures` [V, assert]. `NewFrame` allocates natively, invisible to managed tests; count with `SetAllocatorFunctions` [M].

## 6. Font rasterisation and licences

**Findings**
- stb_truetype is the default and "can look blurry at small sizes"; `imgui_freetype` adds auto-hinting and colour emoji [V, FONTS.md], as an `ImFontLoader` since 2025-06-11 [V].
- Licences [M]: Dear ImGui MIT; stb public domain or MIT; FreeType its own licence (BSD-like, credit clause) or GPLv2. BRUTAL's notices list the adapter apart from FreeType [V].
- Bundled fonts [V]: ProggyClean MIT; Roboto, Droid Sans Apache 2.0; Cousine, Karla OFL 1.1. OFL permits embedding in games, bars selling the font alone, requires the notice [M].

**Recommendation**
- UI fonts via the FreeType loader with light hinting; stb for headless tests (no FreeType native).
- Default Skin font: an OFL face with Latin, Greek, Cyrillic (Noto Sans, Inter), CJK lazy fallback. OFL puts no copyleft on the game; CC0 or MIT faces are rare. Read the reserved-name clause before renaming or subsetting. Record each in Provenance and notices.
- Digits: pick a face with tabular default digits; ImGui's loader exposes no OpenType features [M].

**Gotchas:** the FreeType native must load under NativeAOT on both OSes.

## 7. Slice 8: linear blending and first use of a font size

Date: 2026-12-12. `IM:` = https://github.com/ocornut/imgui/blob/v1.92.2/ (tag v1.92.2, raw). Lines at that tag.

**Findings: Q1, blend space and text weight**
- Glyph bitmaps are coverage maps; 8-bit 186 is 50% brightness. [V] https://freetype.org/freetype2/docs/reference/ft2-glyph_retrieval.html
- Blending coverage in gamma space (our UI target, stock backends) makes dark text on light too heavy and light on dark "too frail". Linear blending "lightens fonts"; stem darkening offsets that, "only when doing gamma correction". [V] https://freetype.org/freetype2/docs/hinting/text-rendering-general.html
- Size [A], edge pixel at 50% coverage, 2.2 curve: gamma blend gives byte 0.50. Linear gives 0.73 for light on dark (like 73% coverage: bolder) and for dark on light like 27% coverage (thinner, about half). At 25%: 0.53 and 0.12. The earlier [M] claim (light-on-dark thinner) was backwards.
- Dear ImGui styles assume gamma blending; `IsSRGB` is only a flag [V] IM:imgui.h#L1686. Its FreeType file: FreeType "assumes blending in linear space", default styles "will be impacted" [V] IM:misc/freetype/imgui_freetype.cpp#L32-L36. Issue 578 (blurrier text on sRGB) and 6583 ("doesn't play nice with sRGB backbuffers") have no maintainer fix [V] https://github.com/ocornut/imgui/issues/578, https://github.com/ocornut/imgui/issues/6583. PR 4950 (atlas gamma 1/1.8) is open [V] https://github.com/ocornut/imgui/pull/4950.
- Skia keeps gamma-space buffers but builds a coverage LUT matching linear blending, plus contrast `a+(1-a)*c*a` (c scaled by destination luminance); `SK_GAMMA_CONTRAST` 0.5: lower looks "washed out", higher worsens fringing. [V, main, unpinned] https://github.com/google/skia/blob/main/src/core/SkMaskGamma.cpp, https://github.com/google/skia/blob/main/include/core/SkTypes.h DirectWrite `enhancedContrast` is "the amount to increase the darkness of text" [V] https://learn.microsoft.com/en-us/windows/win32/api/dwrite/nf-dwrite-idwriterenderingparams-getenhancedcontrast
- `ImFontConfig::RasterizerMultiply` scales coverage ("may remove") [V] IM:imgui.h#L3505.

**Findings: Q2, first use of a size or glyph** [V] (IM:imgui_draw.cpp unless noted)
- Initial atlas 512x128 (`TexMin*`), max 8192, RGBA32: #L2630, #L4194.
- `PushFont(font, size)` -> `GetFontBaked` (#L5282): the new size is empty except space and tab (#L3699). No pixels yet.
- First `FindGlyph`/`CalcTextSize`/`RenderText` of a codepoint runs `ImFontBaked_BuildLoadGlyph` (#L4411): pack, rasterise (stb #L4625-L4712), write CPU `tex->Pixels` (#L5183). Same thread, inside the frame; no worker.
- `BlockQueueUpload` (#L2940) sets `WantUpdates` and grows `UpdateRect`. `EndFrame` builds `Textures` (imgui.cpp#L5860, #L8709), so the backend uploads in the same frame; `NewFrame` clears OK textures' `Updates` (#L2776).
- No missing-glyph frame: `ImGui::` text calls `CalcTextSize` first; `RenderText` retries if the texture changed (#L5764).
- Full atlas: `PackAddRect` (#L4306) -> `MakeSpace` (#L4095): drop sizes unused 2 frames, then `TextureGrow` (#L4063; height first, doubled) or repack if over 20% discarded. `TextureRepack` (#L3991) makes a NEW `ImTextureData` (#L3942), CPU-copies rects, patches UVs. Not in place; `WantCreate` with all pixels.
- Old draws: `ImDrawCmd` holds an `ImTextureRef`; `GetTexID()` reads `TexData->TexID` at render (imgui.h#L3846). `UpdateDrawListsTextures` (#L3900) swaps only the current command header; earlier commands keep the old texture and UVs, valid this frame.
- Destroy: old texture gets `WantDestroyNextFrame`, then `WantDestroy` at the next `NewFrame`; `UnusedFrames` counts per `NewFrame` (#L2794-L2811). BACKENDS.md: use a higher count than 0 with frames in flight; stock Vulkan `>= ImageCount` (imgui_impl_vulkan.cpp#L881).
- Unused sizes are freed only when full or on `CompactCache()` (#L2662); `ImFontFlags_LockBakedSizes` stops both.
- Pre-warm: `PushFont(font, size)` plus `CalcTextSize` over the characters in a hidden frame fills `Pixels`; that frame uploads, later frames rasterise nothing. `TexMinWidth/Height` 2048 avoids early growth.

**Answer and recommendation**
- Q1: keep sRGB-space blending in the UI target; it is what styles and Skia-like defaults assume. Linear would thin dark-on-light by about half at edges. No HDR tweak: paper white scales after blending. If the gallery shows frail light-on-dark text, add a Skia-style coverage LUT at glyph post-process, not before.
- Q2: a new size costs UI-thread rasterisation plus a rect upload in that frame; a full atlas costs a new texture and full upload, with no missing glyphs. Renderer: handle `Textures` before drawing, resolve ids at draw time via `GetTexID`, keep a replaced image until `UnusedFrames >= frames in flight + 1`, pre-warm at Skin load.

## Consequences for M1

- **ui-and-input.md, "Fonts and scale":** replace "pre-baked, atlas grows on a worker" with: dynamic atlas on the UI thread, pre-warm at Skin load, transfer-queue uploads.
- **ui-and-input.md, renderer:** the final pass, not the UI shader, linearises and applies paper white.
- **ADR 0011:** add that BRUTAL binds ImGui 1.92.2 with the texture protocol and the stock upload ends in `vkQueueWaitIdle`.
- **Slice 1a:** the ImGui backend adapts Platform and Actions. The Platform window interface gains text-input area, start, stop and HDR state (headroom, SDR white).
- **Slice 8:** the headless harness (section 5) and the pre-warm step; no Test Engine.
- **Open for the slice session:**
  - Does the FreeType package load under NativeAOT, and can an `ImFontLoader` run from C#?
  - Spike (ADR 0020): text-input area and pad types confirmed. Still open: candidate window placement with a real IME, HDR values on an HDR display.
  - Docking viewport hooks the Editor needs. Final font and licence file. Re-verify the other [M] items against 1.92.2.
