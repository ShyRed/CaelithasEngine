# UI accessibility and usability: pad, mouse, keyboard, splash and credits

Date: 2026-12-11. Legend: [V] = fetched and checked this session; [M] = from memory, re-verify.

Scope: `docs/design/ui-and-input.md` ("Usability rules" 1-10, "Fonts and scale") and M1 slices 9, 11 and the sample. Sony and Nintendo requirements are under NDA, so console conventions come from public reporting. No GDC talks were read. Sources: XAG = `learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/<n>`; GAG = `gameaccessibilityguidelines.com`; WCAG = `w3.org/WAI/WCAG22/Understanding/<page>`.

## 1. Gamepad navigation

**Findings**
- XAG 112 [V]: focus order must follow the visual layout; in a grid, Down moves to the tile below. Linear single-axis menus wrap from last to first and back. Multi-direction grids must not wrap. Looping should be a setting. The focus graph is rebuilt when scale or resolution changes the layout.
- XAG 112 [V]: the same confirm, back and tab-switch inputs on every screen; prompts in the same screen position; a persistent way back; a default focus on every screen; focus can leave a control by the way it entered, or a prompt says how.
- XAG 113 [V]: focus is always visible, never on a hidden element. A dialog moves focus to its first control and traps it. Combine two cues (outline, fill, weight).
- XAG 107 [V]: every UI works with single, non-simultaneous presses, sliders included. Mouse activates on release and can cancel by moving away.
- Hold to confirm: **XAG 115 [V] says not to require holds to confirm destructive actions and to give alternatives.** XAG 107 and GAG say avoid holds or offer an alternative [V].
- Confirm and back: Xbox is A (south) confirm, B (east) back [V, XAG 112]. Sony reportedly made Cross confirm on PS5 in Japan too [V, news reports]. Nintendo pads put A east; how SDL reports them needs a check [M].
- Repeat rates: no public standard found; practice is about 0.4 s delay then 0.1 s [M].

**Recommendation**
- Keep spatial focus with explicit overrides for the odd cases (tabs, dialogs). Wrap only in single-axis lists, with a setting. Remember the last focus per screen and restore it on Back and on dialog close.
- Change rule 4: the default is a dialog with Cancel focused, which is fully compliant. Hold (0.6 s, progress ring) is an optional extra, and an "accessible interactions" setting turns every hold into a press.
- Confirm and Back are Actions, not buttons. Bind by label per device family (Xbox A/B, PlayStation Cross/Circle, Nintendo A/B) and draw Glyphs from the active device. Add "swap confirm and back" to settings.
- Pad repeat: 0.4 s delay, 0.1 s repeat, stick thresholds 0.5 press and 0.3 release, as named constants.

## 2. Text size and contrast

**Findings**
- XAG 101 [V] measures size as body height: pixels from the lowest descender to the highest ascender. Minimum defaults are console 26 px at 1080p (52 at 4K), PC/VR 18 px at 1080p (36 at 4K). Players can scale up to 200%. Text inside Glyphs meets the same minimum. Text blocks: at most 80 characters per line (40 CJK), 1.5 line spacing. No text baked into images except logotypes.
- Steam Deck [V]: smallest on-screen font at least 9 px tall at 1280x800, 12 px recommended, readable at 30 cm. The page says "tall", not "x-height". Glyphs must match the active device; controller-only text entry is required.
- Contrast, XAG 102 [V]: 4.5:1 normal, 3:1 large (console 52 px, PC 36 px at 1080p) and inactive text. A separate high-contrast mode must reach 7:1 for all UI. Non-solid backgrounds are measured at their least contrasting area. Logotypes are exempt.
- WCAG 1.4.6 [V]: 7:1 is Level AAA (4.5:1 large). 1.4.11 [V]: 3:1 for the visual cues of controls, their states and focus, and for meaningful graphics. Inactive components are exempt.
- APCA [V]: Lc 75 minimum for body text at 18 px/400, Lc 90 preferred, Lc 15 for non-text. It argues WCAG 2 overstates dark pairs. It is a WCAG 3 draft candidate.

