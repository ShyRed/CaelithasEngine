# UI kit and Skins

Status: kit, Light and Dark Skins built (M1 slice 9), Glyphs and prompts built (slice 10); BRUTAL splash, Credits and `LongText` built (slice 11); rebinding rows, saved settings and the HDR calibration Screen built (slice 14); High Contrast Skin, hold-to-confirm and the on-screen keyboard designed · Package: `CaelithasEngine.UI` (`Ui`, `IScreen`, `Skin`, `Dialog`)

A game's screens and the Editor draw through one kit on Dear ImGui. The **Skin** owns every colour, size and font, so a Screen only says what is on it. Every control works with mouse, keyboard and gamepad. Mechanics are in the XML docs of `Ui`, `Skin` and `Dialog`; input below the kit is in [ui-and-input.md](ui-and-input.md), the renderer in [imgui-renderer.md](imgui-renderer.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Screens | A **Screen** implements `IScreen.Draw(Ui)`. `Ui.Show` pushes one, `Ui.Back` pops it, `Ui.Close` closes them all for gameplay | One place to restore focus. `CE0008` flags raw `ImGui.*` calls inside a Screen |
| Controls | `Title`, `Text`, `Prompt`, `Button`, `Toggle`, `Slider`, `Dropdown`, `List`, `Rows`, `Tabs`, `Tooltip`, `Dialog`, `LongText`, `Rebinding`. Each is a full-width row in one column | Every row is a nav item, so the focus graph is a column and stays simple |
| Skin | Palette, metrics in px at 18 px body text, and a font. Light and Dark ship. Dark is the default | Readable bright or dark out of the box |
| Body font | Noto Sans Regular v2.015, SIL OFL 1.1 ([ADR 0021](../adr/0021-ofl-fonts-allowed.md)) | Latin, Greek and Cyrillic, tabular digits, no Reserved Font Name |
| Rasterizer | Dear ImGui's built-in stb_truetype | FreeType works under NativeAOT but adds 1 MB of natives and a credit, for hinting we do not need at 18 px and up ([research](../research/ui-fonts.md#4-rasterizer-under-nativeaot)) |
| Contrast | 7:1 for text and 3:1 for marks in both Skins, unit tested. APCA is reported, not gated | 7:1 holds without a separate High Contrast Skin for most players |
| Text size | Body text at least max(18 px, 1.7% of window height), or 2.4% once a pad is used, measured from the baked glyphs | Desk and couch floors from [ui-accessibility.md](../research/ui-accessibility.md) section 2 |
| Active Device | Mouse, Keyboard or Gamepad, from the last real input. While a Screen is shown, the cursor hides unless it is Mouse | Hover never fights pad focus, and gameplay keeps its own cursor |
| Splash | BRUTAL's logo before any Screen on every launch; any press skips it after 1.5 s at full opacity ([ADR 0022](../adr/0022-notices-ship-as-files-beside-the-game.md)) | The BRUTAL License 2.2 asks for it, unaltered, legible and before gameplay |
| Credits | `CreditsScreen` lists `Credits.Load()`, read from the `notices/` folder beside the game | The notices the licences ask for, from the files that ship, never stale |
| Settings | `UiSettings` (Skin by name, scale, swap, reduced motion, pad Glyphs) loads at start; every setter writes back, and `game.Settings.Save()` persists | A Settings Screen only sets properties; changes apply live with no Apply button ([settings-menus.md](../research/settings-menus.md) section 5) |
| Budget | Zero bytes per menu Frame, tested. The Skin's sizes are baked once when the Skin, scale or window height changes | A menu must never hitch |

## Screens and controls

