# HDR output

Status: swapchain choice, paper white and peak answered by the M1 slice 1b spike; the display facts (M1 slice 4), the swapchain choice (M1 slice 5) and the final pass (M1 slice 7) are built; the post passes (M3 slice 22) are built · Package: `CaelithasEngine.Rendering`, with display facts from `CaelithasEngine.Platform`

How a window's swapchain is chosen for HDR or SDR, where paper white and peak come from on each OS, what the final pass writes, and how output falls back. Split out of [rendering.md](rendering.md#hdr-output). Cited sources and measurements: [HDR output research](../research/hdr-output.md) and [UI composite and AgX research](../research/hdr-ui-and-agx.md).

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

`HdrMode` is the player's choice in `RenderingSettings.Hdr`: `Auto` (the best rank the surface lists), `Sdr`, `Hdr10` or `ScRgb`. A forced mode starts at its own rank and falls down the table, so a forced `ScRgb` on Windows can still pick HDR10, a forced `Hdr10` on Linux can pick scRGB, and a forced HDR mode on X11 gets SDR. `SurfaceFormats.Choose` is the pure ranking, tested on the format lists the spike recorded. It returns an `OutputEncoding` that tells the final pass what to write: the sRGB curve, nothing (an `_SRGB` format encodes on store), PQ, or scRGB. Setting `Renderer.Hdr` or `Renderer.Settings` recreates the swapchain before the next Frame and keeps the choice in the settings section, so the next `Save()` writes it.

## Paper white and peak

| | Windows | Linux |
| --- | --- | --- |
| Paper white | `DISPLAYCONFIG_SDR_WHITE_LEVEL` / 1000 × 80 nits, for the display holding the window | Setting, default 203 nits (BT.2408, the Wayland PQ default) |
| Peak | `IDXGIOutput6::GetDesc1` `MaxLuminance` of the output with the largest overlap (`MonitorFromWindow`) | Setting, default 1000 nits |
| HDR on | `ADVANCED_COLOR_INFO_2` `activeColorMode == HDR` (24H2), else DXGI colour space G2084/P2020 | An HDR colour space is listed |

