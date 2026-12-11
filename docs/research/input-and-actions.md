# Input, Actions, rebinding and Glyphs research (CaelithasEngine)

Date: 2026-12-11. Legend: [V] = fetched and checked this session; [M] = from memory, re-verify.

Scope: M1 slices Actions, Platform and Glyphs ([ui-and-input.md](../design/ui-and-input.md), [ADR 0014](../adr/0014-glfw-first-for-platform.md)).

## 1. Action mapping models in other engines

### Findings
- Unity: Actions live in Action Maps; Control Schemes plus a binding mask pick the active Bindings. Overrides are non-destructive and save as JSON. One control drives a Button or Value Action at a time (the most actuated). Shortcut conflicts (B versus Shift+B) resolve by "complexity"; the first Binding that changes the phase consumes the input. Composites must be stateless. [V] https://docs.unity3d.com/Packages/com.unity.inputsystem@1.8/manual/ActionBindings.html
- Unity Player Input pairs a player with devices and a scheme; no two players share a device by default; device lost and regained events exist. [V] https://docs.unity3d.com/Packages/com.unity.inputsystem@1.8/manual/PlayerInput.html
- Unreal: Actions sit in Input Mapping Contexts; priority is set when a context is added, and the highest priority wins for the same Action. Modifiers (dead zone, negate, swizzle) and Triggers (hold, tap, blocker) hang on each mapping, not the Action. [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/enhanced-input-in-unreal-engine Per-Action consume flag: [M].
- Godot: named actions, one dead zone per action (default 0.2 in `add_action`); matching ignores extra modifiers unless `exact_match`. [V] https://docs.godotengine.org/en/stable/classes/class_inputmap.html

### Recommendation
- Our stack matches Unreal's priority list but is deterministic by order. Keep it.
- Axis chain on the Binding (Unreal), not the Action (Godot): a stick and keys feeding one Action need different chains.
- Each Map says whether it blocks maps below (menus) or passes unclaimed inputs on. Within a Map, Bindings with modifiers win and consume.
- Composites (WASD to 2D) are stateless; no Interactions in M1. Several Bindings on one Action: largest magnitude wins.

### Gotchas
- Godot's modifier-ignoring default makes Ctrl+W fire `move_up`; match modifiers exactly.
- Unity rebinding operations need `Dispose()`; ours must pool state, no allocation.

## 2. Dead zones

### Findings
- Unity: Stick Deadzone uses vector magnitude, Axis Deadzone each axis; the page gives no defaults (project defaults 0.125 and 0.925 [M]). [V] https://docs.unity3d.com/Packages/com.unity.inputsystem@1.8/manual/Processors.html
- Microsoft XInput: stick constants 7849 and 8689 of 32767 (0.24, 0.27), trigger 30 of 255 (0.12). Its sample uses a circular zone, rescales the rest to 0..1, suggests cubing for fine control, and warns that units vary, so test several pads. [V] https://learn.microsoft.com/en-us/windows/win32/xinput/getting-started-with-xinput
- Godot default 0.2. [V] InputMap page.

### Recommendation
- Keep a radial inner zone with rescale. Axial only for single axes (triggers, wheel).
- 0.15 is low next to Microsoft and Godot. Default sticks to 0.2, expose a setting. Keep 0.95 outer (worn sticks never reach 1.0; no primary source for 0.95, Unity's 0.925 is close) and clamp magnitude to 1.
- Triggers: 0.1, and as a button press at 0.5 with release at 0.4.
- Curves: linear default, `Squared` and `Cubic` presets. Mouse: no dead zone, no frame-time scaling.

### Gotchas
- Order: dead zone, curve, scale, invert. The property test: output monotonic in input, never above 1.

## 3. Device layer and keyboard names

### Findings
- GLFW: `glfwGetGamepadState` (15 buttons, 6 axes), SDL_GameControllerDB mappings built in and updatable (`glfwUpdateGamepadMappings`), hot plug callback. The guide documents no rumble, sensors, type detection or dead zones. [V] https://www.glfw.org/docs/latest/input_guide.html
- SDL3: `SDL_GetGamepadType`, button labels, rumble, trigger rumble, sensors, touchpads, mapping file loading, hot plug events (some platforms require it for certification). [V] https://wiki.libsdl.org/SDL3/CategoryGamepad Types: Xbox 360, Xbox One, PS3, PS4, PS5, Switch Pro, Joy-Cons, GameCube, Steam. [V] https://wiki.libsdl.org/SDL3/SDL_GamepadType
- SDL detects type from vendor and product ID tables plus an override hint, not names. [V] https://github.com/libsdl-org/SDL/blob/main/src/joystick/controller_type.c
- SDL_GameControllerDB: zlib licence, SDL2 and SDL3, Xbox layout as target. [V] https://github.com/mdqinc/SDL_GameControllerDB
- SDL says to call `SteamAPI_InitEx()` before `SDL_Init` in Steam games. [V] CategoryGamepad. Further Steam Input interplay: [M].
- Microsoft GameInput: unified keyboard, mouse, pad, haptics; Windows only, NuGet, Windows 10 19H1+. [V] https://learn.microsoft.com/en-us/gaming/gdk/_content/gc/input/overviews/input-overview Not cross-platform: not an M1 topic.
- Keys: GLFW scancodes are physical and stable on one machine; `glfwGetKeyName` gives the layout name of printable keys. [V] input guide. SDL advice: scancodes for controls (WASD stays physical on AZERTY), keycodes and `SDL_GetKeyName` for labels (empty string when nameless). [V] https://wiki.libsdl.org/SDL3/BestKeyboardPractices
- GLFW bugs: Wayland `glfwGetKeyName` can crash before a keymap arrives (issue 2899, open); scancode -1 or 256 can raise `GLFW_INVALID_VALUE` (2214); wrong X11 names on QWERTZ (1462, closed). [V via search] https://github.com/glfw/glfw/issues/2899

### Recommendation
- Store Bindings as physical keys through our own layout-neutral `Key` enum. `IPlatform.KeyLabel(Key)` is re-queried on focus gain, never cached across layouts, never called before a window exists, skips scancode -1, and falls back to our own names (Space, Enter, Shift).
- Under GLFW derive the pad family from `glfwGetJoystickGUID` (vendor and product IDs sit in the GUID bytes [M]), which matches SDL's table approach without name heuristics. Keep names as last resort plus the override.
- M1 does no rumble or gyro; the seam reserves them.

### Gotchas
- GLFW's built-in database lags SDL3; ship a refreshed mapping file with the zlib notice.
- GLFW on Windows treats Xbox 360 and One alike: fine for Glyphs.

## 4. Rebinding UX and storage

### Findings
- Unity `PerformInteractiveRebinding` takes the highest magnitude if several controls fire, and supports excluded controls, a cancel control and expected control type. It stores only overrides, and an empty override disables a Binding. [V] ActionBindings page.
- Unreal Player Mappable configs carry metadata for settings screens. [V] Enhanced Input page.

### Recommendation
- Listen: ignore stick deflection below 0.5, wait for release of the input that opened the listen, take the largest magnitude, offer a Cancel button and a timeout.
- Reserved: pause or back (Escape, pad Start) and OS keys. Reserve by Action role.
- Conflict: within one Map and family, offer "Swap with Jump?". Across Maps that never stack, allow.
- Storage: JSON differences `{action, family, slot, binding}` with a defaults version; removed Actions drop silently. Source-generated JSON.

### Gotchas
- "Unbound" differs from "no override".

## 5. Glyph family and art

### Findings
- SDL face buttons are positional; Xbox south, east, west, north are A, B, X, Y; Switch B, A, Y, X; PlayStation Cross, Circle, Square, Triangle; some regions swap confirm and cancel. [V] https://wiki.libsdl.org/SDL3/SDL_GamepadButton
- `SDL_GamepadButtonLabel` covers face buttons only; the docs leave other symbols to the game. [V] https://wiki.libsdl.org/SDL3/SDL_GamepadButtonLabel
- Steam Input: PNG (sized) and SVG glyphs per origin, style flags (Dark, SolidABXY, Knockout), `GetInputTypeForHandle`, `TranslateActionOrigin` for newer pads. Terms for redistributing the art are not public. [V] https://partner.steamgames.com/doc/api/ISteamInput
- No first-party doc on last-used-device switching; the rules below are practice [M].

### Recommendation
- Families as designed; under SDL map Joy-Con pair to Switch, Steam to Xbox-like. Face shapes follow position, so the Switch swap needs no case.
- Draw our own geometry: no logos, platform names or console colour schemes. Trademark status of console symbols: [M], get legal review before a console port.
- Switching, per Local Player: key, mouse button or mouse move over 8 px in a frame switches to keyboard+mouse; pad button or stick past 0.5 switches to pad; ignore axis noise below 0.3 and any switch within 300 ms of the last.
- Prompt cache keyed (string, family, language); invalidate on family change.

### Gotchas
- Unknown pad falls back to Xbox shapes, never blank. Steam Input virtual pads look like Xbox pads.

## 6. Injecting input

### Findings
- `SDL_AttachVirtualJoystick` makes a hardware-free joystick driven by `SDL_SetJoystickVirtualAxis` and `..Button`; SDL 3.2.0+. [V] https://wiki.libsdl.org/SDL3/SDL_AttachVirtualJoystick
- GLFW has no synthetic input.

### Recommendation
- Inject at our seam: `FakePlatform` and `ScriptedInputSource` emit the same event structs as the real adapter, so Actions, focus and Glyph paths are covered without a window.
- Record and replay: store the per-Frame event stream (frame index, events) and feed it back through the seam.
- SDL virtual joysticks only for a nightly test of the SDL adapter.

### Gotchas
- No OS-level synthetic input (SendInput, xdotool) in CI: it needs focus.

## 7. Focus loss, held keys, text input

### Findings
- GLFW: `glfwSetWindowFocusCallback`, `GLFW_FOCUSED`; the docs do not promise key releases on focus loss. [V] https://www.glfw.org/docs/latest/window_guide.html Text comes from a separate char callback (UTF-32), following layout and dead keys. [V] input guide.
- SDL: text events only after `SDL_StartTextInput`; this may open an IME or on-screen keyboard and swallow key events; `SDL_SetTextInputArea` places IME popups. [V] https://wiki.libsdl.org/SDL3/SDL_StartTextInput

### Recommendation
- On focus loss the Actions layer releases every held input and zeroes axes itself, and drops later unmatched releases.
- Text is its own Platform stream. A focused text field pushes a `TextEntry` Map blocking keyboard Bindings, so a typed key never also fires an Action.

### Gotchas
- IME composition has no key events; the UI must draw it. Out of M1, keep a hook.

## ADR 0014

Evidence favours SDL3 for pad features (type, rumble, sensors, labels, virtual joysticks); GLFW lacks them in its docs but can derive family from the GUID, and our seam carries injection. Keys, focus and text are comparable, with known GLFW Wayland and X11 name bugs. GLFW first holds for M1's menu sample; the spike must measure GUID-based family accuracy, backend cost and IME.

## Consequences for M1

- [ui-and-input.md](../design/ui-and-input.md): stick inner dead zone 0.2, trigger 0.1 (or record why not); add Map blocking rules, switching hysteresis, the `TextEntry` Map and GUID-based family detection.
- Plan slice 2 (Actions): property test for the chain, focus-loss test, listen rules, physical-key storage, versioned differences. Slice 4 (Platform): `KeyLabel`, GUID read, `FakePlatform`, `ScriptedInputSource`, text stream. Slice 10 (Glyphs): own shapes, no logos.
- No ADR change; ADR 0014 stays `proposed` until the spike.
- Open: `glfwGetJoystickGUID` byte layout per platform; Joy-Con pair under GLFW; Steam Input hints; GLFW focus-loss releases per platform; Wayland and X11 label accuracy; Valve glyph terms; legal review of console-style symbols.
