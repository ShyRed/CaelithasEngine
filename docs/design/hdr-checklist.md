# HDR checklist

Status: written for M1 slice 14; first run on a real HDR panel on 2026-12-19 (N4b) · Code: `Renderer.Settings`, `Renderer.CalibrationPattern`, `HdrCalibrationScreen`, `CaelithasKingdoms.Game`

Headless tests check the HDR encode against CPU references ([hdr-output.md](hdr-output.md)), but only a person in front of an HDR display can see whether the output is right. This is the check that person runs: UI at paper white, no clipping below peak, and a clean fallback to SDR. Run it on Windows for every milestone that touches output. Run it on Linux when a colour-managed Wayland session is at hand. Record each run at the end of this file.

## What you need

| | Windows | Linux |
| --- | --- | --- |
| Display | An HDR display: HDR10 input, a known peak (from its spec or a review), ideally VESA DisplayHDR 600 or better | The same |
| OS | Windows 11, **Settings > System > Display > Use HDR** on. Run the Windows HDR Calibration app first if the display has never been calibrated | A Wayland session of KDE Plasma 6.4 or later (PQ and scRGB) or GNOME (PQ only), with HDR turned on in the display settings. Never X11, which has no HDR |
| Driver | A current GPU driver | Mesa 25.1 or later, or NVIDIA's own driver |
| Second app | Any SDR window with white in it, such as Notepad or a text editor | The same |
| Game | `CaelithasKingdoms.Game` built in Release, or the NativeAOT build from the nightly `aot-publish` job | The same, started with `SDL_VIDEODRIVER=wayland` |

The game's log (standard output) prints one line per swapchain: `Swapchain WxH <format>/<colour space>, encoding <Pq|ScRgb|Srgb|SrgbByFormat>`. Every step below names the encoding to expect. A settings file left from earlier runs changes the defaults: delete `%APPDATA%\Caelithas Kingdoms\settings.json` (Windows) or `~/.config/caelithas kingdoms/settings.json` (Linux) before starting.

Stills for the record come from the engine, never from a screen grab. A Scripted Run captures SDR by default; add `--hdr hdr` for a 16-bit PQ PNG, named `…-hdr.png`, such as `--hdr hdr --screenshot out/sunrise-hdr.png`. The log line `Screenshot <path>: 16-bit PNG, PQ transfer, Rec. 2020 primaries` confirms it.

## Steps

Tick each box, or write down what you saw instead.

**1. SDR first.** With HDR off in the OS, start the game.

- [ ] The log says encoding `Srgb` or `SrgbByFormat`.
- [ ] Settings > Calibrate HDR shows the "not showing HDR" text, a Back button, and no test pattern.

**2. HDR on, at paper white.** Turn HDR on in the OS while the game runs, then click into the game window.

- [ ] Within a second of focus the log prints a new swapchain with encoding `Pq` (HDR10) or `ScRgb`.
- [ ] Put a white area of the second app next to a white-ish area of the game (the focused row's text, or the Light Skin's background). They look equally bright. The game's UI is at paper white, the OS's SDR content brightness.
- [ ] Move the OS's SDR content brightness slider (Windows) or SDR brightness (Plasma), then click into the game. The UI follows it.

**3. Peak.** Settings > Calibrate HDR.

- [ ] A large bright block with a smaller block in its middle shows above the slider.
- [ ] Raising the slider makes the small block brighter until it disappears into the large one. Where it disappears is within about 20% of the display's specified peak.
- [ ] Set the slider 200 nits below that point: the small block is visibly darker. Nothing below the peak clips.

**4. Paper white.** Next.

- [ ] Each step of the slider changes the menu's brightness at once, with no flicker or black frame.
- [ ] The slider stops at half the peak you set.
- [ ] Done, back to the main menu, quit, start again: Calibrate HDR starts at the values you set.
- [ ] Use system values puts both back to what the OS reports.

**5. Modes.** Settings > HDR mode.

