# HDR checklist

Status: written for M1 slice 14; not yet run on a real panel · Code: `Renderer.Settings`, `Renderer.CalibrationPattern`, `HdrCalibrationScreen`, `CaelithasKingdoms.Game`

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

**7. Validation (developers only).** Start the game with `--validation`. After steps 2 to 6, the log has no Vulkan validation error.

## Results

| Date | Who | OS and build | GPU and driver | Display, specified peak | Steps that passed | Notes |
| --- | --- | --- | --- | --- | --- | --- |
| | | | | | | |
