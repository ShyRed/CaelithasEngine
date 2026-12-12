# Dear ImGui navigation for the UI kit: scoring, overrides, custom controls, tests, mouse

Date: 2026-12-12. Legend: [V] = fetched and checked this session; [M] = from memory, re-verify. Bases: `IM:` = https://github.com/ocornut/imgui/blob/v1.92.2/ (cite as `imgui.cpp#L123`; bare `#L` means `IM:imgui.cpp`, `w#L` means `IM:imgui_widgets.cpp`), `CL:` = `IM:docs/CHANGELOG.txt`.

Scope: the UI kit (Button, Toggle, Slider, Dropdown, List, Dialog, Tooltip, Tabs) in [ui-and-input.md](../design/ui-and-input.md). Builds on [imgui-backends.md](imgui-backends.md) section 3 and [ui-accessibility.md](ui-accessibility.md) sections 1 and 4. Sources: upstream `v1.92.2` nav code read in full; `Brutal.ImGui.xml` 2026.10.3 for binding names. BRUTAL builds a docking fork, so its line numbers differ; the nav logic is the same.

## 1. How nav picks a target

**Findings** [V]
- A move takes two frames. `NewFrame` turns a d-pad or arrow press into a request (`#L13673`). Items submitted that frame are scored (`#L13072`). The next `NewFrame` applies the best one (`#L13458`), so the new `NavId` shows one frame after the press.
- The scoring rect is the focused item's rect, squeezed to a line across the move axis (`#L13751`, `NavBiasScoringRect` `#L13627`). Each move stores a preferred position, so Up then Down returns to the same column.
- `NavScoreItem` (`#L12871`): box distance (Y measured on the middle 60% of each rect, `#L12895`), then L1 center distance. A candidate counts only if its quadrant equals the move direction (`#L12966`). Lowest box distance wins; ties go to lowest center distance (`#L12979`); a full tie goes to the item submitted later (`#L12987`).
- The axial fallback (item roughly in line but outside the quadrant) is enabled only in the menu-bar layer (`#L13002`). In a normal window a far item on the other axis can be unreachable.
- Disabled items are never candidates (`#L13055`, `#L13072`). `ImGuiItemFlags_NoNav` skips an item (`#L11023`). `NoNavDefaultFocus` only drops it from default focus (`#L13058`).
- Scope: only `g.NavWindow` items are scored, plus flattened children (`#L11025`). A plain child with nav items or scrolling is one item in its parent: Activate enters, Cancel leaves (`#L6327`, `#L13935`). `ImGuiChildFlags_NavFlattened` removes the border (`#L7142`, `#L6352`).
- `ImGuiWindowFlags_NoNavInputs` ignores moves and activation (`#L13324`, `#L13673`, `#L13492`) and hides the cursor (`#L13516`).
- Popups and menus loop on Y: `EndPopup` calls `NavMoveRequestTryWrapping(window, LoopY)` (`#L12263`). Nothing else wraps. `Loop*` restarts from the opposite edge; `Wrap*` continues on the next line or column (`imgui_internal.h#L1690`, `#L14057`). Wrapping is forwarded, so it costs one more frame (`#L14053`, `#L13242`).
- Modals trap nav: they take `NavWindow` on open, block hover on other windows (`#L5224`), and disable window cycling (`#L14191`). Cancel closes non-modal popups (`#L13945`). **A modal ignores Cancel**, so the kit closes dialogs itself.
- Closing a popup refocuses the opener window and restores its last `NavId` (`#L12118`, `#L12696`, `#L12001`).

**Recommendation**
- Keep spatial scoring for ordinary screens. Lists and tab rows get explicit moves (section 2).
- Do not use `BeginDisabled` for controls a pad user must understand: they cannot be focused, so no tooltip shows. Draw a dim state, keep the item focusable, put the reason in the details area.

## 2. Where menus take over

