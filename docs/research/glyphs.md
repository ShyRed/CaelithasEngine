# Glyphs research (CaelithasEngine)

Date: 2026-12-12. Scope: trademark risk of drawing face-button **Glyphs** in code, and what SDL `release-3.4.12` says about face-button labels. We are not lawyers; this is not legal advice. Legend: [V] = read in the primary source this session; [S] = secondary (a lawyer's or journalist's analysis, or a search snippet of a registry); [M] = inferred, not verified.

SDL links point at `https://github.com/libsdl-org/SDL/blob/release-3.4.12/`. The source file was downloaded and read directly, so the SDL tables are exact.

## 1. Trademarks for face-button symbols

**Findings**
- Sony has live USPTO registrations for the four shapes. Reg. 5748316 (square, triangle, circle and an X in a circle; registered 2019-05-14; colour not claimed) and Reg. 6082275 (triangle, circle, X, square in a row; Madrid filing 2018, registered 2020-06-23). Both cover game controllers and consoles. The registry pages returned HTTP 403, so the numbers and dates come from a search summary and were not checked in TSDR. [S] [Justia 5748316](https://trademarks.justia.com/876/93/x-87693096.html), [uspto.report 6082275](https://uspto.report/TM/79252718)
- Sony's legal notice calls the "PlayStation Shapes Logo" a registered trademark. We found this only in a search summary. [S] [sony.com](https://www.sony.com/en/SonyInfo/trademark/) (fetch was blocked; page not read)
- We found no EUIPO registration number. Not checked. [M]
- We could not read any Sony brand guideline on third-party use of the shapes. Sony has enforced the shapes before (O2 advertising case, England, 2003, per one summary). [S] [uspto.report](https://uspto.report/TM/79252718) (snippet only), [shieldmyshop](https://www.shieldmyshop.com/blog/2026-08-16-can-you-sell-playstation-button-symbol-merch-etsy-you-cant-trademark-a-triangle-myth-rules). A blog saying "you cannot trademark a triangle" is a title only; treat it as hearsay. [S]
- Microsoft: its general page says logos, icons and designs "can never be used without an express license". It allows truthful, unaltered name references that imply no endorsement. [V] [Microsoft trademark usage](https://www.microsoft.com/en-us/legal/intellectualproperty/trademarks/usage/general)
- We found no Microsoft registration or trade-dress claim for the coloured A/B/X/Y letters, and no Xbox page on third-party button art. Absence of a finding, not proof. [M]
- Microsoft's own Xbox certification (XR-022) scores "competitor controller buttons" in a promotional way as the worst severity. Letting users pick non-Xbox button icons in controls options is allowed. It also flags the XBOX 360 controller image where the XBOX one is due. This binds Xbox console titles, not PC. [V] [XR-022](https://learn.microsoft.com/en-us/gaming/gdk/docs/store/policies/fma/xr022-official-naming-standards)
- Nintendo: no policy on button glyphs found. Its Game Content Guidelines cover sharing videos and images, not third-party games. Its IP notice lists "Nintendo Switch" as a trademark. [V] [Guidelines](https://www.nintendo.co.jp/networkservice_guideline/en/index.html) [S] (search summary of the notices page)
- US nominative fair use (9th Circuit): the product is not readily identifiable without the mark; only as much of the mark as needed; no suggestion of sponsorship. In Tabari the defendant need only show it used the mark to refer to the trademarked good; the plaintiff then shows confusion. Other circuits differ. [S] [Tabari summary](https://h2o.law.harvard.edu/cases/4818), [circuit split](https://ideaexchange.uakron.edu/cgi/viewcontent.cgi?article=2566&context=akronlawreview)
- EU: Art. 14(1)(c) EUTMR lets a third party use a mark to refer to the owner's goods when necessary to indicate intended purpose, such as accessories, if it follows honest practices. The CJEU (C-334/22, 2024) read this strictly: putting the sign on the third party's own goods goes beyond reference. [S] [Art. 14](https://lexparency.org/eu/32017R1001/ART_14/), [emlex on C-334/22](https://emlex.it/en/two-decisions-issued-in-january-2024-by-court-of-justice-of-the-european-union-provide-strict-interpretation-of-the-limitation-of-the-effects-of-a-trademark/)
- Valve's ISteamInput docs describe `GetGlyphPNGForActionOrigin` and `GetGlyphSVGForActionOrigin`, which return a local file path from the Steam client. The API page says nothing on licence or redistribution of the art. [V] [ISteamInput](https://partner.steamgames.com/doc/api/isteaminput)
- Valve's Steam Input getting-started page offers downloadable glyph renders and a PSD "as a starting point for your own art", allows your own images, and states no redistribution terms. [V] [Getting started](https://partner.steamgames.com/doc/features/steam_controller/getting_started_for_devs)
- Valve's gamepad-emulation best-practices page says to use Steam's glyphs, or your own palette picked by controller type, with Steam's art as fallback for unknown devices. It cites a game shipping its own Xbox, PlayStation and Switch art. [V] [Best practices](https://partner.steamgames.com/doc/features/steam_controller/steam_input_gamepad_emulation_bestpractices)
- Steam Deck Verified: "On-screen glyphs must match the inputs being used"; keyboard and mouse glyphs must not show when a pad is active. Failing this gives Playable, not Verified. [V] [Deck compatibility](https://partner.steamgames.com/doc/steamdeck/compat)

**Recommendation** (legal judgement, not fact)
- Draw our own simple shapes. A plain letter in a circle is generic. Do not copy Valve's or any platform holder's artwork.
- Sony's shapes are registered as a set, in a row, so the risk is in the set. Using the four symbols as per-button labels on a PlayStation-style pad is a reference to the controller, which nominative use and Art. 14(1)(c) are meant to cover. We cannot promise it holds. Never draw the four in a row as a logo or a decoration.
- Avoid: console logos, wordmarks, platform names in UI, official colours (Sony's four-colour set, Xbox green/red/blue/yellow) and official artwork or exact outlines. Say "controller" and "Xbox-style" only in developer docs, with a trademark notice.
- Prefer a cheap hedge: let the player choose the family, and default to our own look.
- Needs legal review before a console port: the XR-022 rules above, and Sony and Nintendo certification, which we have not read.

## 2. SDL3 face-button labels

**Findings**
- `SDL_GetGamepadButtonLabel(gamepad, button)` and `SDL_GetGamepadButtonLabelForType(type, button)` return `SDL_GamepadButtonLabel`: UNKNOWN, A, B, X, Y, CROSS, CIRCLE, SQUARE, TRIANGLE. The header calls it "just the face buttons to make it easy to show button prompts". [V] `include/SDL3/SDL_gamepad.h`, [wiki](https://wiki.libsdl.org/SDL3/SDL_GetGamepadButtonLabel)
- `SDL_GetGamepadFaceStyleForGamepadType` picks one of four styles. PS3, PS4, PS5 = SONY. Switch Pro, Joy-Con left, right, pair = BAYX. GameCube = AXBY. Everything else, including Xbox 360, Xbox One, Standard and Unknown = ABXY. [V] `src/joystick/SDL_gamepad.c`
- Label per style, in `SDL_GetGamepadButtonLabelForFaceStyle`. Any button other than the four face buttons gives UNKNOWN. [V] same file

| Type | SOUTH | EAST | WEST | NORTH |
| --- | --- | --- | --- | --- |
| Xbox 360, Xbox One, Standard, Unknown | A | B | X | Y |
| PS3, PS4, PS5 | CROSS | CIRCLE | SQUARE | TRIANGLE |
| Switch Pro, Joy-Con L, R, pair | B | A | Y | X |
| GameCube | A | X | B | Y |

- `SDL_GetGamepadButtonLabel` on an open pad reads the pad's own style. A mapping can override it with a `face:` field (`abxy`, `axby`, `bayx`, `sony`) or the old hint names in the mapping string. So a pad with a custom mapping can differ from the table. [V] `SDL_UpdateGamepadFaceStyle`
- Buttons are positional in SDL3. SOUTH is the physical bottom button, so on a Switch pad SOUTH is labelled B and EAST is A. Migration guide: "The hint SDL_HINT_GAMECONTROLLER_USE_BUTTON_LABELS is ignored", and the hints list says the hint was removed because "gamepad buttons are always positional". [V] [README-migration.md](https://github.com/libsdl-org/SDL/blob/release-3.4.12/docs/README-migration.md)
- Joy-Con single and sideways: they use the same BAYX table; the code has no separate sideways labels. The `SDL_HINT_JOYSTICK_HIDAPI_VERTICAL_JOY_CONS` hint changes button numbering, not labels. [V] `src/joystick/SDL_gamepad.c` (hint use only checked by grep)
- SDL applies no regional confirm/cancel swap. The migration guide says apps "should provide a way" to swap South/East as accept and cancel. The header says to allow remapping by user preference. The migration example detects a swapped layout by testing whether SOUTH's label is B. [V] [README-migration.md](https://github.com/libsdl-org/SDL/blob/release-3.4.12/docs/README-migration.md), `SDL_gamepad.h`

**Recommendation**
- Draw by position and label from SDL: ask SDL for the label of SOUTH, EAST, WEST, NORTH, and draw that label. Never hard-code Xbox letters for a Nintendo pad.
- Keep the confirm/cancel choice in our own settings (Actions). Default to SOUTH confirm; offer EAST confirm.
- Use `SDL_GetGamepadButtonLabelForType` for the rebinding screen and tests; it needs no device.

## Consequences for M1 slice 10

What was built, in [ui-and-input.md](../design/ui-and-input.md#glyphs) and the XML docs of `Ui.Prompt` and `GlyphFamily`:

- Families: Xbox, PlayStation, Switch, generic pad, keyboard and mouse. The family follows SDL's face style per `PadType` (the table above), and the player can override it. Standard and Unknown pads use Xbox; GameCube's A, X, B, Y has no family of its own, so it uses the generic pad.
- Face Glyphs are positional, as SDL labels them: a Switch pad shows B at the bottom and A on the right.
- Xbox and Switch Glyphs draw a plain letter on a disc. PlayStation Glyphs draw our own cross, ring, square and triangle strokes, one per button. A prompt that names four face-button Actions, or a composite bound to all four, still shows the four shapes side by side, as any game's button list would; the kit never draws them as a logo or a decoration. The generic pad draws a diamond of four dots with the pressed one filled, so it implies no layout. Every Glyph uses the Skin's text and background colours, never green, red, blue and yellow or Sony's four colours.
- Confirm and Back stay the kit's own setting, `Ui.SwapConfirmAndBack`: South confirms unless the player swaps, because SDL swaps nothing by region. The `{Confirm}` and `{Back}` markers follow it.
- Keyboard and mouse Glyphs show only while keys or the mouse are the Active Device, whatever the override (the Steam Deck rule above).
- Glyphs are code, not Assets, so they have no Provenance entry. Platform names appear only in developer docs and in the `GlyphFamily` names, never as words a player reads, and those docs carry a trademark notice.
- Console ports: get legal review and read the platform holders' requirements first.
