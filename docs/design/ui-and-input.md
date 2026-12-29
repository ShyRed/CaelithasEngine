# UI and input

Status: designed; Actions, Platform, the UI kit and Glyphs built (M1) · Packages: `CaelithasEngine.UI` (ImGui, UI kit, Skins), `CaelithasEngine.Platform` (windows, displays, devices), `CaelithasEngine.Core` (**Actions**, headless)

A game gets one UI toolkit for the **Editor** and for its own screens: Dear ImGui with custom controls and a Skin that owns all styling. Every screen works with mouse, keyboard and gamepad, shows the right **Glyphs**, stays readable in HDR, and can be placed on a VR panel. Gameplay code reads **Actions**, never devices.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Toolkit | Dear ImGui docking branch plus a UI kit ([ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md)) | One toolkit for Editor and game |
| Renderer | Our own ImGui renderer: dynamic rendering, bindless textures, UI composited at paper white by the final pass | BRUTAL's backend needs a render pass and caps at SDR white |
| Skin | Palette + metrics + font. Light and Dark built, High Contrast designed ([ui-kit.md](ui-kit.md)) | Editor is usable bright or dark out of the box |
| Styling | Screens never push styles, colours or sizes | Pad focus and readability come free |
| Platform | SDL3 through BRUTAL's bindings ([ADR 0020](../adr/0020-sdl3-for-platform.md)) | Pad types and IME placement; GLFW has neither |
| Input | Devices → bindings → **Actions** in Core | Headless tests and Dedicated Servers use Actions too |
| Glyphs | Drawn in code from shape tables, positional like SDL3, in the Skin's colours ([research](../research/glyphs.md)) | Crisp at any scale, no licence, no console logos or colours |
| Text | Engine string tables, UTF-8, plurals | `string.Format` and resx are not AOT/alloc friendly |
| Budget | 0.2 ms GPU, 0.5 ms CPU, zero per-frame allocations | UI must never be the hitch |

## Goals and non-goals

- Every action reachable by mouse, keyboard and gamepad; focus is always visible.
- Several **Local Players** on one machine, each owning devices.
- HDR-correct UI brightness and VR-usable panels.
- Non-goals: a retained-mode widget system, a visual UI designer, web or mobile input.

## Design

### Platform (`CaelithasEngine.Platform`)