- [ ] HDR10 and scRGB each make a new swapchain (log), and the UI's brightness does not change between them.
- [ ] Off (SDR) inside the HDR desktop: the log says `Srgb` or `SrgbByFormat`, and the UI still matches the second app's white, neither washed out nor too dark.
- [ ] Back to Automatic: the log names the first-ranked HDR encoding again.

**6. Fallback.**

- [ ] With the game in HDR, turn HDR off in the OS. After a focus change the game runs in SDR with a correct UI, and the log shows no error.
- [ ] With two displays, one HDR and one SDR: dragging the window across switches the encoding each way.

**7. Dawn scene.** With HDR on and the peak and paper white from steps 3 and 4, Play: the game starts before dawn (M2 slice 20) with auto exposure on ([exposure.md](exposure.md)). Wait at night, then time-warp through the moonrise to the sunrise, with the pause Screen open once at night and once after sunrise. The headless dawn goldens (night, moonrise, sunrise) check the same scene in SDR on lavapipe.

- [ ] UI at paper white: the pause Screen's text matches the second app's white at night and after sunrise alike. Exposure moves the scene, never the UI.
- [ ] Night: stars show against a dark, clean sky; the ground is dark, not lifted to grey.
- [ ] Moonrise: the moon reads as a reddened disc with its lit crescent, not a white blob.
- [ ] Sunrise: the sun is the brightest thing on screen, and at its core as bright as the calibration's large block at the peak you set, never brighter. The glow around it keeps its orange, with no banding or hard edge where it clips.
- [ ] The scene brightens smoothly over a few seconds as the sun comes up: no pumping, no flicker.
- [ ] SDR fallback: turn HDR off in the OS after sunrise. After a focus change the sun is still the only white, the glow keeps its colour, and the UI still matches the second app's white.

**8. Forest at noon.** Still with HDR on, Play, time-warp on to noon, turn west-south-west and walk uphill into the forest (M3 slice 23), at the High Quality preset in Photoreal, then once more in Anime.

- [ ] Sunlit leaves and grass stay below the sun's own brightness; only specular glints off rock and leaves reach towards the peak, and none flicker.
- [ ] Shade under the canopy reads as dark: trunks and litter near black beside bright sunflecks, as in the forest-interior Reference Set ([nature-forest-light.md](../research/nature-forest-light.md#5-reference-set)), not lifted to grey.
- [ ] Looking from the forest out at the bright meadow and back, exposure follows within a few seconds with no pumping.
- [ ] Anime: flat bands of light and shade, highlights no brighter than in Photoreal, the UI still at paper white.

**9. Validation (developers only).** Start the game with `--validation`. After steps 2 to 8, the log has no Vulkan validation error.

## Results

| Date | Who | OS and build | GPU and driver | Display, specified peak | Steps that passed | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| 2026-12-13 | An agent (M2 slice 20), steps 7 and 9 only | Windows 11, Debug and Release | RTX 5090, 617.14 | OS HDR off, so SDR only (encoding `Srgb`) | 7 in SDR, by screenshots at 640 × 360 and 1280 × 720: night (stars on a dark sky, black ground), moonrise (a reddened disc with its lit crescent, faint earthshine), sunrise (the sun the only white, its glow orange, no banding seen). 9: zero validation errors through Play, pause, Main menu, Play, both warps and the walk | Needs a person at an HDR panel: steps 1 to 6, and in step 7 the UI against the second app's white, the sun's core against the calibration block at peak, how smoothly the scene brightens, and the SDR fallback after turning HDR off. The pause Screen is opaque, so the scene can't be seen behind it |
| 2026-12-19 | The maintainer, at the panel; an agent (N4b) drove the run and read the log | Windows 11, Release | Laptop RTX 3070 (115 W), 617.14 | The laptop's DisplayHDR panel, 2560 × 1600 | All, after N2a moved post after the TAA resolve: "All passed" | The log shows the encodings `ScRgb`, `Pq` and `Srgb`, and no validation error over 96,006 Frames |
