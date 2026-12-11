# UI and input

Status: designed, nothing built yet · Packages: `CaelithasEngine.UI` (ImGui, UI kit, Skins), `CaelithasEngine.Platform` (windows, displays, devices), `CaelithasEngine.Core` (**Actions**, headless)

A game gets one UI toolkit for the **Editor** and for its own screens: Dear ImGui with custom controls and a Skin that owns all styling. Every screen works with mouse, keyboard and gamepad, shows the right **Glyphs**, stays readable in HDR, and can be placed on a VR panel. Gameplay code reads **Actions**, never devices.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Toolkit | Dear ImGui docking branch plus a UI kit ([ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md)) | One toolkit for Editor and game |
| Renderer | Our own ImGui renderer: dynamic rendering, HDR paper-white | BRUTAL's backend needs a render pass and caps at SDR white |
| Skin | Palette + metrics + fonts. Light, Dark, High Contrast ship | Editor is usable bright or dark out of the box |
| Styling | Screens never push styles, colours or sizes | Pad focus and readability come free |
| Platform | SDL3 through BRUTAL's bindings ([ADR 0020](../adr/0020-sdl3-for-platform.md)) | Pad types and IME placement; GLFW has neither |
| Input | Devices → bindings → **Actions** in Core | Headless tests and Dedicated Servers use Actions too |
| Glyphs | Drawn in code from vector shapes | Crisp at any scale, no licence |
| Text | Engine string tables, UTF-8, plurals | `string.Format` and resx are not AOT/alloc friendly |
| Budget | 0.2 ms GPU, 0.5 ms CPU, zero per-frame allocations | UI must never be the hitch |

## Goals and non-goals

- Every action reachable by mouse, keyboard and gamepad; focus is always visible.
- Several **Local Players** on one machine, each owning devices.
- HDR-correct UI brightness and VR-usable panels.
- Non-goals: a retained-mode widget system, a visual UI designer, web or mobile input.

## Design

### Platform (`CaelithasEngine.Platform`)

