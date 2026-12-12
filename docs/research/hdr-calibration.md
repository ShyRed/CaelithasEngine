# HDR calibration screens research (CaelithasEngine)

Date: 2026-12-12.

Legend: [V] = read in the primary source this session; [S] = secondary (search snippet, blog, forum); [M] = from memory or inferred, re-verify.

Scope: layout and defaults of an in-game HDR calibration screen with two controls, **paper white** and **peak**. Black point is covered only to decide whether M1 skips it. Extends `hdr-output.md` (reading the OS values) and `hdr-ui-and-agx.md`.

## 1. Microsoft guidance

**Findings**
- The Windows HDR Calibration app has three test patterns from the HGIG recommendations: darkest visible detail, brightest visible detail, and display maximum brightness. On each, the user drags a slider until the pattern is no longer visible. [V] [support.microsoft.com](https://support.microsoft.com/en-us/windows/hardware/display-graphics/calibrate-your-hdr-display-using-the-windows-hdr-calibration-app), [DirectX blog](https://devblogs.microsoft.com/directx/windows-hdr-calibration-app/)
- Its step order is min luminance, max luminance, max full-frame luminance, then colour saturation. [S] [PCWorld and others via search](https://www.pcworld.com/article/1338717/how-to-use-microsoft-windows-hdr-calibration-app.html). Microsoft's page says the app must run full screen with HDR on, in the user's normal lighting, and with monitor post-processing off. [V]
- The app brings the Xbox HDR Game Calibration app to PC. Neither Microsoft page says how a game reads its result. [V] DirectX blog. That the result surfaces in `DXGI_OUTPUT_DESC1` is not documented. [M]
- `DXGI_OUTPUT_DESC1` gives `MinLuminance`, `MaxLuminance` (small area only) and `MaxFullFrameLuminance` (whole panel). The values usually come from EDID "or sometimes from an override". Content should not exceed them. [V] [DXGI_OUTPUT_DESC1](https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_6/ns-dxgi1_6-dxgi_output_desc1)
- HDR apps must let the user set the SDR reference white level or read the system value. The nominal level is 80 nits (scRGB 1.0). Desktop HDR monitors are typically near 200 nits. Multiply linear SDR content by nits / 80. [V] [Advanced Color](https://learn.microsoft.com/en-us/windows/win32/direct3darticles/high-dynamic-range)
- The Windows "SDR content brightness" slider is a balance control. Microsoft states no nit range for it. [V] [HDR settings](https://support.microsoft.com/en-us/windows/hardware/display-graphics/hdr-settings-in-windows)
- Xbox: `XDisplayTryEnableHdrMode` returns min, max and max-full-frame tone map luminance. The documented defaults are 0.01, 1000 and 1000 nits. [V] [GDK reference](https://learn.microsoft.com/en-us/gaming/gdk/docs/reference/system/xdisplay/functions/xdisplaytryenablehdrmode)
- The Xbox HDRCalibration sample says games should let players calibrate. It names four controls: detail in brights, detail in darks, overall brightness (paper white) and colour saturation. It uses the system `MaxToneMapLuminance` as the default start for peak. [V] [sample](https://learn.microsoft.com/en-us/samples/microsoft/xbox-gdk-samples/hdrcalibration/)
- The same sample has two modes: subjective (adjust until it looks good) and objective (test patterns). [V]

**Recommendation**
- Read the OS values first (`hdr-output.md`). Treat the calibration screen as an override of those values.
- Offer min and saturation only if the engine gains them. M1 ships two controls.

## 2. HGIG and shipped games

**Findings**
- HGIG (Microsoft and Sony) defines MaxFFTML (full frame), MaxTML (10% window) and MinTML. Consoles show three calibration screens, one per value. Each is a checker box of grey squares, and the user raises a slider until the squares just disappear. [V] [HGIG PDF](https://www.hgig.org/doc/ForBetterHDRGaming.pdf)
- HGIG's order is full frame, then max, then min. If the display is unknown, it starts at 600, 1000 and 0.1 nits. Categories run MaxTML 600 to 10000. [V] same PDF
- HGIG lists "complicated manual setup (e.g. in-game calibration)" as something to avoid. The remedy is one system calibration that games read. [V] same PDF. Windows has no such shared store a game can rely on. [M]
- Xbox sample peak pattern: a block at 10,000 nits sits beside a smaller block at the current level. The user adjusts until the two look the same. Apply no display gamma and no soft shoulder to the test block. [V] sample above
- Same sample: keep dark patterns in the screen centre, because viewing angle shifts contrast on LCDs. A flashing block makes "just invisible" easier to judge. [V]
- Same sample: a higher paper white shrinks the HDR range. Show a bright, detailed image so the player sees the trade-off. [V]
- Xbox sample: weak HDR TVs show 100-nit content dimmer than it should be, so paper white must be adjustable. [V]
- ITU-R BT.2408 puts HDR reference white (also diffuse or graphics white) at 203 nits, 58% PQ. [S] [BT.2408-9](https://www.itu.int/dms_pub/itu-r/opb/rep/R-REP-BT.2408-9-2026-PDF-E.pdf)
- PS5 has a system "Adjust HDR" screen under Video Output, with three test screens. [S] [PlayStation support](https://www.playstation.com/en-us/support/hardware/ps5-enable-adjust-hdr/) and guides. "HDR: On When Supported" shows non-HDR games in SDR. [S]
- Games (all [S], community reports, not publisher docs):
  - Frostbite titles (Battlefield 1 and later): peak slider plus a paper white scale. One poster cites about 213 nits for daylight. Battlefield 6 uses a 0 to 100 peak slider mapped to 25 to 10,000 nits, and later added UI and world brightness sliders. [GitHub HDR database](https://github.com/KoKlusz/HDR-Gaming-Database/discussions/67)
  - Assassin's Creed Origins and Odyssey: two sliders, with a default near 800 peak and 120 paper white. [ResetEra](https://www.resetera.com/threads/hdr-settings-in-assassins-creed-origins-are-confusing.4378/)
  - Forza Horizon 4: a logo that disappears into the background. [ASUS ROG](https://rog.asus.com/articles/gaming-monitors/dive-into-hdr-gaming-with-rog/)
  - GTA 6 guides: three sliders, with defaults near 600 peak, 50 black and 50 paper white (slider units). They describe a logo against a bright tile. [guide](https://conquestcapped.com/guides/gta-6/best-settings/)
- The Frostbite GDC deck has no user calibration content in the pages read. [V] [slides](https://www.slideshare.net/DICEStudio/high-dynamic-range-color-grading-and-display-in-frostbite)

**Recommendation**
- Step order: peak, then paper white. Peak is an absolute-nits test, so paper white does not change it. Paper white is judged last, against a live UI sample.
- Use the "logo disappears" pattern for peak. It matches the Windows app, HGIG and Forza.
- Do not use game-specific slider units. Show nits, as the engine's settings are in nits.

## 3. Ranges, steps, patterns, SDR

**Findings**
- Recommended ranges are not specified in any primary source. The numbers below follow from the sources: 80 nits is the nominal SDR floor [V]; 203 is the reference white [S]; HGIG categories span 600 to 10,000 [V]; ST.2084 tops out at 10,000 [V].
- With FP16 scRGB on an SDR display the DWM clips to 0 to 1, and an HDR-only screen is meaningless there. [V] Advanced Color page. Microsoft suggests prompting the user to enable HDR in Settings. [V]

**Recommendation**
- **Paper white:** 80 to 500 nits, step 10, default 203 (or the Windows SDR white level if known). Cap at peak / 2 so the HDR range keeps at least one stop. [M]
- **Peak:** 400 to 10,000 nits, step 50 (hold-to-repeat accelerates). Default is the DXGI `MaxLuminance` when HDR is active and above 0, else 1000. Clamp at least 2 x paper white. [M]
- **Peak pattern:** a block at the 10,000-nit level, a smaller centred block at the slider value, plain dark background. The user stops at the point where both look identical. The block bypasses AgX, gamma and any shoulder. Draw it as a raw nits value in the output encoding.
- **Paper white pattern:** a detailed HDR scene image with the real UI drawn on top at paper white, plus a text line about the trade-off. Show a mid-grey ramp too if cheap. Use the same on-screen UI path as the game so the sample is honest.
- **Black point:** skip in M1. The engine cannot adjust it, and an inert slider misleads. Games ship it (GTA 6 guides, PS5, HGIG MinTML), so keep the screen layout able to add it as a third step.
- **SDR display:** the HDR mode row stays. If the output is SDR, grey out Calibrate with a hint that Windows HDR must be on. Never show the patterns, because clipping makes them meaningless. HDR mode SDR hides it too.
- **First launch:** do not force a calibration step. Start from OS values. If HDR is active and no saved values exist, show a one-time, dismissible "Calibrate HDR" hint on the main menu. [M] HGIG advises against forcing manual setup.
- **Reset:** a "Use system values" button restores the OS reads.
- **Environment:** tell the user to calibrate in normal lighting with display post-processing off (HGiG or game mode on TVs). [V] Microsoft support page

## Consequences for slice 14

- Two steps, peak first and paper white second, each full screen, with Back, Reset, Done. Gamepad and keyboard nudge by one step; hold repeats faster.
- Defaults: paper white 203 (or OS), peak OS `MaxLuminance` or 1000. Ranges 80 to 500 and 400 to 10,000, steps 10 and 50. Persist per display. [M]
- Patterns are drawn at absolute nits, outside AgX. The paper white step reuses the real UI compositor.
- Entry is disabled with a hint when the active mode is SDR. Re-check on HDR toggle, since the swapchain is recreated.
- No black point step in M1, and no forced first-launch step.
- Tests: values clamp to ranges and steps. Peak never falls below 2 x paper white. Reset restores OS values.

**Open:**
- Does the Windows HDR Calibration app's result show up in `DXGI_OUTPUT_DESC1`? Test on an HDR machine before and after running it. [M]
- Official Windows slider range for SDR content brightness (80 to 480 nits is folklore). Read `DISPLAYCONFIG_SDR_WHITE_LEVEL` at both ends.
- Whether a cap of peak / 2 on paper white is too strict. Try on a 400-nit panel.
- Per-display storage key. A monitor ID may be unavailable on Linux.
- Primary talks on calibration UI (Activision, Insomniac, id) were not found. Treat the game list as hearsay until verified.
