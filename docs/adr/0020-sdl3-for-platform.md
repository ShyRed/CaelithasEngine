---
status: accepted
---

# SDL3 for windows and input

Supersedes [ADR 0014](0014-glfw-first-for-platform.md). `CaelithasEngine.Platform` uses SDL3 through BRUTAL's `Ahwoo.BRUTAL.Sdl` bindings, with SDL 3.4 natives for win-x64 and linux-x64. It has one adapter behind `IPlatform`, plus the fake for tests. There is no GLFW adapter.

## What the spike measured

Slice 1a built the same app twice, on SDL3 and on GLFW: a window, a Vulkan surface, Dear ImGui through BRUTAL's Vulkan renderer and a probe report. It ran on Windows 11 with an RTX 5090, and as NativeAOT on Linux under Xvfb with Mesa lavapipe. The result is in [m1-slices.md](../plans/m1-slices.md#1a-spike-sdl3), and the cited background is in [input-and-actions.md](../research/input-and-actions.md) and [imgui-backends.md](../research/imgui-backends.md).

| Question | SDL3 | GLFW 3.5 (BRUTAL) |
| --- | --- | --- |
| Pad type, real Xbox Series pad (Bluetooth) | `XboxOne`, VID/PID 045e:0b13, face labels A/B | XInput GUID, no VID/PID: "Xbox" inferred, the right answer, but only because XInput means Xbox |
| Pad type, virtual pads with real VID/PID (Xbox Series, DualSense, DualShock 4, Switch Pro, Joy-Con L) | 5 of 5 correct on Windows and Linux, face labels by type | no synthetic pads; under DirectInput or evdev the GUID holds VID/PID, and we would keep our own copy of SDL's table |
| Steam Input, Joy-Con pairs (from source, not run) | real type through `SteamVirtualGamepadInfo`, Steam handle exposed; Joy-Con pair merged into one pad | a plain XInput pad; two separate Joy-Con halves |
| HDR queries | HDR flags, SDR white level, headroom, HDR state event; Wayland's white level is always 1.0 | none |
| Text-input area (IME candidate window) | `SetTextInputArea` set by ImGui's IME callback and read back; injected UTF-8 text reached the text field | no API |
| ImGui platform adapter | 273 lines, ours | BRUTAL's stock backend, about 1,800 decompiled lines |
| NativeAOT warnings | 0 | 0 |
| Native library | 2.7 MB (Windows), 4.2 MB (Linux) | 0.23 MB (Windows), 0.45 MB (Linux) |
| Start-up, warm | about 50 ms on Linux, 0.6 to 0.7 s on Windows | the same |

## Why SDL3

- **Glyphs and Local Players need pad types.** SDL3 knows the type, the face-button labels, Steam Input's real pad and Joy-Con pairs. Under GLFW the engine would have to rebuild SDL's VID/PID table, would still see Steam's virtual pad as an Xbox pad, and would never see a Joy-Con pair as one pad.
- **HDR did not decide it.** [hdr-output.md](../design/hdr-output.md#paper-white-and-peak) has `Platform` read the Windows paper white and peak itself through `LibraryImport`, whatever library owns the window. On Linux both are Settings, defaulting to 203 and 1000 nits, because SDL3's Wayland white level is always 1.0. SDL3's HDR state event is still useful for knowing when to re-read.
- **IME placement works.** CJK players need the candidate window next to the caret, and GLFW has no API for it.
- **Input can be tested without hardware.** SDL's virtual joysticks drive the real adapter in a nightly test, with real VID/PIDs.
- **The ImGui backend is small either way.** ImGui feeds from Platform and Actions ([imgui-backends.md](../research/imgui-backends.md)), so BRUTAL's stock GLFW backend would not have been used as is. Our SDL3 adapter was written in one sitting and has no AOT warnings.
- **Rumble, sensors and microphones** are in the same library. M1 doesn't need them, but later milestones do.

## Licence

- **SDL 3.4.12** is under the zlib licence. It allows commercial shipping and needs no notice in a binary.
- **HIDAPI** (SDL's HID drivers, kept on below) is offered under GPLv3, a BSD-style licence or the original HIDAPI licence. BRUTAL's `Ahwoo.BRUTAL.Sdl.Native` distributes it under the **original HIDAPI licence**, the same choice SDL makes. That licence only asks that the copyright notice stay intact. We take it under that licence, never GPLv3.
- The other code compiled into SDL3 is under BSD-3-Clause, zlib, MIT, MIT or Unlicense, HPND and the XSETTINGS notice. All of these allow commercial shipping.
- The full texts are in `LICENSES/BRUTAL-SDL-THIRD-PARTY-NOTICES.txt` in `Ahwoo.BRUTAL.Sdl.Native` 2026.10.3. Credits (slice 11) ships that file.

## Consequences

- The ImGui adapter handles the main viewport only. The Editor's floating windows need ImGui's platform-window hooks, written against SDL3's windows when the Editor milestone comes.
- SDL3 adds 2.5 to 4 MB of native code per platform. That is acceptable for a game.
- BRUTAL's `Ahwoo.BRUTAL.ImGui.Backends` package depends on the GLFW and OpenGL packages. The engine has its own ImGui renderer ([ADR 0011](0011-own-imgui-renderer-and-ui-kit.md)), so `Directory.Packages.props` pins neither it nor `Ahwoo.BRUTAL.Glfw`, and no GLFW library ships.
- Steam games call `SteamAPI_InitEx` before `SDL_Init`. The Platform adapter documents that order.
- Keep SDL's HIDAPI drivers on (the default), so pad types come from them.
- Revisit if BRUTAL's SDL bindings fall behind SDL releases, or if a target platform has no SDL3 port.
