# SDL3 platform research (CaelithasEngine)

Date: 2026-12-12. Scope: SDL `release-3.4.12`, the version BRUTAL's bindings ship. Legend: [V] = read in the SDL source, the SDL wiki or the Wayland protocol this session; [S] = seen by the M1 slice 4 contract tests on Windows; [M] = inferred, not run.

Source files were read through a summarising fetch tool, so function names and logic are reliable, but no line numbers are given: open the file and search for the function. Source links point at `https://github.com/libsdl-org/SDL/blob/release-3.4.12/`. Design decisions taken from this: [platform.md](../design/platform.md).

## 1. Key labels per keyboard layout

**Findings**
- `SDL_GetKeyFromScancode(scancode, SDL_KMOD_NONE, key_event: false)` is a plain keymap lookup; `true` also applies `SDL_HINT_KEYCODE_OPTIONS`, as key events do. A lookup miss falls back to SDL's default US table, so with no layout keymap labels are QWERTY. [V] [wiki](https://wiki.libsdl.org/SDL3/SDL_GetKeyFromScancode), `SDL_GetKeyFromScancode` in `src/events/SDL_keyboard.c`, `SDL_GetKeymapKeycode` in `src/events/SDL_keymap.c`
- `SDL_GetKeyName` gives UTF-8 and uppercases only a-z and code points above 0x7F, so a symbol on French Digit2 keeps its character. Keys without a name give `""`. The string comes from a per-thread cache, and the wiki says the function is not thread safe. [V] [wiki](https://wiki.libsdl.org/SDL3/SDL_GetKeyName), `SDL_GetPersistentString` in `src/SDL_utils.c`
- Windows builds keymaps per keyboard layout handle with `MapVirtualKey` and `ToUnicode`, and rebuilds on `WM_INPUTLANGCHANGE`. Dead keys are flushed, so they get no combining character. [V] `WIN_UpdateKeymap` in `src/video/windows/SDL_windowskeyboard.c`
- X11 builds one keymap per XKB group and rebuilds on `XkbMapNotify`, `XkbNewKeyboardNotify` and group changes. [V] `X11_UpdateKeymap` in `src/video/x11/SDL_x11keyboard.c`, `src/video/x11/SDL_x11events.c`
- Wayland compiles the compositor's xkb keymap when `wl_keyboard.keymap` arrives. The keymap installed during initialisation sends no `SDL_EVENT_KEYMAP_CHANGED`; later changes do. The protocol text does not say whether `keymap` comes before `enter`. [V] `keyboard_handle_keymap` in `src/video/wayland/SDL_waylandevents.c`, [wl_keyboard](https://wayland.app/protocols/wayland)

**Recommendation.** Cache labels, read at modifier level 0 with `key_event: false`, on the owner thread. Rebuild on start, on `SDL_EVENT_KEYMAP_CHANGED` and on the first focus gain. Fall back to `SDL_GetScancodeName` when the name is empty.

## 2. Held input on focus loss

**Findings**
- Losing focus ends in `SDL_SetKeyboardFocus(NULL)` on every OS. It calls `SDL_ResetKeyboard`, which sends a key-up for every held key, and then sends `SDL_EVENT_WINDOW_FOCUS_LOST`. [V] `src/events/SDL_keyboard.c`
- Windows also resets the keyboard on `WM_ENTERSIZEMOVE` and `WM_ENTERMENULOOP`, because no key-ups arrive during those modal loops. On refocus it syncs only the lock keys. [V] `WIN_UpdateFocus` in `src/video/windows/SDL_windowsevents.c`
- X11 and Wayland re-press only modifiers on focus gain. The Wayland protocol says clients should not turn the `enter` key list into presses. [V] `X11_ReconcileKeyboardState` in `src/video/x11/SDL_x11events.c`, `keyboard_handle_enter` in `src/video/wayland/SDL_waylandevents.c`, [wl_keyboard](https://wayland.app/protocols/wayland)
- Mouse buttons are not released: the release code in `SDL_ResetMouse` is under `#if 0`. Windows catches missed releases later with `GetAsyncKeyState`; Wayland releases on pointer leave. [V] `src/events/SDL_mouse.c`
- `SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS` defaults to `"0"`: pads send nothing while the app has no focus. [V] [wiki](https://wiki.libsdl.org/SDL3/SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS) A hidden, unfocused test window gets no virtual-pad button events until the hint is `"1"`. [S]

**Recommendation.** Release every held input on focus loss in the engine, not per device: keys are covered by SDL, but mouse buttons and pads are not.

## 3. DPI and scale changes

**Findings**
- Three quantities: window size, pixel size, and display scale (pixel density × content scale). Window size is in pixels on Windows and X11 and in points on Wayland and macOS. With `SDL_WINDOW_HIGH_PIXEL_DENSITY` the pixel size follows the display; without it, it equals the window size. A `SDL_EVENT_WINDOW_PIXEL_SIZE_CHANGED` comes on creation and on every resize. [V] [README-highdpi.md](https://github.com/libsdl-org/SDL/blob/release-3.4.12/docs/README-highdpi.md)
- `SDL_EVENT_WINDOW_DISPLAY_SCALE_CHANGED` fires when a window's computed scale changes; `SDL_EVENT_DISPLAY_CONTENT_SCALE_CHANGED` fires first for the display. [V] `SDL_CheckWindowDisplayScaleChanged` in `src/video/SDL_video.c`, [SDL_EventType](https://wiki.libsdl.org/SDL3/SDL_EventType)
- Windows: content scale is `GetDpiForMonitor` effective DPI / 96, and `WM_DPICHANGED` resizes the window. [V] `src/video/windows/SDL_windowsmodes.c`, `SDL_windowsevents.c`
- X11: one global scale, from the scaling hint, `Xft.dpi`, XSETTINGS, then `GDK_SCALE`. Whether a live change fires an event is unconfirmed. [V] `X11_GetGlobalContentScale` in `src/video/x11/SDL_x11modes.c`
- Wayland: `wp_fractional_scale_v1`, else `preferred_buffer_scale`. Without the high-density flag the scale stays 1. [V] `Wayland_HandlePreferredScaleChanged` in `src/video/wayland/SDL_waylandwindow.c`

**Recommendation.** Create windows with the high-density flag. Size the swapchain from pixel size and scale the UI by `SDL_GetWindowDisplayScale`, re-read on the scale and display events.

## 4. Text input and HDR events

- `SDL_StartTextInput` may show an on-screen keyboard (`SDL_HINT_ENABLE_SCREEN_KEYBOARD`, default `"auto"`: only without a physical keyboard) and an input method may swallow key presses. `SDL_SetTextInputArea` takes window coordinates and a caret offset. [V] [StartTextInput](https://wiki.libsdl.org/SDL3/SDL_StartTextInput), [SetTextInputArea](https://wiki.libsdl.org/SDL3/SDL_SetTextInputArea), [hint](https://wiki.libsdl.org/SDL3/SDL_HINT_ENABLE_SCREEN_KEYBOARD)
- `SDL_EVENT_WINDOW_HDR_STATE_CHANGED` fires when a display refresh finds a new headroom or SDR white level. On Windows that refresh follows `WM_DISPLAYCHANGE`; no branch for a plain HDR toggle or the SDR brightness slider was found. [V] `SDL_SetWindowHDRProperties` in `src/video/SDL_video.c`, `WIN_GetHDRProperties` in `src/video/windows/SDL_windowsmodes.c` So re-read display facts on focus gain too. [M]

## 5. Virtual gamepads for tests

- A virtual joystick of type gamepad maps its inputs to gamepad buttons and axes only through `button_mask` and `axis_mask`; with zero masks, buttons map to nothing. [S]
- A virtual trigger is a full-range axis (-32768 to 32767) that SDL maps to the gamepad's 0 to 32767, so "released" is -32768. [S]
- Within one poll SDL reports a pad's axis changes before its button changes, so a test asserts each input's own order only. [S]
- A real vendor and product id (Xbox 045e:0b12, DualSense 054c:0ce6, Switch Pro 057e:2009) gives the matching `SDL_GamepadType`. [S]