Owns windows (several at once), displays (size, refresh, scale, HDR state, paper white and peak; sources per OS in [hdr-output.md](hdr-output.md#paper-white-and-peak)), devices (keyboard, mouse, gamepads), microphones for **Voice Chat**, clipboard and file dialogs. Everything is behind one `IPlatform` seam with one SDL3 adapter ([ADR 0020](../adr/0020-sdl3-for-platform.md)) and a fake for tests. The window interface carries the text-input area (start, stop, caret rectangle) so IME candidate windows sit at the caret. Platform events are polled once per frame on the main thread. Microphone capture runs on its own thread and hands PCM frames to Audio through a ring buffer (see [audio.md](audio.md)). Window and device events enter the frame as plain structs, so the Actions layer is testable with a fake platform.

### Actions (Core)

- An **Action** has a name, a kind (button, 1D axis, 2D axis) and lives in an **Action Map** (for example `Gameplay`, `Vehicle`, `Menu`). Maps are switched by **context**: a stack where the top map consumes inputs first (a menu on top blocks Gameplay). Context changes are one call: `player.Input.Push(Maps.Menu)`.
- A **Binding** maps a device input to an Action, per device family (keyboard+mouse, gamepad, tracked controller). One Action may have several bindings per family.
- **Axis processing** is a fixed chain per binding: dead zone, response curve, scale, invert. Gamepad sticks use a radial inner dead zone of 0.15 and an outer one of 0.95 by default; triggers 0.05. Mouse deltas are never scaled by frame time.
- **Rebinding**: a UI screen listens for the next input, rejects reserved keys, shows conflicts, and saves only the differences from defaults as JSON settings. Defaults live in code.
- **Local Players and devices**: each Local Player owns an input set. Assignment: the first player takes keyboard+mouse and any pad; pressing Start on an unassigned pad joins a new player; a disconnected pad pauses and prompts. Splitscreen therefore needs no game code beyond reading `player.Input`.
- Actions are polled on the main thread at the start of the frame and sampled into the numbered input steps the Authority consumes ([networking.md](networking.md)). Sampling copies values; no events allocate.

### Glyphs

- A **Glyph** is drawn with ImGui draw lists from shape tables (face buttons, bumpers, sticks, D-pad, keycaps). No font or image licence applies, and sizes stay crisp at any UI scale and in HDR.
- Device detection chooses the family: Xbox (default), PlayStation, Switch, generic pad, keyboard+mouse, tracked controller. SDL3 reports the pad type from its vendor and product tables, the real type behind Steam Input, and a Joy-Con pair as one Switch pad. Unknown pads fall back to Xbox shapes. The manual override in settings (`Auto`, or a fixed family) stays. The Glyph set follows the device used last by that Local Player.
- Keycaps show the key's name for the player's keyboard layout (platform layout lookup), not the QWERTY position.
- Prompts are written once as `"{Interact} Open"`; the formatter swaps the marker for a Glyph run and caches the result per (string, device family, language).

### UI kit on ImGui

- **Skin** = palette + metrics (spacing, radii, row heights, focus ring width) + fonts. Ships as Light, Dark and High Contrast. A game supplies its own Skin as one C# object; the Editor uses the user's pick, default Dark.
- The kit exposes `Ui.Button`, `Ui.Toggle`, `Ui.Slider`, `Ui.Dropdown`, `Ui.List`, `Ui.Dialog`, `Ui.Tooltip`, `Ui.Tabs`, `Ui.Prompt` and others. Each is a custom ImGui control that draws from the Skin and registers a **focus twin** for pad navigation. A **Screen** is a type that implements `IScreen`; raw `ImGui.*` calls inside one are flagged by `CE0008`.
- Art is optional: Skins draw with flat shapes by default; a Skin may add nine-slice textures for panels and buttons.
- Colours are authored in sRGB and converted to linear once at Skin load.

### Usability rules

The kit enforces these, and the gallery CLI checks them.

1. Keyboard, pad and mouse reach every action; every mouse affordance has a focus twin.
2. A confirms, B goes back, everywhere. Focus is visible from the first frame and restored when a dialog closes.
3. Hover never moves pad focus. The cursor hides while a pad is in use.
4. Destructive actions need a hold (0.6 s, with a progress ring) or a dialog with Cancel focused.
5. Tooltip content also appears in a fixed details area, because pads cannot hover.
6. A pad on-screen keyboard opens for text fields.
7. Minimum body text 18 px at 1280x800; larger scale by setting.
8. Contrast 7:1 for text and 3:1 for marks, unit tested for every Skin.
9. Motion 150-200 ms eased; instant under reduced motion.
10. UI budget 0.2 ms GPU and 0.5 ms CPU; no per-frame allocations (allocation tests).

### Fonts and scale

Font sizes are pre-baked at start for the sizes the Skin names (unbaked sizes stall the GPU on an atlas upload). UI scale is `Auto` (from display DPI and window height) or manual, from 75% to 200%. Digits use fixed advance so changing numbers do not shake layout. Fallback fonts cover CJK and symbols on demand; the atlas grows on a worker, never on the frame.

### Strings and localisation

Engine string tables are UTF-8 files with plural forms, loaded as **Assets**, keyed by id; code holds ids as constants from a source generator. A pseudo-language (accented, 40% longer) is built in so clipping shows up in the gallery. Right-to-left is out of scope for now.

### Our ImGui renderer

Dynamic rendering (no render pass), one pipeline set, vertex and index data in persistent mapped buffers per frame in flight, scissor per command. UI is composited at the **paper-white** level the HDR settings give, so UI never exceeds it unless a widget asks (a bright marker may go to 2x). Skin colours are linear, converted from sRGB once. In SDR the same path runs with paper-white 1.0. The renderer reads the HDR state from Rendering ([rendering.md](rendering.md)).

### Multi-viewport

ImGui platform windows serve the Editor: panels can leave the main window. Each ImGui viewport maps to a Platform window with its own swapchain. A game **View** can also render into an extra window (a second monitor), separately from ImGui viewports. Input from a window goes to the Local Player that owns the focused View.

### VR UI

In VR, screens render into world-space panels (a quad texture per panel, 1:1 pixel density at 1.5 m). The tracked controller's pointer ray hits the panel; the hit point becomes the mouse position and the trigger becomes click. Focus navigation still works with thumbstick, so rules 1-3 hold. Panels follow the head only on request, to avoid sickness (VR rendering is in [rendering.md](rendering.md)).

### VR input

`CaelithasEngine.XR` maps the engine's input model onto OpenXR; game code still reads only Actions.

- **Action sets**: each **Action Map** becomes an OpenXR action set, and the context stack decides which sets `xrSyncActions` activates (a menu on top deactivates `Gameplay`). Action kinds map to boolean, float, vector2 and pose actions; a `Haptic` kind maps to output actions.
- **Interaction profiles**: **Bindings** are suggested per interaction profile (Khronos simple controller, Oculus Touch, Valve Index, HTC Vive wand, Windows motion controller, others as added) with `xrSuggestInteractionProfileBindings`. Defaults live in code; the rebinding screen stores overrides per profile, and the runtime may still remap.
- **Glyphs**: the tracked-controller family splits by the active profile (`xrGetCurrentInteractionProfile`), each with its own shape table, so prompts show the controller in the player's hands.
- **Haptics**: `input.Haptic(Gameplay.Rumble, amplitude, duration)` drives a pad motor or an OpenXR haptic action alike.
- **Poses**: grip and aim poses come as pose Actions in the player's tracking space, converted to the character's Reference Frame; the head pose drives the VR **View**.

## API sketch

```csharp
// Actions: declared once, read anywhere.
static class Gameplay
{
    public static readonly ButtonAction Jump = new("Jump", Key.Space, Pad.South);
    public static readonly Axis2DAction Move = new("Move", Keys.Wasd, Pad.LeftStick);
}

var input = game.Players.Local[0].Input;
if (input.Pressed(Gameplay.Jump)) character.Jump();
character.Move(input.Value(Gameplay.Move));      // dead zones already applied

input.Push(Maps.Menu);                           // context stack

// UI: the kit only. No styles in screens.
void Draw(Ui ui, SettingsScreen s)
{
    if (ui.Window("Audio"))
    {
        ui.Slider("Master", ref s.Master, 0, 1, tip: Str.MasterTip);
        ui.Toggle("Subtitles", ref s.Subtitles);
        ui.Prompt("{Back} Close");               // Glyph marker, formatted once
    }
}
```

## Gotchas we design around

- BRUTAL's ImGui bindings pass the text of `BulletText`, `LabelText`, `TextWrapped`, `TextColored`, `SetTooltip` and the like to printf as its format; of the plain text calls, `Text` is the unformatted one. The kit shows text through `Text` or a literal `"%s"` format. `CE0005` flags any other text passed to the raw calls, so chat, names and model output never become a format.
- ImGui colours are sRGB; feeding them to a linear target looks washed out. Convert once at Skin load.
- Unbaked font sizes stall the GPU. Bake the Skin's sizes at start.
- Hover moving pad focus makes menus jump. Mouse movement only sets focus on actual mouse input, never while a pad stick is active.
- Steam Input shows the game an Xbox pad. SDL3 reads Steam's real type, so call `SteamAPI_InitEx` before `SDL_Init`.
- Window focus loss leaves keys "held". Clear all held inputs on focus loss.

## Debug Views and tests

Editor panels: Input (live devices, bound Actions, values), UI (focus path, draw cost, widget count), Glyph family. Tests: Action maps, rebinding conflicts and dead zones run headless with a fake platform; contrast tests per Skin; allocation tests pin 0 bytes per UI frame. The **UI gallery CLI** renders every screen x resolution x Skin x Glyph set x pseudo-language to PNG for visual regression, and flags overflow and contrast failures.

## Open questions

- Resolved by the SDL3 spike (slice 1a): SDL3 is the default ([ADR 0020](../adr/0020-sdl3-for-platform.md)). It typed every pad tried correctly; our ImGui adapter is 273 lines with no AOT warnings. HDR values follow [hdr-output.md](hdr-output.md#paper-white-and-peak), not SDL3.
- The Editor's floating windows need ImGui's platform-window hooks on SDL3. Write them in the Editor milestone.
- Is 0.2 ms GPU realistic with a multi-window Editor? Measure on the Preview scenes.
- VR panel resolution and legibility on target headsets.
- Which interaction profiles ship with tested default Bindings in v1?

## Sources

[ADR 0010](../adr/0010-editor-is-optional-and-trimmable.md), [ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md), [ADR 0020](../adr/0020-sdl3-for-platform.md), [rendering research, section 7 (HDR and VR)](../research/rendering.md), [editor-and-tools.md](editor-and-tools.md), [networking.md](networking.md), [audio.md](audio.md).
