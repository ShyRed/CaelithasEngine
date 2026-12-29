# Platform

Status: windows, displays, keyboard, mouse, gamepads, key labels and text input are built on SDL3 (M1 slice 4); microphones, clipboard and file dialogs wait for later milestones · Package: `CaelithasEngine.Platform`

The one seam between the engine and the operating system: windows, displays and input devices. Split out of [ui-and-input.md](ui-and-input.md), which keeps Actions, Glyphs and the UI kit. Library choice: [ADR 0020](../adr/0020-sdl3-for-platform.md). SDL3 behaviour per OS, with sources: [SDL3 platform research](../research/sdl3-platform.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Seam | `IPlatform` and `IWindow`, with one SDL3 adapter and `FakePlatform` | Tests and tools run without a window; the adapter stays swappable |
| Entry | `builder.UseClient(maps).UsePlatform()`; `UsePlatform(platform)` takes a fake | The Platform is a client Feature (`ProcessRoles.Client`) and needs the Frame |
| Polling | `IPlatform` is an `IDeviceEventSource`: the client polls it at the start of every Frame, on the main thread | SDL3 wants its events pumped on the thread that made the windows |
| Input | Keyboard, mouse and pads become `DeviceEvent`s for Actions; nothing else reads devices | Gameplay code reads Actions, never devices |
| Changes | Window and platform changes are flags for the last poll, read by whoever cares | No callbacks into game code from inside the poll |
| Allocation | `Poll` allocates nothing | It runs every Frame |
| Focus loss | The adapter sends one `FocusLost`; Actions release every held input | SDL releases keys, but not mouse buttons, and pads fall silent |
| Scripted Runs | Deaf: the machine's devices reach nothing, and the window opens without the focus | Several runs share a machine somebody works at; a cursor over a window must not turn its camera |
| Key labels | Cached per layout; rebuilt on start, on a layout change and on the first focus gain, and each of the last two reports `PlatformChanges.KeyLabels` | SDL sends no event for the initial keymap |
| Units | `Size` in window units, `PixelSize` for the swapchain, `DisplayScale` for UI | Window units are pixels on Windows and X11 but points on Wayland |
| Testing | One contract suite: the fake in PR CI, SDL3 in the nightly `Gpu` job | Both platforms behave the same, and the fake never drifts |

## Polling and the Frame

`UsePlatform()` adds the platform as one of the client's device event sources, polled before any Action updates, so Frame `N`'s Actions see everything that happened before Frame `N` began. Sources are polled in the order Features added them ([app-host.md](app-host.md#the-client-and-the-frame)). A poll resets every window's `Changes` and text, drains SDL's queue and translates each event. Key repeats are dropped, because Actions do their own repeat for held directions. Natural (flipped) scrolling is undone, so a positive wheel value always means away from the player. When the OS asks to quit, or the last window closes, `IsQuitRequested` turns on and the Platform Feature requests a stop.

`FakePlatform` queues each injected input and applies it in the next poll, as the OS does. So a test that presses and polls sees what a player would.

## Deaf in a Scripted Run

A cursor over a run's window once turned the camera of the runs that take our pictures, clips and timings, unseen (2026-12-29). So during a [Scripted Run](scripted-runs.md) the platform is deaf (`IPlatform.IsDeaf`), for every game and by default: a switch to ask for it would be forgotten in one of a hundred commands. `--input live` gives the devices back.

- **What it leaves out:** keys, mouse, wheel, text and pads, connected pads included, so Glyphs don't depend on what is plugged in. No window has the mouse over it, and none holds it.
- **Focus:** no `FocusLost`, which would let go of a run's own `--hold`, and `IsFocused` stays true, so a game that pauses without focus goes on.
- **What still works:** closing the window, which ends the run, and resizing, minimising, display changes and key labels.
- **Why in the adapters** and not where the client polls: the UI kit reads the cursor, the focus and the text from the window itself. The run's own input is a second source, `ScriptedInput`, so it never passes here.
- **Tests:** a project sets the `RuntimeHostConfigurationOption` `CaelithasEngine.DeviceInput` to `false`, as ours do (`tests/Directory.Build.props`), and its windows are deaf without steps too. A platform passed in, such as `FakePlatform`, ignores it.

**Its window opens without the focus** (`SDL_HINT_WINDOW_ACTIVATE_WHEN_SHOWN`, set for that one call). Which arguments are steps is known for certain only when every Feature has started, and the main window is made before. So `ScriptedRun.IsDeaf` answers early from the steps added so far. Core's own are always among them, and every run that ends by itself has one: `--quit`, `--timeout`, `--wait` or `--press`. What a command line without any of them does depends on where its steps come from. Steps of a Feature that starts before the Platform count, such as the sample's `--measure`. Those of a later one don't, such as Rendering's `--screenshot` and the UI kit's `--expect-focus`: with nothing else beside them the window still takes the focus as it opens, and the run is deaf all the same. Such a run doesn't end by itself, so somebody is watching it. Not done instead: showing the window at the first poll, when all is known, as a player's window would come seconds later.

**On Windows it opens below all other windows** (`WindowsStacking`), so it covers no game and no work; the taskbar brings it up. Pictures and clips come from the renderer's own readback, so they don't depend on it. SDL has no call that lowers a window, so on Linux the window lies where the desktop puts it.

Somebody who clicks on a run's window gives it the focus themselves, which changes nothing in the run. Minimising it does, as nothing is drawn then.

## Windows and displays

Windows are created with `SDL_WINDOW_VULKAN` and `SDL_WINDOW_HIGH_PIXEL_DENSITY`. Without the second flag Wayland renders at scale 1 and the compositor stretches the result. The swapchain follows `PixelSize`, and the UI scales by `DisplayScale`, which SDL updates when the window moves or the player changes the OS scale.

A window's `Size` is exact by default, so tests and measuring runs get the pixels they ask for. `WindowOptions.IsScaledToDisplay` reads it as the size at 100% instead, for a player's window: on Windows, where window units are pixels, 1280 × 720 opens at 1920 × 1080 at 150%, or at the largest size of the same shape that fits the display's free area with the window's borders. The adapter applies it once, while the window is still hidden. A higher scale therefore also means more pixels to draw: 2.25 times as many at 150%. Linux keeps the size.

`DisplayInfo` holds size, refresh rate, content scale, HDR state, paper white and peak. The adapter re-reads it only when it may have changed: on a display, scale or HDR event, and on focus gain, because Windows sends no event when the SDR brightness slider moves. `WindowChanges.DisplayChanged` is set only when a value really changed, and that flag is the renderer's trigger to re-read paper white and recreate the swapchain ([hdr-output.md](hdr-output.md#fallback-and-change)).

- **Windows:** paper white, peak and HDR state come from DisplayConfig and DXGI through `LibraryImport`, the sources in [hdr-output.md](hdr-output.md#paper-white-and-peak). They are read from the window's monitor handle.
- **Linux:** HDR state is SDL3's window HDR property. Paper white and peak come from `PlatformSettings` (`DefaultPaperWhiteNits` 203, `DefaultPeakNits` 1000), because no portable source exists. Peak is never below paper white.

The Rendering Feature opens the main window through `IPlatform.CreateWindow` at start, then asks the window for its Vulkan surface (`IWindow.CreateVulkanSurface`) and the platform for the instance extensions it needs (`IPlatform.VulkanInstanceExtensions`). Handles cross as plain `nint`, so Platform stays free of Vulkan types. The renderer owns the surface and destroys it before the window. `FakePlatform` has no surfaces, so tests that render use SDL3 and carry the `Gpu` trait.

## Devices

- **Keys** are physical positions (`Key`, W3C `code` names), so WASD stays under the left hand on AZERTY. `KeyLabel(key)` names the key in the player's layout, such as "A" for `Key.Q` on AZERTY, for keycap Glyphs and rebinding screens. Labels come from SDL's keymap at modifier level 0, falling back to the scancode name, then to the `Key` name, so a label is never empty. `PlatformChanges.KeyLabels` tells the UI to redraw keycaps.
- **Mouse** movement is a delta per event plus `IWindow.MousePosition` in window coordinates. SDL buttons 1 to 5 map to Left, Middle, Right, Back and Forward.
- **Pads** take the lowest free number, 0 to 7, and keep it until they disconnect. A ninth pad waits and takes the first number that frees. SDL3 names the type (`PadType`, from the controller database and Steam), which picks the Glyph family. Sticks are y up in -1 to 1. Triggers are 0 to 1. `PlatformChanges.Pads` marks a connect or disconnect.
- **Focus loss** sends `DeviceEvent.FocusLost` once, and `PlayerInput` releases everything held. On refocus a key still held is not pressed again, except modifiers on X11 and Wayland, which SDL reports as new presses.

## Text input

`IWindow.StartTextInput(area)` turns text input on and places the input method's candidate window beside the caret. `area` is in window coordinates, and calling it again moves the caret. `IWindow.Text` is the UTF-8 typed during the last poll, and it stays empty while text input is off. Start text input only while a text field has focus: on some systems it shows an on-screen keyboard, and an input method may swallow key presses. The composition string (`SDL_EVENT_TEXT_EDITING`) waits for the UI kit's text field.

## Testing

`PlatformContract` is an abstract xUnit class, and each platform derives from it with a driver that does what a player and the OS do. The SDL3 driver pushes real SDL events and attaches SDL virtual gamepads with real vendor and product ids, so SDL's controller database and the adapter's translation both run. That needs a display, so it carries the `Gpu` trait and runs in the nightly Xvfb job. The same suite checks that a Frame of input allocates nothing.

`ScriptedInput`, the scripted device event source for Scripted Runs and tests, lives in `Core` (`CaelithasEngine.Core.Actions`), not here. It needs no OS, and `TestHost` and headless tools can then script input without depending on a client package.

## Open questions

- Several windows with focus: events carry no window today, so every window's input reaches the one Local Player.
- Wayland: whether the keymap always arrives before the first focus gain is unconfirmed; the focus-gain rebuild covers it.
- Windows HDR values are read but unverified on an HDR display.

## Sources

[ADR 0020](../adr/0020-sdl3-for-platform.md), [SDL3 platform research](../research/sdl3-platform.md), [input and Actions research](../research/input-and-actions.md), [hdr-output.md](hdr-output.md), [ui-and-input.md](ui-and-input.md).
