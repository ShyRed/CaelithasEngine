# HDR output and swapchain research (CaelithasEngine) - 2026-12

Date: 2026-12-11. Legend: [V] = fetched and checked this session; [M] = from memory, or seen only in a search snippet, re-verify.

Extends `docs/research/rendering.md` section 7.

## 1. HDR10 versus scRGB on Windows

**Findings**
- Microsoft recommends FP16 + scRGB (option 1) for general-purpose apps: it is "the only option that works for all types of Advanced Color displays". HDR10 (R10G10B10A2 + G2084/P2020) is a performance option for HDR-only, D3D11/12, no-alpha-blend, mostly fullscreen cases.  [V] learn.microsoft.com/windows/win32/direct3darticles/high-dynamic-range
- scRGB: 1.0 = 80 nits on an HDR display, 12.5 = 1000 nits. FP16 costs 64 bits per pixel. On an SDR display the DWM clips an FP16 swapchain to [0,1]. [V] same page.
- The DWM composes in FP16 scRGB when HDR is on, then the display kernel converts to PQ. So an HDR10 swapchain is converted back to scRGB in windowed mode; the "saving" is bandwidth only. [V] same page.
- NVIDIA's 2016 paper says scRGB needs fullscreen exclusive; obsolete, the Windows 10 compositor handles HDR. [V] pdf "UHD Color for Games" (Evan Hart, 2016).
- AMD FreeSync2 native modes still document exclusive fullscreen; the standard EXTENDED_SRGB_LINEAR path does not need it. [M] GPUOpen sample readme.
- A 2026 NVIDIA forum report (driver 616.64): windowed `R16G16B16A16_SFLOAT` + `EXTENDED_SRGB_LINEAR` gives correct HDR up to 2000 nits, exclusive fullscreen made no difference. Engine name exactly "DXVK" forces the SDR path. [V] forums.developer.nvidia.com (one user's report).
- Vulkan: `VK_COLOR_SPACE_EXTENDED_SRGB_LINEAR_EXT` and `HDR10_ST2084_EXT` come from `VK_EXT_swapchain_colorspace` (instance extension). They show in `vkGetPhysicalDeviceSurfaceFormatsKHR` only when Windows HDR is on (and on Wayland when the compositor supports it). [V] spec refpage VkColorSpaceKHR; appearance rule [M].
- `vkSetHdrMetadataEXT` applies at the next present and persists (primaries, white point, min/max luminance, MaxCLL, MaxFALL). [V]
- Microsoft: prefer borderless flip-model windows; re-query the display on move, HDR toggle and brightness change. [V] learn.microsoft.com/.../handle-display-changes-in-games

**Recommendation**
- Default on Windows: scRGB, borderless windowed. It matches the FP16 linear scene, makes paper white a plain multiply, and avoids PQ maths in UI blending. HDR10 is a setting and the fallback.
- No exclusive fullscreen. Set `vkSetHdrMetadataEXT` when the extension exists (peak from display, MaxFALL = paper white).
- Rank: scRGB, HDR10, SDR sRGB. Recreate the swapchain on HDR toggle.

**Gotchas**
- scRGB negatives are legal wide-gamut colours; clamp before PQ encode.
- Straddling displays: Windows reports the one holding the window centre. SDR "WCG" displays are invisible to DXGI. [V]

## 2. Reading paper white and peak luminance

**Findings**
- Windows: `DISPLAYCONFIG_SDR_WHITE_LEVEL` via `QueryDisplayConfig` (or `DisplayAdvancedColorInfo.SdrWhiteLevelInNits`); scale = nits / 80. Peak and min from `DXGI_OUTPUT_DESC1`. Pick the output by largest overlap with the window rect, not `GetContainingOutput`; poll `IDXGIFactory1::IsCurrent`. [V] Microsoft page above.
- SDL3 window properties: `SDL_PROP_WINDOW_HDR_ENABLED_BOOLEAN`, `SDL_PROP_WINDOW_SDR_WHITE_LEVEL_FLOAT` (multiplier on sRGB-linear 1.0), `SDL_PROP_WINDOW_HDR_HEADROOM_FLOAT` (peak as a multiple of SDR white); event `SDL_EVENT_WINDOW_HDR_STATE_CHANGED`. [V] wiki.libsdl.org SDL_GetWindowProperties.
- SDL on Wayland: reads `wp_color_manager_v1` luminances; headroom = max / reference. After a bug (SDL #16460, hard-coded 80 nits) the Oct 2026 commit sets white level to 1.0 and leaves white-point logic to its renderer (203 nits for HDR10 or Wayland linear). Mesa uses 80 for linear swapchains. [V] discourse.libsdl.org commit "Fixed HDR properties on Wayland"; [V] SDL#16460 (KWin also uses 80 for ext_linear).
- SDL on Windows: not verified this session [M]; likely the same DisplayConfig white level.
- GLFW exposes nothing: its header has only `GLFW_SRGB_CAPABLE` and gamma ramps; no HDR, white level or luminance identifiers found. [V] glfw3.h (first 100 KB only).

**Recommendation**
- A Platform seam returning `{HdrActive, PaperWhiteNits, PeakNits}` per window, with a change event. Windows backend: DisplayConfig + DXGI via source-generated `LibraryImport`. If SDL3 owns the window, use its HDR properties for state and headroom, but compute white ourselves.
- Paper white defaults to the OS value (Windows) or 203 nits (Linux, BT.2408), with a slider. Peak: OS value, slider, default 1000.

**Gotchas**
- SDR white changes at runtime; re-query on change. [V]

## 3. Linux HDR in Vulkan WSI (end 2026)

**Findings**
- Mesa 25.1 added Wayland colour management to the Vulkan WSI (author Xaver Hugl; changelog credits Colin Marc), so Mesa Vulkan drivers expose extra colour spaces via `VK_EXT_swapchain_colorspace` and `VK_EXT_hdr_metadata` when the compositor offers `wp_color_management_v1`. No layer needed. [V] docs.mesa3d.org 25.1 notes; [M] Phoronix.
- NVIDIA proprietary: `VK_EXT_hdr_metadata` on Wayland first in beta 580.94.11 (Nov 2025). 595.104.02 fixed crashes from HDR metadata forwarded to the compositor. 610 added FP16 EGL on Wayland. First stable branch with Vulkan HDR10 on Wayland not confirmed. [V] developer.nvidia.com/vulkan-driver; [M] news snippets.
- Compositors: KWin (Plasma 6.x) most mature; GNOME 50 lists wp-color-management with an automatic pipeline; Hyprland supports it. Secondary sources only. [M]
- X11 has no HDR. `vulkaninfo | grep -i HDR10` on the session is a quick check. [M]
- Vulkan's HDR10 colour space defines no reference white; platforms assume 203 nits (BT.2408), and the Wayland compositor anchors it. [V] blog.sebastianwick.net/posts/blender-hdr-reference-white/

**Recommendation**
- Detect by the surface format list, not the desktop name: HDR iff `HDR10_ST2084` (or FP16 + `EXTENDED_SRGB_LINEAR`) is listed. Else SDR sRGB, no error.
- On Linux prefer HDR10 + PQ; linear/scRGB is secondary because reference white differs (80 vs 203, SDL#16460).
- Paper white and peak come from our settings on Linux (no portable read-out).

**Gotchas**: one colour-management object per `wl_surface`, so do not bind the protocol ourselves; let Mesa's WSI do it. [M]

## 4. UI in HDR

**Findings**
- NVIDIA (2016): UI is output-referred; blend in linear, convert to the same reference frame as the scene, then encode PQ. For heavy transparent UI, composite offscreen, blend once. [V] UHD Color for Games.
- Microsoft: multiply linear SDR content by `SdrWhiteLevelInNits / 80` when composing SDR and HDR in one surface; in HDR10, convert to linear first. [V]
- Unity: Paper White sets UI brightness. [M] Unity URP docs.

**Recommendation**
- Keep `rendering.md`: tonemap to display-referred linear (nits/80), draw UI in linear at `paperWhite/80`, then (HDR10 only) PQ-encode in a last pass. HDR10 needs one extra FP16 target; scRGB needs none.
- A "UI brightness" multiplier (default 1) on top of paper white. Bright markers may reach 2x.

## 5. Tonemapper default

**Findings**
- Khronos PBR Neutral: by Emmett Lalish (Google), Khronos release 16 May 2024; sRGB only ; Khronos recommends ACES or AgX for strongly HDR scenes. Repo licence Apache-2.0. It has no peak parameter. [V] khronos.org press release; ToneMapping README; Blender PR notes it produces no HDR values.
- AgX: Troy Sobotka's view transform, built on Jed Smith's tunable sigmoid. Blender 5.0 ships AgX HDR (reference white 100, peak 1000 nits) and a parameterised node for other peaks. Unreal plugin (krojew/AgXHDR): white point moves half a stop per doubling of peak, shoulder power scales (peak/1000)^log10(2). [V] Blender projects PRs #142758 and #147770; krojew/AgXHDR (licence not stated).

**Recommendation**
- Default AgX, implemented as our own analytic sigmoid in code (no LUT, so it takes peak and paper white as parameters). PBR Neutral as a "faithful colour" option for SDR and product-style scenes.
- Licence: Blender is GPL and the krojew plugin states none, so reimplement from the published description, credit Sobotka and Smith, record Provenance.

**Gotchas**
- Golden tests: tonemapper output is a pure function of (colour, peak, paper white); fix the arithmetic.

## 6. Swapchain basics for M1

**Findings**
- FIFO is the only mode every implementation must support; MAILBOX and IMMEDIATE are optional. [M] (Vulkan spec; the spec page fetched was truncated)
- `VK_ERROR_OUT_OF_DATE_KHR`: recreate; `VK_SUBOPTIMAL_KHR`: present succeeded, recreate when convenient. Vulkan spec behaviour [M].
- `VK_EXT_swapchain_maintenance1` was promoted to `VK_KHR_swapchain_maintenance1`: present fences (safe to destroy resources and swapchain), per-present mode switch, scaling on resize, deferred allocation, image release. [V] Vulkan-Docs appendix.
- `VK_KHR_present_wait` needs `VK_KHR_present_id`; the wait completes when the image is visible. Mesa 26.x adds present_id2/wait2 to several drivers and the headless WSI; lavapipe unconfirmed. [V] refpage; [M] Mesa notes.
- Lavapipe under Xvfb: works with `xvfb-run`, `mesa-vulkan-drivers`, `VK_DRIVER_FILES`. Mesa's software X11 present hit BadMatch on depth-32 visuals before Mesa 24.0.2. [M] search snippets (third-party PRs).

**Recommendation**
- M1: FIFO default, optional MAILBOX/IMMEDIATE by setting, 2 frames in flight (as `rendering.md`), semaphores per swapchain image for present (not per frame), fence per frame slot. Recreate on out-of-date, suboptimal after a resize event, HDR toggle, or display change; defer destroying the old swapchain until idle or its present fences signal.
- Use `swapchain_maintenance1` present fences when available, else keep the old swapchain alive for N+1 frames. `present_id/wait` is for later frame pacing, not M1.
- CI on lavapipe + Xvfb can check create, acquire, present N frames, resize and recreate, and a window screenshot against a golden. It cannot check HDR or timing.

## 7. Verifying HDR without a human

**Findings** (analysis; no source states this directly) [M]
- `Windows.Graphics.Capture` and `DuplicateOutput1` can return FP16 HDR frames, but need a real session and display. [V] Microsoft page.
- Vulkan swapchain images can be read back if created with `TRANSFER_SRC` usage (check `supportedUsageFlags`). It returns what we wrote, not what the display shows.

**Recommendation**
- Test the maths, not the panel. (a) A headless render target in `R16G16B16A16_SFLOAT` and one in `A2B10G10R10` goes through the same final pass as the swapchain; read back and compare to goldens and to a CPU reference PQ/BT.2020 encoder (203, 1000 and 10,000 nits). Runs on lavapipe. (b) A white UI pixel equals `paperWhite/80` in scRGB.
- A human checks the real panel per release. A `--force-hdr-format` debug option runs the HDR pass offscreen.

## Consequences for M1

- `docs/design/rendering.md` "HDR output": state scRGB default on Windows (borderless, no exclusive), HDR10 PQ default on Linux, format ranking, display-colour seam (paper white, peak), UI brightness multiplier, Linux best-effort with SDR fallback.
- `docs/design/rendering.md` "Swapchains": add present-fence usage (`swapchain_maintenance1`), per-image present semaphores, recreate triggers.
- `docs/design/ui-and-input.md`: close the paper-white question (GLFW cannot; DXGI/DisplayConfig; compositor data on Linux).
- Slice plan: headless HDR final-pass test, Xvfb present test in the nightly, HDR manual checklist.

**Open for the slice session**
- Is the windowing backend GLFW or SDL3 for M1? SDL3's HDR properties only help if SDL3 owns the window.
- Verify with primary sources: SDL's Windows white-level code, the NVIDIA stable branch with Wayland HDR10, gamescope, KDE/GNOME protocol versions.
- Does lavapipe on the CI Mesa present cleanly to Xvfb?
- Whether BRUTAL's Vulkan bindings cover `VK_EXT_hdr_metadata` and `swapchain_maintenance1`.