- `game.Ui` is the kit, added by `UseImGui`. `Show`, `Back` and `Close` called while drawing take effect after the Frame, so a Screen can call them from its own buttons.
- Back is Escape or the pad's back button (B on Xbox, east), or the south button when `SwapConfirmAndBack` is on. The bottom Screen ignores it.
- A label's `##` suffix tells two controls with the same text apart and is not drawn.
- `Slider` and `Dropdown` change with left and right while focused and keep focus. Activating `Dropdown` opens its options with the selected one focused, under its row, or over it where they would leave the screen.
- A slider changes only on input. Each step lands on a multiple of the step from its min, and its max is always reachable, even when the range is not a whole number of steps. A value set off a step stays as it is until the player moves it.
- A slider over an `OpenValue` can also be **open**: something else decides the value then, a ring marks it, and the text beside it says so in words. Left, right and a drag set it, starting from what shows. Confirm, or a click on the row's name, lets go of a set value and brings it back when pressed again, so a stray press loses nothing.
- `Rows` is an area of fixed height that scrolls, for any controls; `List` is one too. More rows move nothing below it. Focus walks in and out and scrolls to what it lands on. At the Screen's top or end it wraps to the Screen's other end, by the kit, which scrolls there: ImGui would wrap to the area's own, out of sight. The scroll bar has the accent colour, as it is the only sign that more follows.
- `Tabs` page with the bumpers or Ctrl+PageUp/PageDown from anywhere on the Screen, the same input on every Screen (XAG 112). Each tab is a control of its own, so left and right move focus along the row like any controls side by side, and Confirm or a click selects. Selecting on focus would change the tab whenever Up crossed the row.
- `Tooltip` attaches to the control above it. The text shows in a details strip at the bottom while that control has focus, because a pad cannot hover, and as a hover tooltip for the mouse.
- `Prompt("{Confirm} Select")` draws a line of text with Glyphs for its markers and takes no focus. Glyph families, markers and the cache are in [ui-and-input.md](ui-and-input.md#glyphs). The families are named Xbox, PlayStation and Switch after the pads they match: these are trademarks of Microsoft, Sony Interactive Entertainment and Nintendo, and CaelithasEngine is not affiliated with them.
- `Rebinding(label, slot)` is a row with an Action's name and the Glyphs of one Binding slot. Activating it opens a capture dialog that names the device family and how to cancel (Escape, or Start on a pad), then binds the next input of that family. An input another Action of the same Map uses swaps the two, so nothing is left unbound. The dialog takes no focus, so neither the heard input nor a cancel reaches the Screen as Confirm or Back. Menu input stays the kit's own and never rebinds. Conflict undo, binding Escape itself and a no-timeout capture ([settings-menus.md](../research/settings-menus.md) section 4) are not built. Neither is a cancel by mouse alone: every mouse button is bindable, so a click would bind; a player with only a mouse waits for the capture to time out (10 s).
- `ReducedMotion` is stored for the game to read: it turns off the movement the game adds. The kit's only motion is the splash fade, which stays. The OS preference is not read yet: SDL3 has no API for it.
- `Ui.Curtain` covers the scene in black, under every Screen, for a cut to a place that needs some Frames to stream in. The game moves it; it stays at reduced motion, as fades do.
- `Open(dialog)` then `Dialog(dialog)` each Frame shows a modal. It answers `Confirmed` or `Cancelled` once, then focus returns to the control that opened it. A destructive dialog opens with Cancel focused, and Back always answers Cancel.

## Focus and the Active Device

- Each Screen opens with its first control focused. `Show` remembers the focused control of the Screen below, and `Back` restores it.
- Focus never clears: ImGui's Escape-clears-focus and window cycling are off, and the kit puts focus back if anything takes it away.
- Up and down wrap from the last control to the first when `WrapsFocus` is on, the default ([ui-accessibility.md](../research/ui-accessibility.md) section 1 asks for a setting).
- The **Active Device** changes on a key press (Keyboard), a pad button or a stick or trigger past 0.5 (Gamepad), a click or wheel, or mouse travel past 4 px (Mouse). Drift and nudges change nothing: each pad or key use starts the mouse's count again, so small bumps never add up.
- The kit owns the cursor only while a Screen is shown. Then, while the Active Device is not Mouse, the cursor is hidden and ImGui sees no mouse, so a resting cursor neither hovers nor steals focus. With no Screen, `IWindow.IsCursorVisible` is the game's, and debug windows always get the mouse. Showing the first Screen remembers the game's choice, and `Close` restores it, so a cursor hidden for mouse-look stays hidden.
- The mouse activates on release, ImGui's default for buttons.
- ImGui's nav rules, and where the kit overrides them, are in [imgui-navigation.md](../research/imgui-navigation.md).

## Fonts and scale

- The Skin's font loads into ImGui's dynamic atlas once. Body and title sizes come from the target body height divided by the font's measured glyph ratio, top of `d` to bottom of `p`.
- Text is pre-warmed when the Skin, scale or window height changes: printable ASCII and Latin-1 at both sizes, in that Frame. That costs about 2 ms once (Release, this machine), so a menu never rasterises a glyph mid-use. Other characters rasterise on first use. The kit looks up each glyph rather than measuring text, because from 128 px up ImGui's measuring loads only advances, not glyph images (`IMGUI_FONT_SIZE_THRESHOLD_FOR_LOADADVANCEXONLYMODE`), and titles pass 128 px at 4K with a pad.
- `Ui.Scale` is 75% to 200% and multiplies the target body height, never below 18 px. Once a pad has been used, the couch size sticks, so the layout does not jump when the mouse moves again.
- A game replaces the font through its own Skin with `SkinFont.FromBytes`. CJK and symbol fallback fonts load on demand later, in the same atlas.

## Usability rules

The kit enforces these, and its tests check them. Rules 4, 7, 8 and 9 were revised by [ui-accessibility.md](../research/ui-accessibility.md).

1. Keyboard, pad and mouse reach every action. Every mouse affordance has a focus twin.
2. A confirms and B goes back, everywhere, with a swap setting. Focus is visible from the first Frame and restored on Back and when a dialog closes.
3. Hover never moves pad focus. While a Screen is shown, the cursor hides unless the mouse is the Active Device.
4. A destructive action opens a dialog with Cancel focused. A hold (0.6 s, progress ring) may be added later as an extra, and an accessibility setting would turn every hold into a press.
5. Tooltip content also appears in a fixed details area, because pads cannot hover.
6. A pad on-screen keyboard opens for text fields (not in slice 9).
7. Body text is at least max(18 px, 1.7% of window height), or 2.4% with a pad, at scale 75% to 200%.
8. Contrast is 7:1 for text and 3:1 for marks, unit tested for every Skin.
9. No menu has a time limit and nothing dismisses itself. Under reduced motion, movement and scale are dropped and fades shortened. The kit has no animation yet.
10. UI budget: 0.2 ms GPU and 0.5 ms CPU. No per-Frame allocations, checked by allocation tests.

## Skins

| Pair | Light | Dark |
| --- | --- | --- |
| Text on background, panel | 16.8, 18.3:1 | 16.3, 14.3:1 |
| Text on control, focused control | 14.8, 12.8:1 | 11.9, 9.1:1 |
| Text on accent | 7.9:1 | 10.2:1 |
| Accent mark on control, focused control, track | 6.3, 5.5, 7.2:1 | 7.1, 5.4, 9.8:1 |
| Focus ring on background, panel | 4.4, 4.8:1 | 12.5, 10.9:1 |

Ratios are WCAG 2.2. APCA puts text on the surfaces at Lc 82 to 105 in both Skins, and text on the accent at 92 (Light) and 69 (Dark). The test output lists every pair. The High Contrast Skin ([ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md)) is not built: at 7:1 it would add pure black and white and thicker focus rings, which waits on the gallery.

## Splash and Credits

- `UseImGui()` shows the splash; `UiOptions.BrutalSplashPermission` names the written permission that leaves it out. `UseRendering()` without `UseImGui()` fails `Build()`, naming both. `Ui.IsSplashShowing` is true until it ends. Screens shown meanwhile wait, and gameplay should wait too.
- The logo is the Dark or Light variant that stands out from the Skin's background. It is half the window wide, at most 40% of its height, and centred on the background. A worker decodes it and box-filters it to the size it shows at, once the window has a size. When the window grows past the texture or shrinks to under half of it, as on a fullscreen switch, a worker scales it again and the new texture replaces the old. Each texture is an ImGui user texture, destroyed once no Frame in flight samples it.
- Timing: 0.25 s fade in, 2.5 s hold, 0.25 s fade out. Presses in the first 1.5 s of the hold do nothing, so a player mashing Confirm at launch still sees it. A Frame's step counts at most 0.1 s, so a hitch can't eat the hold.
- `CreditsScreen` shows BRUTAL's `NOTICE.txt` (License 2.1), then a `List` of entries. Confirm opens an entry: its licence, copyright and source, then its licence texts in a `LongText`.
- `LongText` fills the rest of the column but one row, which the entry's Back button uses: the mouse has no Back of its own, so every kit Screen draws one. It is one control. Up and down scroll it by a line, the right stick and Page Up and Page Down by a page, and the wheel scrolls it too. At the top or the end, up and down move focus instead. Text is wrapped once per text, Skin and scale, and only lines in view are drawn.

## HDR calibration

`HdrCalibrationScreen` sets peak, then paper white, through `Renderer.Settings`, live. Peak is judged against a `CalibrationPattern` the final pass draws in a block the kit reserves (an inner square at the setting on 10,000 nits), paper white against the UI itself. Ranges, order and the SDR text follow [research/hdr-calibration.md](../research/hdr-calibration.md). The game saves the settings file when the player leaves Settings.

## Tests

- `UiKitTests` drive headless ImGui with the fake platform and a fake Xbox pad. The focus graph test walks every control by pad and by arrow keys from the default focus, and hovers each with the mouse. Further tests cover Back restoring focus, the destructive dialog, the Active Device and cursor, the game's cursor with no Screen shown, side input on slider, dropdown and tabs, zero bytes per menu Frame with a popup open and a prompt that reads an Action, and Skin changes baking text in one Frame, a 4K title over 128 px included. Others cover a rebinding row by pad, keys and click (a conflict swaps, Escape and Start cancel without a Back), an area with more rows than it shows, a slider left open, let go of and brought back, the settings coming back in the next run, and the `--point` and `--expect-focus` steps.
- `SplashTests` check that a press during the hold is ignored and one after it skips, by key, pad and click. They check the logo keeps its aspect and is never drawn larger than its texture, that most of it reaches 3:1 on each Skin, that a splash Frame allocates nothing, and that the splash ends near 3 s and frees its texture. One test starts with a window of no size and then goes to 4K, and checks that the logo waits, is scaled again rather than magnified, and frees both textures. Another checks that `Build()` fails with rendering but no splash. `CreditsTests` load the test's own `notices/` and scroll an entry's texts to the end by pad, keys and wheel.
- `SkinTests` check contrast for every pair the kit draws and body text height at three window sizes, at a desk and with a pad.
- `GlyphTests` check the family per pad type, override and Active Device, the Glyph each family shows per marker with and without the swap, and prompts after a layout change and a rebind.
- Benches: `Ui.Menu` (one menu Frame, popups closed), `Ui.Prompts` (four cached prompts), `Ui.SkinLoad` (a new context, font load and pre-warm) and `Ui.NewContext` (its baseline).

## Open questions

- Should a loose `engine/fonts/notosans-regular.ttf` override the font through the Asset library? `SkinFont.Default` reads the embedded file directly today.
- Does a grid layout (two columns) need its own focus rules? Every control is a full-width row for now, and the research says grids should not wrap.
- The High Contrast Skin, and whether to gate APCA.
