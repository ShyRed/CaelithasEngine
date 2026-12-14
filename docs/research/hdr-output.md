# HDR output and swapchain research (CaelithasEngine) - 2026-12

Date: 2026-12-11. Legend: [V] = fetched and checked this session; [S] = measured by the slice 1b spike; [M] = from memory, or seen only in a search snippet, re-verify.

Extends `docs/research/rendering-hdr-and-lighting.md` section 7. Sections 2 and 3 were redone for slice 1b against primary sources.

## 1. HDR10 versus scRGB on Windows

**Findings**
- Microsoft recommends FP16 + scRGB for general-purpose apps: it is "the only option that works for all types of Advanced Color displays". HDR10 (R10G10B10A2 + G2084/P2020) is a performance option for HDR-only, no-alpha-blend, mostly fullscreen cases. [V] learn.microsoft.com/windows/win32/direct3darticles/high-dynamic-range
- scRGB: 1.0 = 80 nits, 12.5 = 1000 nits. On an SDR display the DWM clips FP16 to [0,1]. The DWM composes in FP16 scRGB when HDR is on, so a windowed HDR10 swapchain is converted back; the saving is bandwidth only. [V] same page.
- NVIDIA's 2016 paper says scRGB needs fullscreen exclusive; obsolete. A 2026 NVIDIA forum report (driver 616.64): windowed FP16 + `EXTENDED_SRGB_LINEAR` gives correct HDR; engine name "DXVK" forces SDR. [V] (one user's report)
- `EXTENDED_SRGB_LINEAR` and `HDR10_ST2084` come from `VK_EXT_swapchain_colorspace`. With Windows HDR off, the RTX 5090 (driver 617.14) lists only `SRGB_NONLINEAR` formats, extension enabled. [V] spec refpage; [S]
- `vkSetHdrMetadataEXT` applies at the next present and persists. [V]
- Microsoft: prefer borderless flip-model windows; re-query on move, HDR toggle and brightness change. [V] learn.microsoft.com/.../handle-display-changes-in-games

**Recommendation**: scRGB default on Windows, borderless; HDR10 as setting and fallback; no exclusive fullscreen; recreate the swapchain on HDR toggle.

**Gotchas**: scRGB negatives are legal wide-gamut colours; clamp before PQ. Straddling displays: use the output with the largest overlap. SDR "WCG" displays are invisible to DXGI. [V]

## 2. Reading paper white and peak luminance

**Findings**
- Windows: `DISPLAYCONFIG_SDR_WHITE_LEVEL` (type 11, Windows 10 1709+) is "a multiplier of 80 nits, multiplied by 1000"; nits = value / 1000 × 80. [V] learn.microsoft.com ns-wingdi-displayconfig_sdr_white_level. Peak and min from `IDXGIOutput6::GetDesc1`. [V]
- `DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2` (type 15, SDK 10.0.26100): `highDynamicRangeSupported` (bit 4), `highDynamicRangeUserEnabled` (bit 5), `activeColorMode` (0 SDR, 1 WCG, 2 HDR). Learn has no struct page; the layout comes from `wingdi.h` in SDK 10.0.26100. The older `advancedColorEnabled` is also true for Auto Color Management (WCG), so only `activeColorMode == HDR` means HDR. [V] SDK header; [M] HDRTray PR 15 for the WCG caveat.
- Measured on this machine (two SDR monitors, HDR off): INFO_2 answers (mode 0, HDR unsupported); white 80 nits; DXGI peak 270 nits, colour space 0. 270 nits is a default, not the panel's. [S]
- SDL3 on Windows (`SDL_windowsmodes.c` at 15facbae, release-3.4.22): matches `QueryDisplayConfig` paths to the monitor by GDI device name, white level = `SDRWhiteLevel / 1000.0f` (multiplier of 80 nits). Headroom = `(MaxLuminance / 80) / white`, from `IDXGIOutput6::GetDesc1` matched by HMONITOR, and only when the output colour space is G2084/P2020. White level is re-read only on window activation: "There's no notification when the SDR content brightness changes". [V] github.com/libsdl-org/SDL `src/video/windows/SDL_windowsmodes.c` L397-560, `SDL_windowsevents.c` L390
- SDL3 window properties (`SDL.window.HDR_enabled`, `SDR_white_level`, `HDR_headroom`) exist in BRUTAL's SDL 3.4.12; on SDR they read false / 1.0 / 1.0. [S]
- GLFW exposes no HDR, white level or luminance. [V] glfw3.h

**Recommendation**: read Windows values ourselves (DisplayConfig + DXGI via `LibraryImport`), whatever library owns the window; it is the same source SDL uses. Re-read on focus, display change and HDR toggle. Linux: settings, default 203 nits.

