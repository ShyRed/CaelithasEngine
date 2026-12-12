# Accessible settings menus research (CaelithasEngine)

Date: 2026-12-12. Legend: [V] = read in the primary source this session; [S] = secondary (search snippet, blog, forum); [M] = from memory or inferred, re-verify.

Scope: the sample's Settings screen (M1 slice 14). It builds on [ui-accessibility.md](ui-accessibility.md) (focus, text size, motion, time limits) and [glyphs.md](glyphs.md) (SDL face labels, no regional swap) and does not repeat them. XAG = `learn.microsoft.com/en-us/gaming/accessibility/xbox-accessibility-guidelines/<n>` (pages are archived; the live copy moved to docs.xbox.com). We found no public PlayStation or Nintendo guidance on these settings.

## 1. Reduced motion

**Findings**
- XAG 117 [V]: let players disable or pause moving, blinking or scrolling content on screens with text. Avoid camera shake, bob, motion blur and weapon sway, or offer an off switch. Halo Infinite has 0-100% sliders for blur, shake and speed lines. Also offer field of view and a way to turn off auto-centring. [XAG 117](https://learn.microsoft.com/en-us/gaming/accessibility/xbox-accessibility-guidelines/117)
- GAG [V]: turning off background movement is an Intermediate item. [GAG](https://gameaccessibilityguidelines.com/provide-an-option-to-turn-off-hide-background-movement/)
- XAG 118 [V] treats flashing separately: more than about three flashes a second over about 20% of the screen fails, and removal beats a warning. [XAG 118](https://learn.microsoft.com/en-us/gaming/accessibility/xbox-accessibility-guidelines/118)
- Windows `SPI_GETCLIENTAREAANIMATION` gives a BOOL, TRUE when animations are on. [V] [SystemParametersInfo](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfoa)
- GNOME `enable-animations` defaults to true. [V] [schema](https://raw.githubusercontent.com/GNOME/gsettings-desktop-schemas/master/schemas/org.gnome.desktop.interface.gschema.xml.in) The desktop portal has `reduced-motion`: 0 none, 1 reduce. [V] [portal](https://flatpak.github.io/xdg-desktop-portal/docs/doc-org.freedesktop.portal.Settings.html)
- MDN lists the OS switches behind `prefers-reduced-motion`, and its example swaps a scaling pulse for an opacity dissolve. [V] [MDN](https://developer.mozilla.org/en-US/docs/Web/CSS/@media/prefers-reduced-motion) Android has `ANIMATOR_DURATION_SCALE`, where 0 ends animations at once. [V] [Settings.Global](https://developer.android.com/reference/android/provider/Settings.Global#ANIMATOR_DURATION_SCALE) Apple's `isReduceMotionEnabled` page returned no text. [M]
- SDL3 has no reduced-motion API; the request is open and in the 3.x milestone. [S] [issue 11636](https://github.com/libsdl-org/SDL/issues/11636)
- XAG 112 [V]: meet the guidelines by default (visual distractions off) or read platform settings. [XAG 112](https://learn.microsoft.com/en-us/gaming/accessibility/xbox-accessibility-guidelines/112)

**Recommendation**
- One setting, Auto / On / Off, default Auto. Auto reads the OS (Windows SPI; portal `reduced-motion`, then `enable-animations`). If the OS cannot be read, Auto acts as On for menus. [M]
- On removes slides, scale, parallax, loops, ambient background motion, auto-scroll, shake, bob and blur. It keeps shortened opacity fades and instant state changes (as in [ui-accessibility.md §3](ui-accessibility.md)).
- Gameplay camera effects get their own 0-100% sliders, starting at 0 under On. Flashing is never a setting; content must pass XAG 118.
- Re-read the OS value at launch and on window focus, and on change events where they exist. [M]

## 2. UI scale

**Findings**
- XAG 101 [V]: text scales up to 200% of the minimum default with no loss of content or function; scaling down is allowed. Glyphs scale with it. Scaled UI must not need two-direction scrolling. Platform magnifiers do not count. [XAG 101](https://learn.microsoft.com/en-us/gaming/accessibility/xbox-accessibility-guidelines/101) Minimum body heights are in [ui-accessibility.md §2](ui-accessibility.md).
- XAG 112 [V]: when scale changes the layout, the focus order follows it.
- XAG 114 [V]: show a visual simulation of what a setting changes, ideally in context. [XAG 114](https://learn.microsoft.com/en-us/gaming/accessibility/xbox-accessibility-guidelines/114)
- GAG [V]: adjustable font size is an Advanced item with no numbers. [GAG](https://gameaccessibilityguidelines.com/allow-the-font-size-to-be-adjusted/)
- XAG 116 [V]: UI time limits only when essential, and extendable (see [ui-accessibility.md §3](ui-accessibility.md)). A revert countdown is one. Windows uses a revert countdown for display changes. [M]

**Recommendation**
- 75% to 200%, 25% steps, default 100%, shown as a percentage. The 100% default already meets the body-height floor. Steps are our judgement. [M]
- Apply live; the Settings screen is its own preview. Keep focus on the row, rebuild the focus graph, keep the row on screen.
- No revert timer. The guard is that the Settings screen works at 200% and at every tested resolution without two-way scrolling, with Back and Reset always on screen. A headless test checks it.
- Scale covers UI text and Glyphs, not the 3D view.

## 3. Confirm and cancel swap

**Findings**
- XAG 112 [V]: the same select and back inputs on every screen, prompts in the same place; its examples use A and B.
- XAG 107 [V]: after a remap, hints and control maps show the new label. [XAG 107](https://learn.microsoft.com/en-us/gaming/accessibility/xbox-accessibility-guidelines/107)
- GAG [V] names Japanese PlayStation controllers as a reason for remapping. [GAG](https://gameaccessibilityguidelines.com/allow-controls-to-be-remapped-reconfigured/)
- SDL applies no regional swap (glyphs.md §2). [V]

**Recommendation**
- "Confirm button": bottom face button (default) or right face button. Default stays South (XAG 112, SDL).
- Apply at once; every `{Confirm}` and `{Back}` prompt follows on the same frame.
- No lock-out: the row changes with Left and Right, not with a face button, so the swap is always reversible. Keyboard Enter and Esc and the mouse never swap. A confirm dialog or timer adds nothing; a later dialog just shows the swapped Glyphs.
- Only Confirm and Back swap, not tabs or bumpers.

## 4. Rebinding

**Findings**
- XAG 107 [V]: remap all controls in game, analog and digital, with per-stick axis inversion and the Esc key; ideally any action to any input, not only swaps. Remap actions rather than buttons. Stick clicks and d-pad uses must be remappable. Sensitivity adjustable by at least 50%. Keyboard alone reaches start, settings, play, exit. Single presses only. Mouse activates on release and can cancel by moving away.
- XAG 112 [V]: in remap mode a mouse click is captured, so the screen must say how to leave; its example prompt says any key or mouse button rebinds and Esc exits.
- GAG [V]: in-game remapping updates prompts; presets plus custom layouts. It covers no conflicts, reset or saving.
- A checklist [S] says to make resetting keybindings easy and to allow controller rebinding. [Game Developer](https://www.gamedeveloper.com/design/create-better-game-settings-options-handy-checklist-) A GDC 2023 talk summary [S] describes per-setting Reset and Reset All. [summary](https://github.com/nick-vas/Godot_TestSuite/pull/58)
- No primary source covers conflict policy, capture timeouts or reserved inputs. [M]

**Recommendation**
- One row per Action, two columns: Keyboard and Mouse, and Gamepad. They never conflict with each other. Glyphs follow glyphs.md; the pad column shows the family's label for the position SDL reports.
- Capture: Confirm or click on a cell opens a capture prompt naming the exit. Esc and pad Back cancel; a Cancel button in the prompt works by mouse and pad. Binding Esc or Back itself is a "Use Esc" button in the prompt (keeps XAG 107's Esc rule). Ignore the press that opened capture and stick drift under the press threshold. No timeout (XAG 116). [M]
- Conflict, same device and context: swap. The old action receives the displaced binding, a note says so, and Undo stays until the next change. Nothing is left unbound and nothing is blocked. [M, our judgement]
- Clearing a slot is allowed, but never the last binding of a required Action on a device.
- Reset: per row, and "Reset all controls" behind a dialog with Cancel focused. Keyboard and pad reset separately.
- Reserved: menu navigation, Confirm and Back are not rebindable rows (the swap is their one variant). Keyboard menus always accept arrows, Enter and Esc, so no layout can trap a player. [M]
- Every row is focusable by pad, arrows or Tab, and clickable. Also offer per-stick invert, sensitivity, and Toggle-instead-of-Hold per Action (XAG 107).

## 5. Apply model and persistence

**Findings**
- XAG 114 [V]: simulate a setting's effect; context must not change without player action.
- A checklist [S] wants effects visible at once and a prompt on Back when changes are unapplied; the prompt only exists in an Apply model. [Game Developer](https://www.gamedeveloper.com/design/create-better-game-settings-options-handy-checklist-)
- A GDC summary [S] saves only values that differ from default, so later default fixes reach everyone, and marks changed rows.
- XAG 112 [V]: a persistent way back; same input leaves any control.

**Recommendation**
- Apply instantly; no Apply button, no unsaved state. A setting that needs a restart says "applies next launch" and stays out of slice 14.
- Save on leaving Settings and on quit, after a rebinding commit too. The owner thread hands an immutable snapshot to a writer; write a temp file, then rename. [M]
- Store only values that differ from default. Mark changed rows; the mark clears when the value returns to default. [S]
- Reset: "Reset all settings" at the Settings root (dialog, Cancel focused; XAG 115 via ui-accessibility.md §1), "Reset this page", per-row reset. A reset applies and saves like any change.

## Consequences for slice 14

- Pages: Display (UI scale, Reduced motion), Controls (Confirm button, rebinding, invert, sensitivity), Reset. All live.
- Read the OS motion preference behind a small seam, with a fake for tests.
- Tests: scale 75-200% at three resolutions (no two-way scroll, Back and Reset reachable); swap updates prompts; headless binding model for conflict swap, undo, resets, cancel; save and load round trip of changed values only.

**Open:** first-launch accessibility prompt versus defaults only (XAG 112 allows both); how to bind Esc or Back in capture; swap versus clear as conflict default (no primary source); our own OS reads on Windows and Linux until SDL3 adds one; a second binding per Action in M1 or later; no PlayStation or Nintendo guidance on the confirm swap.