**Assessment of our rules**
- Rule 7 (18 px at 1280x800) is 2.25% of window height. That scales to 24 px at 1080p: above the PC floor (18), below the console floor (26 = 2.4%). Well above Deck's 9/12 px; grounded for desktop, slightly short for a TV pad.
- Rule 8 (7:1 text) is stricter than the XAG default (4.5:1) and equals its high-contrast tier. Defensible, but it costs palette freedom. 3:1 for marks matches WCAG 1.4.11.

**Recommendation**
- State rule 7 as a ratio of window height: body height at least 2.4% when a pad is the active device or the display is a TV, at least 1.7% otherwise, never below 18 px; scale 75-200%. Measure from font metrics, not the nominal em size.
- Keep 7:1 for Light and Dark, and add a High Contrast Skin later. Alternative: 4.5:1 body and 3:1 large text, focus and marks for Light and Dark, 7:1 only on High Contrast. Decide in the slice session.
- Report APCA in the Skin test as a non-failing second opinion.
- HDR: WCAG ratios use relative luminance, so a pair composited at the same paper white keeps its ratio. The panel's black floor and flare cap it, which the engine cannot know. Test in linear light at paper white 1.0, compositing translucent panels over black and a 2x-paper-white backdrop, and test the 2x marker against its own backdrop. No formal HDR standard exists [M].

**Gotchas:** thin fonts can fail at a passing ratio [V, WCAG 1.4.6]. Fallback fonts need the same size floor.

## 3. Motion and timing

**Findings**
- WCAG 2.3.3 [V]: non-essential interaction-triggered motion can be disabled. Colour, blur and opacity changes do not count as motion unless size, shape or position changes. No duration is given.
- XAG 117 [V, search summary]: moving content can be paused. XAG 118 covers flashing.
- XAG 116 [V]: UI time limits only when essential. If one exists, it can be disabled or extended at least tenfold, with at least 20 s to extend. On-screen text can last up to ten times longer or be dismissed by input. Core gameplay timers are exempt.
- XAG 114 [V]: context help for the focused element and live setting previews, like our details area (rule 5).
- Rule 9's 150-200 ms has no primary source here [M].

**Recommendation**
- Rule 9 becomes: no menu has a time limit and nothing auto-dismisses, so toasts persist until dismissed or have a setting up to 10x. Under reduced motion drop movement and scale but keep opacity fades (shortened). Default from the OS setting where present [M].
- Auto-scrolling credits must be pausable, and the default is manual scroll (see 6).

## 4. Input

**Findings**
- XAG 107 [V]: remap all controls in game, analog and digital, including Esc and stick presses, with per-stick axis inversion, and with prompts updating. Sensitivity adjustable by at least 50%. Keyboard alone can start, configure, play and exit.
- Toggle versus hold: XAG 107 recommends toggle and auto-hold for held actions [V]. One-handed play has no fetched source [M].
- Cursor and hover: no formal guideline found. Practice [V, secondary]: track the last-used device, ignore stick drift and tiny mouse nudges, hide the cursor in pad mode, show hover and focus alike, and never lose focus (clicking empty space must not clear it).

**Recommendation**
- Input mode is one state: last device family (pad, keyboard, mouse). Hover only moves focus on real pointer movement in mouse mode, never when the layout moves under a stationary cursor. Cursor hides on pad or key input and shows on movement over 4 px. Mouse activates on release, with cancel by moving away.
- Actions (M1 slice 2) gets a per-action Toggle-instead-of-Hold option, and rebinding stores per Action, not per button.

## 5. First launch and HDR calibration