## 3. Linux HDR in Vulkan WSI (end 2026)

**Findings**
- Mesa: colour spaces beyond sRGB exist from 25.1.0 (25.0.0 has none). `wsi_common_wayland.c` maps `HDR10_ST2084` to BT.2020 + PQ and `EXTENDED_SRGB_LINEAR` to sRGB primaries + `ext_linear`. A space is listed only if the compositor names its primaries and transfer function; scRGB also needs the `extended_target_volume` feature. It uses the parametric creator and never `set_luminances`; HDR metadata goes out as max_cll / max_fall, and mastering data only with `set_mastering_display_primaries`. [V] gitlab.freedesktop.org/mesa/mesa tags mesa-25.0.0, mesa-25.1.0, main
- Mesa commit 651a12d3 (2026-11-27, in no tag up to 26.3.2) uses `create_windows_scrgb` / `windows_bt2100` when offered. [V]
- KWin advertises parametric, `extended_target_volume`, mastering primaries and `windows_scrgb` since v6.4.0 (2025-06-12): PQ and scRGB. [V] invent.kde.org kwin `src/wayland/colormanagement_v1.cpp`. Measured: KWin 6.8.4 `--virtual` + Mesa 26.2.8 lavapipe lists `HDR10_ST2084`, `EXTENDED_SRGB_LINEAR`, `HDR10_HLG` and others; both a PQ and an FP16 scRGB swapchain present. [S]
- mutter supports `wp_color_management_v1` since 48 (v2 in 50) but advertises neither `extended_target_volume` nor mastering primaries, and rejects `create_windows_scrgb`: PQ only. [V] mutter NEWS, `meta-wayland-color-management.c`. Measured: mutter 51.2 headless + Mesa 26.2.8 lavapipe lists `HDR10_ST2084` (with 8-bit, 10-bit and FP16 formats) and no `EXTENDED_SRGB_LINEAR`; an A2B10G10R10 PQ swapchain presents. [S]
- NVIDIA (own WSI, not Mesa's): `VK_EXT_hdr_metadata` on Wayland from beta 580.94.11 (2025-11-21) [V] developer.nvidia.com/vulkan-driver; 595.104.02 fixed a metadata crash [M]. First stable branch with Vulkan HDR on Wayland and its colour spaces: unconfirmed.
- X11 has no HDR. Measured: Xvfb + lavapipe (Mesa 26.2.4) lists only `SRGB_NONLINEAR`; a forced HDR10 mode falls back to SDR. [S]

**Recommendation**: detect HDR by the surface format list, never by desktop name. On Linux prefer HDR10 + PQ (every colour-managed compositor), then scRGB. Let Mesa's WSI bind the protocol: one colour-management object per `wl_surface`. [M]

## 3b. Reference white on Wayland (80 versus 203 nits)

- Protocol (`color-management-v1.xml`, v3): default luminances are 0.2 / 80 / 80 cd/m² (min, max, reference white). `st2084_pq` implies 0.005 / 10000 / 203, the 203 being "a protocol addition" from BT.2408-7. `ext_linear` sets none, so 80 applies. `create_windows_scrgb`: 1.0 = 80 cd/m², reference white "should be" 2.5375 (203 cd/m²). [V] gitlab.freedesktop.org/wayland/wayland-protocols
- KWin `defaultReferenceLuminanceFor`: 203 for PQ and HLG, 80 for linear and sRGB. [V] `src/core/colorspace.cpp`
- SDL commit 1ad33adf1 (2026-10-16): Vulkan drivers set no luminances, so PQ uses 203; for linear swapchains "NVIDIA uses a reference white of 203 nits and Mesa uses 80 nits". [V] commit; [M] for NVIDIA itself.
- **Answer**: scRGB 1.0 = 80 nits everywhere; reference white is 203 nits under PQ, 80 under Mesa's scRGB today, 203 under `windows_scrgb`. Encode absolute nits (PQ: nits; scRGB: nits/80) and treat paper white as our own value, never as "1.0".

## 4. UI in HDR

- NVIDIA (2016): UI is output-referred; blend in linear, encode PQ last. [V] Microsoft: multiply SDR content by `SdrWhiteLevelInNits / 80`. [V]
- **Recommendation**: tonemap to display-referred linear (nits/80), draw UI at `paperWhite/80`, PQ-encode last for HDR10. A "UI brightness" multiplier (default 1) on top.
- Answered in detail for slice 7: [hdr-ui-and-agx.md](hdr-ui-and-agx.md) section 1 (a UI target composited in the final pass).

## 5. Tonemapper default

- Khronos PBR Neutral (Apache-2.0) has no peak parameter; Khronos recommends ACES or AgX for strongly HDR scenes. [V] Blender 5.0 AgX HDR and krojew/AgXHDR (no licence) parameterise peak. [V]
- **Recommendation**: AgX as our own analytic sigmoid taking peak and paper white; PBR Neutral as an option. Reimplement from the description, credit Sobotka and Smith. Golden-test as a pure function of (colour, peak, paper white).
- Answered for slice 7: [hdr-ui-and-agx.md](hdr-ui-and-agx.md) section 2 (Godot's AgX structure with the allenwp curve, headroom = peak / paper white).

## 6. Swapchain basics for M1

- FIFO is the only present mode every implementation must support. [V] spec text in BRUTAL's `VkPresentModeKHR` docs
- `VK_ERROR_OUT_OF_DATE_KHR`: recreate; `VK_SUBOPTIMAL_KHR`: present worked, recreate soon. [M]
- `swapchain_maintenance1` (now KHR): present fences, scaling, deferred allocation. [V] Present wait needs present id. [V] The RTX 5090 offers KHR and EXT `swapchain_maintenance1`, `present_id`, `present_wait` and `hdr_metadata`; lavapipe on Mesa 26.2 offers `swapchain_maintenance1` and `hdr_metadata`. [S]
- Validation (Windows, NVIDIA 617.14): an `_SRGB` swapchain fails `VUID-VkSwapchainCreateInfoKHR-imageFormat-01778` because its implied usage includes `STORAGE`, which `_SRGB` formats lack; `B8G8R8A8_UNORM` is clean. [S]
- Lavapipe presents to Xvfb on Mesa 26.2.4 (Ubuntu 26.04). [S]
- **Recommendation**: FIFO, 2 frames in flight, a present semaphore per swapchain image, a fence per frame slot; recreate on out-of-date, suboptimal after resize, HDR toggle or display change. SDR swapchains are UNORM with the final pass encoding sRGB, like PQ.

## 7. Verifying HDR without a human

- Swapchain readback returns what we wrote, not what the panel shows. Display capture needs a real session. [V]
- **Recommendation**: test the maths, not the panel: an offscreen FP16 and A2B10G10R10 target through the same final pass, compared with a CPU PQ/scRGB encoder. References from the spike [S]: 80 nits = PQ 0.485857 (10-bit 497), 100 = 0.508078 (520), 203 = 0.580689 (594), 1000 = 0.751827 (769), 10000 = 1.0 (1023); scRGB 203 nits = 2.5375. A person checks a real panel per release.

## Consequences for M1

- `docs/design/hdr-output.md` (split out of `rendering.md`) holds the ranking, paper white and peak per OS, and the fallback rules (slice 1b).
- `ui-and-input.md`: the paper-white question is closed: Windows reads DisplayConfig and DXGI directly, Linux uses settings.
- Still open: real HDR output on Windows and Linux panels (no HDR display was available), NVIDIA's Wayland colour spaces, and whether Windows exposes `EXTENDED_SRGB_LINEAR` and `HDR10_ST2084` together when HDR is on.

## 8. Present fences and lavapipe's swapchain (slice 5, 2026-12-12)

`swapchain_maintenance1` (the KHR and EXT versions share the same text) adds `VkSwapchainPresentFenceInfoKHR`: one fence per swapchain in a present. The app "can destroy the wait semaphores … when at least one of the associated fences is signaled, and can destroy the swapchain when the fences associated with all past presentation requests … have signaled" ([wsi.adoc](https://github.com/KhronosGroup/Vulkan-Docs/blob/main/chapters/VK_KHR_surface/wsi.adoc)). Each fence must be unsignalled when passed, and it signals after the present's queue operations complete, even when the present returns `VK_ERROR_OUT_OF_DATE_KHR` ([VkSwapchainPresentFenceInfoKHR](https://docs.vulkan.org/refpages/latest/refpages/source/VkSwapchainPresentFenceInfoKHR.html)). Without the extension, waiting for the queue to go idle before recreating is the only safe point ([swapchain semaphore reuse](https://docs.vulkan.org/guide/latest/swapchain_semaphore_reuse.html)). The device extension needs the matching `VK_KHR_surface_maintenance1` or `VK_EXT_surface_maintenance1` on the instance. BRUTAL's bindings load only the KHR entry points; the EXT shares their structure types.

Lavapipe offers both `swapchain_maintenance1` extensions, `VK_EXT_hdr_metadata` and the instance's `VK_EXT_swapchain_colorspace` ([Mesa features.txt](https://gitlab.freedesktop.org/mesa/mesa/-/blob/mesa-26.2.4/docs/features.txt)). Under Xvfb it offers only SDR formats in sRGB non-linear, so the nightly covers the SDR fallback for every forced mode, not real HDR output.