**Findings** [V]
- Default focus: `SetItemDefaultFocus` works only while `window->Appearing` with an init request pending (`#L8621`), applied next frame (`#L13451`). The first frame has no ring, and a window that swaps screens never reappears.
- Programmatic focus: `ImGui.Internal.SetFocusID(id, window)` is immediate (`#L12826`) and fills the nav rect if called right after the item (`#L12840`). Under `ConfigNavCursorVisibleAuto` it hides the cursor unless the active source is nav (`#L12846`). `FocusItem` queues a request, applied next frame, and leaves cursor visibility alone (`#L8561`). `SetNavID` needs a window-relative rect (`#L12810`).
- Restore: ImGui keeps one id per window and layer (`NavLastIds`, `#L12818`) and restores it when the window regains focus (`#L12696`). It never clears a dead `NavId`: if the item vanishes, moves score from its old rect and Activate does nothing. [V by reading; no explicit test]
- Cancel (`#L13914`): clears `ActiveId` first (a nav-active slider ends, value kept); else leaves a child; else closes a non-modal popup; else clears `NavId` if `ConfigNavEscapeClearFocusItem` (default true, `#L13956`). False makes Cancel a no-op (`CL:#L1103`).
- Keys (`imgui_internal.h#L1469`): Activate = pad South, Space; Cancel = pad East, Escape (swapped by `ConfigNavSwapGamepadButtons`). **Pad North and Enter also press a focused button** (`#L13497-13503`); on sliders and inputs they open text entry. West is the windowing key. L1/R1 are tweak slow/fast. L2/R2 are unused by nav.
- Windowing: hold West plus L1/R1 cycles root windows; with West held the stick moves and the d-pad resizes the target (`#L14248`, `#L14319`, `#L6860`). A West tap toggles the menu layer, a no-op without a menu bar (`#L14367`), but it clears `ActiveId` (`#L14347`). `ImGuiContext.ConfigNavWindowingWithGamepad = false` stops cycling (`#L14224`); Ctrl+Tab stops when `ConfigNavWindowingKeyNext` and `Prev` are 0 (`#L14209`).
- Slider (`w#L3098-3175`): Activate starts a nav edit; Left/Right then tweak without moving focus (1% of range per press for floats, one step for integer ranges up to 100; L1 divides by 10, R1 multiplies by 10; `w#L3318`). Activate again or Cancel ends it. `ImGuiSliderFlags_NoInput` stops North/Enter opening text entry.
- Activation needs `NavCursorVisible` (`#L13492`). Under `Auto`, an arrow shows the cursor, a click hides it (`w#L673`) and a click on void clears focus (`#L5180`). `ConfigNavCursorVisibleAlways` forces it on each frame (`#L13518`).
- Hover vs nav: every nav move sets `NavHighlightItemUnderNav` (`#L12781`), and while set `ItemHoverable` is false (`#L4838`), so a stationary cursor never steals focus. Any non-zero `MouseDelta` or click clears it (`#L9967`, `#L10009`). Only `MenuItem` moves focus on hover (`SetNavIdOnHover`, `w#L7241`).
- `io.MouseSource` (`AddMouseSourceEvent`) only changes the stationary threshold (2 px mouse, 3 px touch, `#L9961`) and touch tooltip placement (`#L12471`), not nav. `ConfigNavMoveSetMousePos` (off) teleports the OS cursor (`#L13582`).

