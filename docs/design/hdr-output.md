# HDR output

Status: swapchain choice, paper white and peak answered by the M1 slice 1b spike; the display facts (M1 slice 4) and the swapchain choice (M1 slice 5) are built; the encode pass is not · Package: `CaelithasEngine.Rendering`, with display facts from `CaelithasEngine.Platform`

How a window's swapchain is chosen for HDR or SDR, where paper white and peak come from on each OS, and how output falls back. Split out of [rendering.md](rendering.md#hdr-output), which keeps the tonemapping and UI decisions. Cited sources and measurements: [HDR output research](../research/hdr-output.md).

## Swapchain choice

HDR is used only when the surface lists an HDR colour space, never by OS or desktop name. The instance enables `VK_EXT_swapchain_colorspace` when it is present. Windows lists HDR colour spaces only while Windows HDR is on; Linux lists them only under a colour-managed Wayland compositor with Mesa 25.1 or later (or NVIDIA's own driver), and never on X11.

| Rank | Windows | Linux |
| --- | --- | --- |
| 1 | `R16G16B16A16_SFLOAT` + `EXTENDED_SRGB_LINEAR` (scRGB) | `A2B10G10R10_UNORM` + `HDR10_ST2084` |
| 2 | `A2B10G10R10_UNORM` + `HDR10_ST2084` | scRGB (KWin 6.4 and later; GNOME offers PQ only) |
| 3 | `B8G8R8A8_UNORM` + `SRGB_NONLINEAR`, then other 8- and 10-bit UNORM | same |
| Last | `_SRGB` formats | same |

Why this order:

- Windows: Microsoft recommends scRGB for windowed apps; the compositor works in scRGB anyway, and paper white becomes a plain multiply.
- Linux: every colour-managed compositor offers PQ, and its reference white is 203 nits everywhere. scRGB's reference white is 80 nits on Mesa today and 203 under `windows_scrgb`.
- The final pass always writes encoded values: absolute nits through PQ, nits/80 for scRGB, the sRGB curve for SDR. So SDR swapchains are UNORM too. `_SRGB` formats cannot be storage images, and on NVIDIA they fail swapchain validation because the implied usage includes storage.
- Usage: colour attachment and transfer destination, checked against `supportedUsageFlags`; storage if the final pass is compute.

## Modes and encodings

`HdrMode` is the player's choice in `RenderingSettings.Hdr`: `Auto` (the best rank the surface lists), `Sdr`, `Hdr10` or `ScRgb`. A forced mode starts at its own rank and falls down the table, so a forced `ScRgb` on Windows can still pick HDR10, a forced `Hdr10` on Linux can pick scRGB, and a forced HDR mode on X11 gets SDR. `SurfaceFormats.Choose` is the pure ranking, tested on the format lists the spike recorded. It returns an `OutputEncoding` that tells the final pass what to write: the sRGB curve, nothing (an `_SRGB` format encodes on store), PQ, or scRGB. Setting `Renderer.Hdr` recreates the swapchain before the next Frame.

## Paper white and peak

| | Windows | Linux |
| --- | --- | --- |
| Paper white | `DISPLAYCONFIG_SDR_WHITE_LEVEL` / 1000 × 80 nits, for the display holding the window | Setting, default 203 nits (BT.2408, the Wayland PQ default) |
| Peak | `IDXGIOutput6::GetDesc1` `MaxLuminance` of the output with the largest overlap (`MonitorFromWindow`) | Setting, default 1000 nits |
| HDR on | `ADVANCED_COLOR_INFO_2` `activeColorMode == HDR` (24H2), else DXGI colour space G2084/P2020 | An HDR colour space is listed |

- `Platform` reads the Windows values itself through `LibraryImport`, whatever library owns the window. This is the same source SDL3 uses, and GLFW reports neither value. They reach the renderer as `IWindow.Display` (`DisplayInfo`), and `WindowChanges.DisplayChanged` marks a change ([platform.md](platform.md#windows-and-displays)).
- Both stay user settings that default to the OS values. The UI is drawn at paper white, times a UI brightness setting.
- scRGB 1.0 is 80 nits on every OS. Paper white is always our own nits value, never "1.0".

## Fallback and change

- No HDR colour space, or a forced mode the surface lacks, means the next rank down, never an error. X11 is always SDR.
- On HDR toggle, display change, focus gain and out-of-date: re-read paper white and peak, then recreate the swapchain. The swapchain recreates on `WindowChanges.Resized` and `DisplayChanged`, which the Platform raises on focus gain when a value really changed. Windows sends no event when SDR brightness changes, so focus gain is the trigger SDL uses too.
- `vkSetHdrMetadataEXT`, when present, for each HDR swapchain: BT.2020 primaries, D65, max luminance and MaxCLL = peak, MaxFALL = paper white. Mesa forwards only MaxCLL and MaxFALL unless the compositor accepts mastering primaries.

## What the spike verified

| | Windows (RTX 5090, driver 617.14) | Linux |
| --- | --- | --- |
| SDR fallback | Verified, validation clean with UNORM | Verified on Xvfb + lavapipe (Mesa 26.2.4) |
| HDR swapchain | Unverified: no HDR display attached | PQ and scRGB present under headless KWin 6.8.4, PQ only under headless mutter 51.2 (Mesa 26.2.8 lavapipe); no real panel |
| Paper white, peak | Read (80 nits, 270 nits default peak on SDR monitors) | No portable source |

## Open questions

- Real HDR output on a Windows and a Linux panel, checked against the manual checklist: UI at paper white, no clipping below peak, a clean switch to SDR.
- When Windows HDR is on, does NVIDIA list scRGB and HDR10 together? Does toggling HDR make the swapchain out-of-date, or only change the format list?
- Which colour spaces NVIDIA's own Wayland WSI lists, and from which stable branch.