**Findings**
- XAG 112 [V]: either prompt for accessibility settings first, or meet every guideline by default and read platform settings. GAG [V]: start without several menu levels; subtitles available before any sound.
- Windows [V]: 1.0 in scRGB is 80 nits; the user's SDR white level (typically about 200 nits on desktop HDR) is read from the system and must be applied when the game composites UI itself, by multiplying by level/80. On SDR, 1.0 is the display's white.
- Windows HDR Calibration app [V, secondary]: min, max and max full-frame luminance and saturation sliders, saved as a profile that cooperating games may read.
- Common in-game screens (a symbol that must "just disappear" for peak, one that must "just appear" for black, a paper-white slider) are practice [M]; no spec.

**Recommendation**
- First launch is: splash, then main menu with Play focused. No wizard. If HDR is active and the OS gives no usable values (always on Linux, where no common API exists [M]), open the calibration screen once from the menu, skippable, repeatable from Settings. Show the paper-white slider over a live UI sample.

## 6. Splash and credits

**Findings**
- BRUTAL licence text (public NuGet package `ahwoo.brutal.core` 2026.10.4) [V], paraphrased:
  - 2.1: the copyright notice goes in the Credits screen or equivalent.
  - 2.2: the BRUTAL logo from Ahwoo's branding page is shown before gameplay (or the product's main function). It is unaltered except for scale, on screen long enough to be legible, and no less prominent than any other party's logo. Only written permission or a product without graphics is exempt.
  - 2.3: NOTICE.txt ships with every copy. 4.0: the third-party licences in the package's LICENSES folder keep applying.
  - No minimum duration is given, and nothing says whether skipping is allowed.
- Unity made its splash optional from Unity 6 [V, secondary]. No primary source on splash skipping was found; skippable logos are common [M].
- XAG 102 [V]: logotypes are exempt from contrast; credits text is not. XAG 116/117 [V]: moving text is pausable.

**Recommendation**
- Splash: show on every launch, because 2.2 reads "all copies ... prior to commencement". Total at most 3 s, at least 1.5 s at full opacity [M, our judgement]. After the hold, Confirm, Back or any key skips. Before it, input is ignored. There is no "skip after first view" state. Reduced motion keeps the fades (opacity, see 3).
- Credits: a manual-scroll screen (stick, wheel, page keys) with headings per package group, plain text at body size, full licence texts one level down at 80 characters per line. Auto-scroll, if added, is off by default and pausable.

## 7. Automated checks

| Check | Headless | Notes |
| --- | --- | --- |
| Skin contrast, APCA report | yes | Maths over Skin colours, over black and 2x white |
| Focus graph: reachable, no traps, Back path, rebuild after scale | yes | Every gallery screen, 75-200%, three resolutions |
| Body height per scale and resolution | yes | Baked font metrics |
| Clipping, two-direction scroll | yes | Pseudo-language layout |
| Reduced motion instant; no menu timer | yes | Fake clock |
| Every Action rebindable | yes | Actions is headless |
| Rendered focus contrast, Glyph legibility | nightly | Lavapipe screenshots |
| Distance legibility, HDR look, repeat feel, real pads, flashing, cognitive load | person | Release checklist |

## Consequences for M1

- `docs/design/ui-and-input.md`: rewrite rules 4, 7, 8 and 9 as above, and add the input-mode state, wrap setting, focus restore and on-release activation.
- Slice 9: focus graph, Skin contrast and text-size tests. Slice 11: splash timing and skip rule, manual-scroll Credits. Sample: Play default-focused, HDR calibration screen, settings for confirm swap, wrap, reduced motion, hold-to-press.
- Slice 2 (Actions): Toggle option, per-device Confirm and Back labels.

**Open for the slice session:** how SDL3 labels Switch and PS pads; Linux HDR white and peak sources; whether the High Contrast Skin lands in M1; pad repeat constants by playtest; platform narration (UIA, AT-SPI) is out of M1 but XAG 106 expects it; read the Ahwoo branding page for logo size rules (not fetched).