**Recommendation**
- Set `ConfigNavCursorVisibleAlways` and `ConfigNavEscapeClearFocusItem = false`. The kit draws its own ring (ImGui's is transparent). Back is a kit Action.
- Turn off `ConfigNavWindowingWithGamepad` and the Ctrl+Tab chords. Claim pad North with `SetKeyOwner` if it needs another meaning. [M]
- The kit keeps one focus id per screen. On entry and on Back it calls `SetFocusID` right after that item, then `SetNavCursorVisibleAfterMove` so hover stays quiet. A missing id falls back to the screen default.
- Single-axis lists: when the Wrap setting is on, call `NavMoveRequestTryWrapping(window, LoopY or LoopX)` each frame on `GetCurrentContext().NavWindow`. Never wrap grids. Use `NavFlattened` for scrolling lists so one press crosses the border. [M: wrapping in a flattened child untested]
- Tabs: the kit reads L1/R1 itself when `ActiveId == 0` and West is up, selects the tab, and focuses its first control. While a slider is active L1/R1 stay tweak speed.
- Slider: nav needs Activate first. The kit Slider should adjust on Left/Right while merely focused, so it is a custom control (section 3).
- Mouse hover moves focus only after 4 px of travel (ImGui's own gate is any delta). Drop mouse-position events inside the dead zone while a pad is in use; send the position with the next button event.

## 3. Custom controls

**Findings** [V]
- `ItemAdd(bb, id)` is the whole nav registration: it scores the item against a pending request and refreshes `NavId` state (`#L11023-11027`). Built-in widgets use nothing more. `ItemSize`, `ItemAdd`, `ButtonBehavior`, then `RenderNavCursor` navigates like a built-in control. Id 0 or `NoNav` opts out.
- `ButtonBehavior` (`w#L541`) already implements the usability rule: default `PressedOnClickRelease` fires on release inside the box and cancels when the pointer leaves (`w#L727-731`, flag `imgui_internal.h#L1012`). Nav activation reports `pressed` on press and holds `ActiveId` while the key is down (`w#L681-692`). `IsItemActivated` and `IsItemFocused` read that state. The ring is drawn by `RenderNavCursor` (`#L3868`), not by `ItemAdd`.
- Restore keys on ids, so use stable kit ids, never per-frame counters.
- `IsItemHovered` returns focus state when the cursor is visible and `NavHighlightItemUnderNav` is set (`#L4666`); `ForTooltip` then uses `HoverFlagsForTooltipNav`, a 0.40 s delay (`#L1453`, `#L4674`). Tooltips built on `IsItemHovered(ForTooltip)` show on the focused item for free.
- Binding names confirmed in `Brutal.ImGui.xml`. `ImGui.Internal`: `ItemAdd(ref floatRect, ImGuiID, Ptr<floatRect>, ImGuiItemFlags)`, `ItemSize(ref floatRect | ref float2, float)`, `ButtonBehavior(ref floatRect, ImGuiID, out bool, out bool, ImGuiButtonFlags)`, `ItemHoverable`, `SetActiveID`, `ClearActiveID`, `SetFocusID`, `GetFocusID`, `FocusItem`, `ActivateItemByID`, `SetNavID`, `NavMoveRequestSubmit`, `NavMoveRequestTryWrapping`, `SetNavCursorVisibleAfterMove`, `RenderNavCursor`, `GetCurrentWindow`, `GetNavTweakPressedAmount`, `SetKeyOwner`. Public `ImGui`: `SetItemDefaultFocus`, `SetKeyboardFocusHere`, `SetNavCursorVisible`, `IsItemFocused`, `IsItemActivated`, `IsItemActive`, `PushItemFlag`, `SetItemKeyOwner`. `ImGui.GetCurrentContext()` exposes `NavId`, `NavWindow`, `NavLayer`, `NavCursorVisible`, `NavHighlightItemUnderNav`, `NavActivateId`, `ConfigNavWindowingWithGamepad`. `ImGuiIOPtr`: `ConfigNavCursorVisibleAlways`, `ConfigNavCursorVisibleAuto`, `ConfigNavEscapeClearFocusItem`, `MouseDelta`, `AddKeyEvent`, `AddMousePosEvent`.

**Recommendation**
- Build every kit control on those four calls. Keep all `ImGui.Internal` use in one small kit class, so a binding change touches one file.

## 4. Proving reachability headless

**Findings**
- No debug hook lists the graph [V]. Test Engine hooks compile only under `IMGUI_ENABLE_TEST_ENGINE` (`#L11040`); `IMGUI_DEBUG_NAV_SCORING` needs a native rebuild. BRUTAL has a `TestEngine` field but no engine.
- Input: `AddKeyEvent(GamepadDpadDown, true)`, later `false`. Down and up of one key queued together are trickled over two frames (`#L10267`; `ConfigInputTrickleEventQueue` defaults true, `imgui.h#L2387`). Pad nav needs `ConfigFlags.NavEnableGamepad` and `BackendFlags.HasGamepad` (`#L13434`).
- Lag: the key is read in frame N, items are scored in N, and `GetFocusID()` shows the new id from the start of N+1. A wrap lands in N+2. [V by reading]

**Recommendation**
- Per screen, the test host records the kit's control ids during a frame. For each id: `SetFocusID`, press each of four directions, run 3 frames, read `GetFocusID`. That is the graph. Assert: all controls reachable from default focus; no dead end without a way back; wrap and bumper rules hold; Activate then Cancel returns to the same focus. Repeat per resolution and scale.
- Assert ids, not pixels; one golden graph per screen catches rewiring.

## 5. Mouse affordances nav does not reach

**Findings** [V]
- Hover tooltips follow focus only via `IsItemHovered(ForTooltip)`; a disabled item has none.
- Context menus: `OpenPopupOnItemClick` checks `IsMouseReleased` plus hover (`#L12275`). No key or pad opens it.
- Drag and drop starts only from the mouse and takes over keys while dragging (`#L14526`). Drag-only controls need a focus twin.
- `BeginMenu` opens on hover (nav: Right). Double-click, middle-click, wheel: no pad twin. The stick scrolls the focused window (`#L13560`).

**Recommendation**
- Rule 1 as a table: context menu = a "More" button; reorder = Move up/down buttons; tooltip = details area; scroll = nav auto-scroll plus right-stick Action; double-click = Activate. The gallery check fails a mouse-only handler with no registered twin.