Owns windows, displays (size, refresh, scale, HDR state, paper white and peak), devices (keyboard, mouse, gamepads), microphones for **Voice Chat**, clipboard and file dialogs, behind one `IPlatform` seam with an SDL3 adapter ([ADR 0020](../adr/0020-sdl3-for-platform.md)) and a fake for tests. Its events are polled once per Frame on the main thread and reach Actions as `DeviceEvent` structs. `IWindow.IsMouseHeld` holds the mouse for looking around: motion without an edge, only while the window has focus, and let go of while a Screen shows. A Scripted Run never holds it, and hears no device of the machine ([platform.md](platform.md#deaf-in-a-scripted-run)). Microphone capture runs on its own thread and hands PCM frames to Audio through a ring buffer (see [audio.md](audio.md)). Design, focus-loss rule, key labels, text input and units: [platform.md](platform.md).

### Actions (Core)

Built in M1 (`CaelithasEngine.Core.Actions`; mechanics in the XML docs of `PlayerInput`). Research: [input-and-actions.md](../research/input-and-actions.md).

- An **Action** has a name, a kind (`ButtonAction`, `AxisAction`, `Axis2DAction`; the base is `InputAction` because `System.Action` takes the name) and lives in an **Action Map** (`Gameplay`, `Vehicle`, `Menu`). Each Local Player's `PlayerInput` keeps a **Context Stack** of Maps: `input.Push(Menu.Map)`.
- **Blocking rules.** The top Map sees each input first and takes every input it binds from the Maps below; a stick counts as one input. Each Map's `MapBlocking` says what happens to the rest: `None` passes it on (a vehicle over on-foot controls), `All` stops it (menus), `Keyboard` stops only keys. Stack order alone decides, so there are no ties (unlike Unreal's priorities). An input held while it changes Map reaches no Action until released, so the Escape that opened a menu doesn't close it.
- **`TextEntry` Map.** A focused text field pushes `TextEntry.Map`, which blocks every key, so typing never fires an Action. Text itself is Platform's text stream.
- A **Binding** maps a **Device Input** (or a composite of two or four, like WASD) to an Action, with up to four slots per **Device Family** (keyboard+mouse, gamepad). Keys are **physical positions** (`Key.W`, W3C `code` names), so WASD stays under the hand on AZERTY; Platform supplies the layout's label. Several Bindings on one Action: the largest value wins.
- **Axis chain** per Binding: dead zone, response curve, scale, invert. Sticks use a radial inner dead zone of **0.2** and outer of 0.95, triggers **0.1** (after XInput and Godot; 0.15 and 0.05 were low), rescaled so there is no jump. Composites clamp to length 1. Mouse deltas are raw, never scaled by frame time, so looking around takes two Actions: one on mouse motion, an amount, and one on a stick or keys, a rate. `EyeCamera.LookBy` takes both. A stick direction or trigger on a button presses at 0.5 and lets go below 0.3 (sticks) or 0.4 (triggers).
- **Toggle** is a per-Action player option: a press latches a held Action such as Sprint. **Repeat** is a per-Action declaration for navigation: 0.4 s delay, then every 0.1 s, the same for keys, D-pad and sticks, in our code rather than the OS's.
- **Focus loss** releases every held input and zeroes axes; releases that arrive later are ignored.
- **Rebinding** (rules in Core, screen in the UI kit): `Listen` ignores inputs held when it starts, sticks below 0.5, mouse motion and reserved inputs (Windows/Command keys, the pad's logo button); the largest input in a Frame wins; Escape and Start cancel; 10 s timeout. `FindConflict` reports a clash within one Map, for a swap offer. `ActionSettings` stores only slots that differ from the defaults, versioned, through `AppSettings`; entries that no longer fit drop silently, and "unbound" is an entry of its own.
- **Device input** reaches Actions as `DeviceEvent` values, the seam Platform, the fake platform and replays produce into. In M1 one Local Player owns every device (up to 8 pads). Splitscreen later: Start on an unassigned pad joins a new player; a disconnected pad pauses and prompts.
- The Frame loop calls `input.Update(events, time)` once per Frame on the main thread; reading and updating allocate nothing. Actions are later sampled into the numbered input steps the Authority consumes ([networking.md](networking.md)).

### Glyphs

Built in M1 slice 10 (`GlyphFamily`, `Ui.GlyphFamily`, `Ui.PadGlyphs`, `Ui.Prompt`; mechanics in their XML docs). Research: [glyphs.md](../research/glyphs.md).

- A **Glyph** is drawn with ImGui draw lists from shape tables: face buttons, bumpers, triggers, sticks and their directions, the D-pad, the centre buttons, keycaps and the mouse. No font or image licence applies, and Glyphs stay crisp at any UI scale and in HDR. They use the Skin's text and background colours, so a mark has the contrast of text in both Skins.
- **Family.** Xbox, PlayStation, Switch, generic pad, keyboard and mouse. A pad's family follows SDL3's face style for its `PadType`, which SDL reads from vendor and product ids and from Steam Input's real type, and which sees a Joy-Con pair as one pad. Standard and Unknown pads show Xbox shapes, and GameCube pads the generic pad, whose dots imply no layout. The player can fix the pad family with `Ui.PadGlyphs`. The Glyphs follow the **Active Device**: keycaps while keys or the mouse are in use, whatever the override, because Steam Deck's rules forbid keyboard Glyphs while a pad is in use. Tracked controllers come with VR.
- **Positional faces.** SDL3 buttons are positional, so the bottom button is A (Xbox), the cross (PlayStation) or B (Switch). Glyphs draw what that position is labelled on that pad and never the Xbox letter for a Nintendo pad.
- **Confirm and Back** are South and East, swapped by `Ui.SwapConfirmAndBack`. SDL3 swaps nothing by region and asks apps to offer the swap, so a Switch pad confirms with its bottom button, B, until the player swaps. The `{Confirm}` and `{Back}` markers follow the swap; with keys they are Enter and Escape.
- **Keycaps** show the key's label in the player's layout (`IPlatform.KeyLabel`), not the QWERTY position, and change on `PlatformChanges.KeyLabels`.
- **Prompts** are written once, as `"{Interact} Open"`. A marker names an Action as `{Name}` or `{Map/Name}` and shows its first Binding in the family: each part of a composite, or a dash when unbound. A marker that names nothing stays as written. The formatter caches the result per (text, family, swap setting). Each language's text is its own string, so the text stands for the language. A layout change clears the cache, and a rebind rebuilds the prompts that read the old Binding, so a cached prompt allocates nothing.

Xbox is a trademark of Microsoft, PlayStation of Sony Interactive Entertainment and Nintendo Switch of Nintendo. CaelithasEngine is not affiliated with them; the names only say which pads a Glyph Family's shapes match.

### UI kit and Skins

The kit, the Skins, focus and the Active Device, fonts and scale, and the usability rules are in [ui-kit.md](ui-kit.md). In short: a **Screen** implements `IScreen.Draw(Ui)` and calls only kit controls, each a custom ImGui control that draws from the Skin and registers a **focus twin**. Art is optional: Skins draw flat shapes, and a Skin may add nine-slice textures later. Colours are authored in sRGB and stay sRGB: the UI target is sRGB-encoded and the final pass linearises it ([imgui-renderer.md](imgui-renderer.md#colour)).

### Strings and localisation

Engine string tables are UTF-8 files with plural forms, loaded as **Assets**, keyed by id; code holds ids as constants from a source generator. A pseudo-language (accented, 40% longer) is built in so clipping shows up in the gallery. Right-to-left is out of scope for now.

### Our ImGui renderer

Dynamic rendering (no render pass), persistent mapped buffers per frame in flight, bindless textures through ImGui 1.92's texture protocol, and uploads that never idle the queue. The UI is built inside the UI pass, so Feature order does not matter. The final pass composites it at **paper white**, in SDR and HDR alike. Input comes through a thin adapter over the Platform and the Frame's device events. Design, colour, textures, input and tests: [imgui-renderer.md](imgui-renderer.md).

### Multi-viewport

ImGui platform windows serve the Editor: panels can leave the main window. Each ImGui viewport maps to a Platform window with its own swapchain. A game **View** can also render into an extra window (a second monitor), separately from ImGui viewports. Input from a window goes to the Local Player that owns the focused View.

### VR UI

In VR, screens render into world-space panels (a quad texture per panel, 1:1 pixel density at 1.5 m). The tracked controller's pointer ray hits the panel; the hit point becomes the mouse position and the trigger becomes click. Focus navigation still works with thumbstick, so rules 1-3 ([ui-kit.md](ui-kit.md#usability-rules)) hold. Panels follow the head only on request, to avoid sickness (VR rendering is in [rendering.md](rendering.md)).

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
    public static readonly ActionMap Map = new("Gameplay");
    public static readonly ButtonAction Jump = new(Map, "Jump", Key.Space, PadButton.South);
    public static readonly Axis2DAction Move = new(Map, "Move", Binding.Wasd, DeviceInput.LeftStick);
}

var input = game.Players.Local[0].Input;         // a PlayerInput
if (input.Pressed(Gameplay.Jump)) character.Jump();
character.Move(input.Value(Gameplay.Move));      // dead zones already applied

input.Push(Menu.Map);                            // context stack

// UI: the kit only. No styles in screens.
sealed class AudioScreen(AudioSettings s) : IScreen
{
    public void Draw(Ui ui)
    {
        ui.Title("Audio");
        ui.Slider("Master", ref s.Master, 0, 1, step: 0.05f);
        ui.Tooltip("Volume of everything.");     // also shown in the details strip for pads
        ui.Toggle("Subtitles", ref s.Subtitles);
        if (ui.Button("Done")) ui.Back();
    }
}
```

## Gotchas we design around

- BRUTAL's ImGui bindings pass the text of `BulletText`, `LabelText`, `TextWrapped`, `TextColored`, `SetTooltip` and the like to printf as its format; of the plain text calls, `Text` is the unformatted one. The kit shows text through `Text` or a literal `"%s"` format. `CE0005` flags any other text passed to the raw calls, so chat, names and model output never become a format.
- ImGui colours are sRGB; feeding them to a linear target looks washed out. The UI target is sRGB-encoded, so they go in unconverted.
- A font size's first use rasterises glyphs on the main thread in that Frame. The kit bakes the Skin's sizes when it loads.
- Hover moving pad focus makes menus jump. The mouse counts only after it travels 4 px, and ImGui sees no mouse while another device is active.
- Steam Input shows the game an Xbox pad. SDL3 reads Steam's real type, so call `SteamAPI_InitEx` before `SDL_Init`.
- Window focus loss leaves keys "held". Actions release all held inputs on focus loss.

## Debug Views and tests

Editor panels: Input (live devices, bound Actions, values), UI (focus path, draw cost, widget count), Glyph Family. Tests: Action maps, rebinding conflicts and dead zones run headless with a fake platform; contrast tests per Skin; allocation tests pin 0 bytes per UI frame. The **UI gallery CLI** renders every screen x resolution x Skin x Glyph Family x pseudo-language to PNG for visual regression, and flags overflow and contrast failures.

## Open questions

- Resolved by the SDL3 spike (slice 1a): SDL3 is the default ([ADR 0020](../adr/0020-sdl3-for-platform.md)). It typed every pad tried correctly; our ImGui adapter is 273 lines with no AOT warnings. HDR values follow [hdr-output.md](hdr-output.md#paper-white-and-peak), not SDL3.
- The Editor's floating windows need ImGui's platform-window hooks on SDL3. Write them in the Editor milestone.
- Is 0.2 ms GPU realistic with a multi-window Editor? The demo window takes about 5 µs on an RTX 5090 (slice 8); measure on the Preview scenes.
- VR panel resolution and legibility on target headsets.
- Which interaction profiles ship with tested default Bindings in v1?

## Sources

[ADR 0010](../adr/0010-editor-is-optional-and-trimmable.md), [ADR 0011](../adr/0011-own-imgui-renderer-and-ui-kit.md), [ADR 0020](../adr/0020-sdl3-for-platform.md), [rendering research, section 7 (HDR and VR)](../research/rendering-hdr-and-lighting.md#7-hdr-and-vr), [editor-and-tools.md](editor-and-tools.md), [networking.md](networking.md), [audio.md](audio.md).