- `Platform` reads the Windows values itself through `LibraryImport`, whatever library owns the window. This is the same source SDL3 uses, and GLFW reports neither value. They reach the renderer as `IWindow.Display` (`DisplayInfo`), and `WindowChanges.DisplayChanged` marks a change ([platform.md](platform.md#windows-and-displays)).
- Both are user settings (`RenderingSettings.PaperWhiteNits`, `PeakNits`) that default to the OS values, then to 203 and 1000 nits. In HDR, paper white is capped at the peak. They apply from the next Frame, which a calibration screen needs.
- scRGB 1.0 is 80 nits on every OS. Paper white is always our own nits value, never "1.0".

## Exposure

The Scene Target is pre-exposed. Scene passes write light already multiplied by `Exposure.Scale`, `1 / (1.2 · 2^EV100)`, from `Renderer.Exposure`: a fixed `Exposure.Ev100`, `Exposure.Daylight` (15) by default (M2 slice 17), or the adapted one ([exposure.md](exposure.md)). The final pass applies no exposure, only the tonemap. Lights and Atmosphere tables stay in lux and cd/m² on the CPU, and the exposure applies once, in float32, as a pass writes. That is Filament's pre-exposed lights; Unreal does the same with the previous Frame's exposure. Before a store, the Atmosphere scales RGB by `min(1, 32768 / max(r, g, b))`, keeping hue, and zeroes NaN. The cap is half of FP16's 65,504, so one more additive blend cannot reach infinity. An unattenuated sun disc (1.6e9 cd/m²) passes 65,504 below EV100 14.3, so the `sky objects` pass caps the disc, moon and stars the same way, counting the sky already behind them: their sum stays at 32,768 and the limb darkening survives as hue (slice 18). Without an Atmosphere, a `DirectionalLight`'s colour is taken as Scene Target units, unexposed. With `Renderer.AutoExposure` set (slice 19), the EV100 is metered from a histogram of the Scene Target two Frames late and adapted on the CPU; each Frame is still pre-exposed with one EV the CPU knows, so nothing rescales a previous Frame. TAA keeps a history, and scales it by this Frame's `Exposure.Scale` over the last one's ([temporal-aa.md](temporal-aa.md)). Metering, adaptation and the clamps: [exposure.md](exposure.md). Research: [sky-rendering.md](../research/sky-rendering.md#2-pre-exposure-and-fp16-overflow).

## Post passes

Between the scene and the final pass, the **Post Effects** of `Renderer.PostEffects` work on the pre-exposed **Post Target**, the Scene Target resolved by TAA or copied ([render-scale.md](render-scale.md)). A Shading Preset picks a record (`ShadingPreset.PostEffects`): `PostEffects.Photoreal` (the default), `Anime` or `None`; the record also names the tone curve. The player's `RenderingSettings.Bloom`, `SunGlare`, `LocalExposure` and `NightVision` turn each effect off; reduced motion should turn off `SunGlare`. Changing a value costs nothing. Turning local exposure on or off adds or removes its pass and so compiles the graph. Research: [bloom-and-night-vision.md](../research/bloom-and-night-vision.md), with its [sources](../research/bloom-and-night-vision-sources.md).

| Order | Pass | What it does |
| --- | --- | --- |
| `PostProcess` − 60 | `post clear`, `taa`, `taa sharpen` or `scene copy` | TAA resolves the Scene Target into the Post Target, upscaling it from the Render Scale, and sharpens it; without TAA a copy ([temporal-aa.md](temporal-aa.md), [render-scale.md](render-scale.md)) |
| `PostProcess` | `exposure` | Counts the histogram first, so neither glare nor bloom biases the meter ([exposure.md](exposure.md)) |
| `PostProcess` + 100 | `glare` | Per View, 16 depth taps over the sun's disc give its visible fraction, eased with a 0.15 s time constant on the GPU. Then one additive quad of the sun's glare PSF, scaled by the sun's light at the camera, the strength (0.05) and that fraction |
| `PostProcess` + 200 | `bloom` | Call of Duty's chain on private FP16 images, one per level: 13-tap down with Karis weights on level 0, then a 3 × 3 tent up into the half-size **Bloom Target**. A step down from exactly twice the size takes the taps its texels share once a group, and the tent is four bilinear taps, not nine: the same picture but for the sampler's rounding, 0.6 ms instead of 1.0 at 1280 × 720 on an AMD integrated GPU. The final pass's own tent keeps nine, as four were no faster there. There are `clamp(⌊log2(height / 16)⌋, 1, 8)` levels: 6 at 1080p and 1440p |
| `PostProcess` + 300 | `local exposure` | Only while not the identity: a 64 × 32 × 64 bilateral grid of log2 luminance, filled from one pixel of each 2 × 2 and blurred into the **Grid Atlas** |
| `Output` | final pass | Bloom, then local exposure, then night vision, then the tonemap, UI and encode, as below |

- **Bloom mix:** `scene · (1 − s) + bloom · s`, where `bloom` is the tent-upsampled sum of N levels and `s` is 0.04. Each level enters the sum already divided by N, so no FP16 level holds more than the brightest input, and a sky at the 32,768 cap cannot overflow to infinity. The chain and the mix keep energy, so nothing is thresholded in Photoreal. The exception is Karis's `1 / (1 + luminance)` weighting on level 0, which deliberately takes energy from boxes much brighter than their neighbours, such as the sun's disc, so a lone hot pixel cannot flicker. With a threshold (Anime: 1.0, knee 0.5, `s` 0.15) the bloom adds instead. `BloomChain` is the CPU twin.
- **Glare:** the PSF is `GlareGenerator`'s Spencer scatter at 256² over ±20°, uploaded once ([sources](../research/bloom-and-night-vision-sources.md#4-spencer-et-al-1995-the-glare-psf)). The quad is drawn only on the sun, never over the whole image. It is clamped to the FP16 cap like the sky. The easing keeps gaps in a canopy from strobing.
- **Local exposure:** after Sucker Punch, `I' = I · 2^((c − 1)(B − M) + (d − 1)(I − B))` in log2. B is the base, 40% bilateral and 60% a 5 × 5 Gaussian; M is Middle Grey; c is the highlight contrast above M and the shadow contrast below; d is the detail. All three are 1 by default, which is the identity, and then the pass does not run. `OutputColor.LocalExposure` is the CPU twin.
- **Night vision:** `lerp(c, tint · Y, strength · a / (a + m))` with `a = (1 − m) · r^w`, and CIE 191's mesopic weight `m = clamp(0.3334 log10 L + 0.767, 0, 1)`. L is the larger of the adapted and the pixel's luminance in cd/m² ([exposure.md](exposure.md#night-vision)). The tint is Durand and Dorsey's scotopic white in Rec.709 at luminance 1, so luminance is kept. `r` is how strongly the rods answer the colour against moonlight: scotopic over photopic luminance after Larson, Rushmeier and Piatko 1997 ([research](../research/bloom-and-night-vision-sources.md)), over moonlight's 1.85, at most 1. Rods hardly see red, so firelight gets 0.4. `w` is `PostEffects.WarmLightAtNight`: 1 is that published fit, 3, the default, keeps firelight orange by taste ([local-lights.md](local-lights.md)). Local light that was drawn darker to hold its colour ([local-lights.md](local-lights.md)) counts with about its own brightness. `OutputColor.NightVision` is the CPU twin.
- **Cost** on an RTX 5090 (617.14), Debug, the Dawn sample's sunrise, mean of three runs of 300 Frames (each within 5%), local exposure on at highlights 0.8. The final pass's added cost is against `PostEffects.None` (0.013 and 0.020 ms). Without local exposure, the default, the total at 1440p is about 0.09 ms.

| Pass | 1920 × 1080 | 2560 × 1440 |
| --- | --- | --- |
| `glare` | 0.012 ms | 0.015 ms |
| `bloom` | 0.040 ms | 0.054 ms |
| `local exposure` (when on) | 0.084 ms | 0.087 ms |
| final pass, added | 0.017 ms | 0.027 ms |
| total, against a 0.4 ms budget | 0.15 ms | 0.18 ms |

## The final pass

The last pass before present (`RenderPhase.Output`, `engine/shaders/output.slang`) draws one full-screen triangle into the swapchain image. `OutputColor` is its CPU twin, with the same maths in the same order; tests pin both.

- **Units in:** the Scene Target is linear Rec. 709, pre-exposed ([above](#exposure)), with 1.0 = paper white and 0.18 = middle grey. The UI target is `R8G8B8A8_UNORM`, sRGB-encoded with premultiplied alpha, and read only when a pass writes it.
- **Post Effects:** the bloom mix, local exposure and night vision, in that order, before the tonemap ([above](#post-passes)).
- **Tonemap:** AgX by default, `Anime` for the Anime Shading Preset (`PostEffects.Tonemapper`; [shading-presets.md](shading-presets.md#tone-curve-and-post-effects)), or `Clip`; a player's `RenderingSettings.Tonemapper`, null by default, wins when set. AgX is the Godot 4 structure with Allen Pestaluky's curve: contrast 1.25, 0.18 kept at 0.18, saturating at the headroom M = peak / paper white (1 in SDR), with its white at 16.29 × M. One curve covers 400 to 4000 nits, so the default needs no fallback.
- **UI:** composited after the tonemap, in linear light at paper white, so UI white is exactly paper white and is never tonemapped. Not before the tonemap, which would need an extra FP16 pass, and not after the encode, since PQ does not blend.
- **Encode, once:** the sRGB curve for UNORM SDR, linear for an `_SRGB` format, `× paper / 80` for scRGB, and Rec. 709 → Rec. 2020 `× paper` nits through PQ for HDR10.
- **Calibration pattern:** `Renderer.CalibrationPattern`, when set, draws two grey rectangles over the scene and the UI at absolute nits, outside the tonemap, so a player compares the display's clipping with known levels (`OutputColor.EncodeNits`). The engine's HDR calibration Screen uses it; see [research/hdr-calibration.md](../research/hdr-calibration.md).
- **Pipelines:** one per swapchain format, built through the device's `VkPipelineCache` when the format first appears.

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

- Real HDR output on a Windows and a Linux panel, checked against the manual [checklist](hdr-checklist.md): UI at paper white, no clipping below peak, a clean switch to SDR. Does AgX need Blender's purity mix on a real panel?
- A UI brightness setting on top of paper white (NVIDIA and Unreal offer one); not built yet.
- When Windows HDR is on, does NVIDIA list scRGB and HDR10 together? Does toggling HDR make the swapchain out-of-date, or only change the format list?
- Which colour spaces NVIDIA's own Wayland WSI lists, and from which stable branch.
