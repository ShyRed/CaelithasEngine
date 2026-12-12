# Input, Actions, rebinding and Glyphs research (CaelithasEngine)

Date: 2026-12-11. Legend: [V] = fetched and checked this session; [M] = from memory, re-verify. Bases: `SDL:` = https://github.com/libsdl-org/SDL/blob/15facbae3/, `GLFW:` = https://github.com/glfw/glfw/blob/3.4/, `WIKI:` = https://wiki.libsdl.org/SDL3/, `UNITY:` = https://docs.unity3d.com/Packages/com.unity.inputsystem@1.8/manual/.

Scope: M1 slices Actions, Platform, Glyphs ([ui-and-input.md](../design/ui-and-input.md), [ADR 0014](../adr/0014-glfw-first-for-platform.md)).

## 1. Action mapping models in other engines

### Findings
- Unity: Actions live in Action Maps; Control Schemes pick active Bindings. Overrides are non-destructive JSON. B versus Shift+B resolves by "complexity"; the first Binding that changes phase consumes the input, but only within one Map or asset: every enabled Map sees a shared control. [V] UNITY:ActionBindings.html
- Unreal: Actions sit in Input Mapping Contexts; for one key in several contexts the highest priority wins. Modifiers (dead zone, negate) and Triggers hang on each mapping. [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/enhanced-input-in-unreal-engine Per-Action `bConsumeInput` (default true) hides the key from lower contexts; ties are unordered. [V] Unreal source
- Godot: no maps; one dead zone per action (default 0.2); matching ignores extra modifiers unless `exact_match`. [V] https://docs.godotengine.org/en/stable/classes/class_inputmap.html `Input.is_action_pressed` polling ignores `set_input_as_handled()`. [V] https://docs.godotengine.org/en/stable/tutorials/inputs/inputevent.html

### Recommendation
- A context stack ordered by position, so no ties. The top Map claims what it binds from the Maps below (Unreal's default) and says whether the rest passes on, stops (menus) or only keys stop (`TextEntry`). Polling goes through the stack too, unlike Godot's.
- Axis chain on the Binding (Unreal): a stick and keys on one Action need different chains. Composites (WASD) are stateless; several Bindings: largest magnitude.

### Gotchas
- Godot's default makes Ctrl+W fire `move_up`; match modifiers exactly. Unity rebinding needs `Dispose()`; ours pools.

## 2. Dead zones

### Findings
- Unity: Stick Deadzone uses magnitude, Axis Deadzone each axis. [V] UNITY:Processors.html
- Microsoft XInput: stick constants 7849 and 8689 of 32767 (0.24, 0.27), trigger 30 of 255 (0.12); circular zone, rescale, cubing suggested, units vary. [V] https://learn.microsoft.com/en-us/windows/win32/xinput/getting-started-with-xinput

### Recommendation
- Radial inner zone with rescale; axial only for single axes.
- Sticks 0.2 (0.15 is low), a setting. Outer 0.95 (no primary source), magnitude clamped to 1.
- Triggers 0.1; as a button press 0.5, release 0.4.
- Curves: linear default, `Squared` and `Cubic` presets. Mouse: no dead zone or frame-time scaling.

### Gotchas
- Order: dead zone, curve, scale, invert; output monotonic, never above 1.

## 3. Device layer and keyboard names

### Findings
- GLFW: `glfwGetGamepadState` (15 buttons, 6 axes), built-in updatable SDL_GameControllerDB mappings, hot plug; no rumble, sensors or type documented. [V] https://www.glfw.org/docs/latest/input_guide.html
- SDL3: `SDL_GetGamepadType`, button labels, rumble, trigger rumble, sensors, touchpads, mapping files, hot plug. [V] WIKI:CategoryGamepad Type comes from VID/PID tables plus an override hint; names only for oddities (Joy-Con grips). [V] SDL:src/joystick/controller_type.c, SDL:src/joystick/SDL_joystick.c#L4170-L4190
- SDL: call `SteamAPI_InitEx()` before `SDL_Init`. [V] SDL:include/SDL3/SDL_gamepad.h#L51-L52
- Steam Input without its API: the overlay hooks XInput, DirectInput, RawInput and Windows.Gaming.Input and injects an emulated Xbox pad (a driver on Linux and macOS). Real type: `GetControllerForGamepadIndex(slot)` (0 = plain Xbox pad), then `GetInputTypeForHandle`. [V] https://partner.steamgames.com/doc/features/steam_controller/steam_input_gamepad_emulation_bestpractices
- SDL3 drops the virtual pad (VID 28DE PID 11FF; macOS 045E:028E v0) unless env `SDL_GAMECONTROLLER_ALLOW_STEAM_VIRTUAL_GAMEPAD` is true (Steam sets it [M]). [V] SDL:src/joystick/SDL_gamepad.c#L3317-L3331 Steam also passes env `SteamVirtualGamepadInfo`, a file per slot (name, VID, PID, `type`, handle). [V] SDL:src/joystick/SDL_steam_virtual_gamepad.c#L125-L245 Then `SDL_GetGamepadType` and `SDL_GetRealGamepadTypeForID` return Steam's `type` (the real pad), while `SDL_GetRealGamepadType` on an open pad reads only the GUID. [V] SDL:src/joystick/SDL_gamepad.c#L3195-L3209, #L3925-L3950 `SDL_GetGamepadSteamHandle` gives the `InputHandle_t`. [V] SDL:include/SDL3/SDL_gamepad.h#L1034 Steam Input off: the real VID/PID. Not run on live Steam.
- Hints: `SDL_GAMECONTROLLER_IGNORE_DEVICES` and `_EXCEPT` (VID/PID lists), `SDL_GAMECONTROLLERTYPE` (override). [V] SDL:include/SDL3/SDL_hints.h#L1102-L1138 GLFW under Steam Input sees a plain XInput pad (GUID below); real type needs Steamworks.
- GLFW's GUID is "the format introduced in SDL 2.0.5"; mappings match by exact string. [V] GLFW:include/GLFW/glfw3.h#L5655-L5662, GLFW:src/input.c#L70-L78 SDL's layout: 16-bit words bus, CRC, vendor, 0, product, 0, version, then driver bytes. [V] SDL:src/joystick/SDL_joystick.c#L3987-L4015 GLFW writes (hex chars 8-11 vendor, 16-19 product, little-endian):
  - Linux: evdev bus, 0, vendor, 0, product, 0, version, 0; any of the three IDs 0 gives name bytes. [V] GLFW:src/linux_joystick.c#L171-L190
  - Windows DirectInput: `03000000`, vendor, `0000`, product, zeros. Bus is always 03 (Bluetooth too), no version; without `PIDVID` in the product GUID, `05000000` plus name bytes. [V] GLFW:src/win32_joystick.c#L452-L467
  - Windows XInput: `78696e707574` ("xinput"), sub-type byte, zeros. No VID/PID; DirectInput skips XInput devices. [V] GLFW:src/win32_joystick.c#L367, #L526
  - Its database lists Windows DualSense `030000004c050000e60c000000000000` and Switch Pro `030000007e0500000920000000000000`. [V] GLFW:src/mappings.h#L280, #L317
- Keys: GLFW scancodes are physical and stable on one machine; `glfwGetKeyName` names printable keys per layout. [V] input guide. SDL: scancodes for controls (WASD stays physical), keycodes and `SDL_GetKeyName` for labels. [V] WIKI:BestKeyboardPractices
- GLFW bugs: Wayland `glfwGetKeyName` can crash before a keymap arrives (2899, open); scancode -1 or 256 can raise `GLFW_INVALID_VALUE` (2214); wrong X11 QWERTZ names (1462, closed). [V] https://github.com/glfw/glfw/issues/2899

### Recommendation
- Store Bindings as physical keys via our layout-neutral `Key` enum. `IPlatform.KeyLabel(Key)` is re-queried on focus gain, never cached across layouts or called before a window exists, skips scancode -1, and falls back to our own names (Space, Enter, Shift).
- Derive the pad family from SDL3's `SDL_GetGamepadType`, which goes through SDL's VID/PID table. Under Steam Input SDL3 reports Steam's real type when `SteamAPI_InitEx` runs before `SDL_Init`.
- M1 does no rumble or gyro; the seam reserves them.

### Gotchas
- A pad missing from SDL3's built-in mappings can be added from SDL_GameControllerDB (zlib, ship its notice [V] https://github.com/mdqinc/SDL_GameControllerDB) through `SDL_AddGamepadMappingsFromFile`.

## 4. Rebinding UX and storage

### Findings
- Unity `PerformInteractiveRebinding` takes the highest magnitude, with excluded controls and a cancel control; it stores only overrides, and an empty one disables a Binding. [V] ActionBindings page.

### Recommendation
- Listen: ignore stick deflection below 0.5, wait for release of the opening input, take the largest magnitude, offer Cancel and a timeout. Reserved by role: pause or back (Escape, pad Start), OS keys.
- Conflict: within one Map and family offer "Swap with Jump?"; across Maps that never stack, allow.
- Storage: JSON differences `{action, family, slot, binding}` with a defaults version; removed Actions drop silently. Source-generated JSON.

### Gotchas
- "Unbound" differs from "no override".

## 5. Glyph family and art

### Findings
- SDL face buttons are positional: south, east, west, north are A, B, X, Y (Xbox), B, A, Y, X (Switch), Cross, Circle, Square, Triangle (PlayStation); some regions swap confirm and cancel. [V] WIKI:SDL_GamepadButton
- `SDL_GamepadButtonLabel` covers face buttons only. [V] WIKI:SDL_GamepadButtonLabel
- Steam Input: PNG and SVG glyphs per origin, style flags, `GetInputTypeForHandle`, `TranslateActionOrigin` for newer pads. Art redistribution terms are not public. [V] https://partner.steamgames.com/doc/api/ISteamInput
- No first-party doc on last-used-device switching; the rules below are practice [M].

### Recommendation
- Families as designed; under SDL map Joy-Con pair to Switch. Face shapes follow position, so the Switch swap needs no case.
- Joy-Cons: SDL3 merges a left and right one into one `SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR` pad (hint `SDL_JOYSTICK_HIDAPI_COMBINE_JOY_CONS`, default on; no transport check). [V] SDL:include/SDL3/SDL_hints.h#L1740-L1754, SDL:src/joystick/hidapi/SDL_hidapijoystick.c#L1057-L1110 GLFW sees two joysticks with separate half-pad mappings, no pairing. [V] GLFW:src/mappings.h#L224-L227 Treat each as Switch family. Bluetooth pairing: not measured.
- Draw our own geometry: no logos, platform names or console colours. Symbol trademarks and SDL3's face labels per pad type are researched in [glyphs.md](glyphs.md); legal review before a console port.
- Switching, per Local Player: key, mouse button or mouse move over 8 px per frame goes to keyboard+mouse; pad button or stick past 0.5 to pad; ignore noise below 0.3 and switches within 300 ms.
- Prompt cache keyed (string, family, language); drop on family change. As built (slice 10, [glyphs.md](glyphs.md)): keyed by text, family and swap setting, where the translated text stands for the language. A family change keeps the other family's entries, a layout change clears the cache, and a rebind rebuilds the prompts that read the old Binding.

### Gotchas
- Unknown pad falls back to Xbox shapes, never blank. Steam's virtual pad looks Xbox: take the family from Steam's real type.

## 6. Injecting input

### Findings
- `SDL_AttachVirtualJoystick` makes a hardware-free joystick (`SDL_SetJoystickVirtualAxis`); 3.2.0+. [V] WIKI:SDL_AttachVirtualJoystick GLFW has no synthetic input.

### Recommendation
- Inject at our seam: `FakePlatform` and `ScriptedInputSource` emit the real adapter's event structs, so Actions, focus and Glyphs run without a window; record and replay the per-Frame event stream through it. SDL virtual joysticks only for a nightly SDL adapter test.

Gotcha: no OS-level synthetic input (SendInput, xdotool) in CI; it needs focus.

## 7. Focus loss, held keys, text input

### Findings
- GLFW: focus callback and `GLFW_FOCUSED`; docs promise no releases, but the source releases every pressed key and mouse button after the callback (joysticks: nothing). [V] https://www.glfw.org/docs/latest/window_guide.html, GLFW:src/window.c#L43-L70 Text comes from a separate UTF-32 char callback following layout and dead keys. [V] input guide.
- SDL: text events only after `SDL_StartTextInput`, which may open an IME or on-screen keyboard and swallow key events; `SDL_SetTextInputArea` places IME popups (per-OS: [imgui-backends.md](imgui-backends.md)). [V] WIKI:SDL_StartTextInput
- SDL3 per OS (slice 4): key-ups for held keys before `FOCUS_LOST` everywhere, mouse buttons never released, pads silent in the background. Sources: [sdl3-platform.md](sdl3-platform.md#2-held-input-on-focus-loss). [V]

### Recommendation
- On focus loss the Actions layer releases every held input and zeroes axes itself (pads, SDL), and drops later unmatched releases.
- Text is its own Platform stream; a focused text field pushes a `TextEntry` Map blocking keyboard Bindings, so typing never fires an Action.

### Gotchas
- IME composition has no key events; the UI draws it. Out of M1, keep a hook.

## 8. Repeat for held directions

### Findings
- Dear ImGui: `KeyRepeatDelay` 0.275 s, `KeyRepeatRate` 0.050 s; nav scales them to about 0.2 s and 0.04 s. [V] ocornut/imgui `imgui.cpp`
- Unity `InputSystemUIInputModule`: `moveRepeatDelay` 0.5 s, `moveRepeatRate` 0.1 s. [V] Unity-Technologies/InputSystem
- Windows key delay 250 ms to 1 s, rate 2.5 to 30/s. [V] https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow No joypad echo in Godot [V]; XAG gives no numbers [V].

### Recommendation
- Our own repeat for pad, stick and keys: 0.4 s delay, 0.1 s interval, between ImGui and Unity; same on every device, testable with fake time. A release, focus loss or change of owning Map restarts it.

## ADR 0014

SDL3 wins on pad features (type, rumble, sensors, Steam's real type, Joy-Con pairs, HDR, IME area); GLFW derives family from the GUID. The spike chose SDL3 ([ADR 0020](../adr/0020-sdl3-for-platform.md)).

## Consequences for M1

- [ui-and-input.md](../design/ui-and-input.md): stick dead zone 0.2, trigger 0.1; add Map blocking rules, switching hysteresis, the `TextEntry` Map and GUID-based family detection.
- Slice 2 (Actions): chain property test, focus-loss test, listen rules, physical keys, versioned differences. Slice 4 (Platform): `KeyLabel`, GUID parse, fakes, text stream. Slice 10 (Glyphs): own shapes.
- ADR 0014 is superseded by ADR 0020 (slice 1a).
- Open: does live Steam write `type` and set the allow env (spike); Joy-Con pairs over Bluetooth, and Joy-Cons under Windows DirectInput; Wayland and X11 label accuracy; Valve glyph terms; legal review of symbols.
