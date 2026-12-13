# Dawn sample research (CaelithasEngine) - 2026-12

Date: 2026-12-13. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source or search summary (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: how the Dawn sample presents its pre-dawn start and the passage to sunrise (Universe Time rate, start offset, time warp), and motion comfort for its Ground Camera on a locally flat Surface. Exposure is in [auto-exposure.md](auto-exposure.md); the sky is in [sky-objects.md](sky-objects.md).

## 1. Day length in shipped games

**Findings**
- [V] Minecraft: one day is 24,000 ticks, about 20 real minutes, so time runs 72x. Sunrise and sunset take 50 s each, day 10 min, night 8 min 20 s. Sleeping in a bed (singleplayer) jumps the clock to dawn. https://minecraft.wiki/w/Daylight_cycle
- [S] Skyrim: default timescale 20 (1 real minute = 20 game minutes, a 72-minute day). A console command changes it; 1 is real time. UESP, https://en.uesp.net/wiki/Skyrim:Console (search summary; the Skyrim:Time page returned 403).
- [S] Red Dead Redemption 2: players report about 2 real minutes per game hour (30x). Steam forum posts only, so weak: https://steamcommunity.com/app/1174180/discussions/0/3266807987598965545
- [S] Morrowind's rest menu skips 1 to 24 game hours at once. https://en.uesp.net/wiki/Morrowind:Time
- [A] Open-world games sit between 12x and 72x. Nobody ships 1x as the default clock; day-night is a show, so it is sped up until the sky visibly moves within a minute.

**For us**
- [calc] The Sun and Moon cross about 15 deg per hour (the Moon about 14.5). A 5 deg Moon takes about 20 min of Universe Time to clear the horizon, so at 20x it rises in about a minute; at 1x a player waits 20 minutes for it.
- [calc] Moonrise 3 h before sunrise: at 20x that is 9 min real; at 300x it is 36 s.

## 2. Skipping, fast-forward and warp

**Findings**
- [V] Minecraft and Morrowind skip through a menu or a bed: one jump, no view of the passage.
- [S] Kerbal Space Program has stepped warp, 1x, 5x, 10x, 50x, 100x, 1000x, 10000x, 100000x, chosen by buttons or keys, with the factor shown top-centre and as arrows by the mission clock. It is unavailable while thrusting or in atmosphere. Its changelog says warp "smoothly" eases to the new rate. https://wiki.kerbalspaceprogram.com/wiki/Time_warp (search summary: the page itself was blocked), changelog via https://www.scribd.com/document/249394723/kerbal-space-program-manual
- [S] KSP offers "warp to" a target, which stops short of it (reports disagree: 90 s or 1 day before a maneuver). Same pages; unverified.
- [V] XAG 117 (Visual distractions and motion settings): let players pause or stop moving content and customise camera settings. https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/117
- [M] WCAG 2.3.1: no more than three flashes per second; a fast sweep of dawn light is not a flash but must not strobe. https://www.w3.org/TR/WCAG22/#three-flashes-or-below-threshold
- [M] Time-lapse photography keeps exposure fixed or smooths it ("deflicker"), because per-frame metering pumps. Same cause for games: an adaptation speed in EV per second meets a scene that now changes in EV per second of warped time.

**For us**
- [A] Our case wants to watch the Moon rise and the sky brighten, so a skip menu would hide the sample's point. A warp keeps the view live.
- [calc] Twilight from sun elevation -6 deg to 0 deg is about 24 min of Universe Time and lifts luminance by roughly 10 EV. At 300x that is 4.8 s, about 2 EV/s, near the adaptation speeds listed in [auto-exposure.md](auto-exposure.md); at 60x it is 24 s, about 0.4 EV/s, comfortably inside them. [M] for the 10 EV figure.
- [A] Exposure adapts on frame (real) time, so warp does not speed the eye. That is right for the eye but means high warp through twilight makes the exposure lag. The fix is to cap warp near the Sun, not to speed adaptation.
- [A] Hold or toggle: KSP toggles by step. The repo already records that XAG advises against required holds ([m1-first-light.md](../plans/m1-first-light.md), usability rule 4; not re-fetched here), so toggle is the default and hold is an option.

## 3. Walking speed, acceleration, turning

**Findings**
- [S] Oculus VR Best Practices Guide (2014): acceleration is a visual-vestibular mismatch; vection is a major cause of simulator sickness; matching human walking speed (about 1.4 m/s walk, 3 m/s jog) is advised, at least as an option; moving or rotating the horizon is discomforting. https://s3.amazonaws.com/arena-attachments/238441/2330603062c2e502c5c2ca40443c2fa4.pdf (search summary)
- [V] Meta Locomotion Best Practices: keep acceleration events brief and infrequent; match avatar speed to real walking and running; control camera elevation; use soft camera collisions; offer smooth turning as opt-in with speed and acceleration tuned. It gives no numbers. https://developers.meta.com/horizon/design/locomotion-best-practices/
- [S] Orendurff et al. 2004 (J Rehabil Res Dev): vertical centre-of-mass travel is 2.7 cm at 0.7 m/s and 4.8 cm at 1.6 m/s (about 4.4 cm at 1.2 m/s). Natural step frequency is about 1.8 Hz (Pachi and Ji 2005, 400 walkers). https://www.rehab.research.va.gov/jour/04/41/6/orendurff.html
- [S] Chen, Chen and So 2011: oscillating a scene raises vection and nausea against a stationary control. Viewpoint jitter and oscillation also raise vection in laboratory flow displays (Palmisano et al., Springer APP 71(8); Frontiers Psychol 2015). https://www.ieda.ust.hk/dfaculty/so/pdf/Chen-et-al-2011-EHF2011.pdf
- Not found: a controlled study of head-bob amplitude in desktop first-person games. All the sickness evidence is from VR or large-field displays.

**For us**
- [A] The VR advice is stricter than a desktop window needs. A desktop player sits in a fixed room and the display fills a small part of the view, so we take the direction (fewer abrupt changes, no roll) but allow short ramps. Sources disagree on instant speed: VR guides want gentle onset, desktop players expect direct control. A ramp of about 0.2 s serves both.

## 4. Head bob and camera height

**Findings**
- [V] XAG 117 names camera shake and head bob and asks that games avoid them or offer an off switch; an older version (v2.5, 2021) said the same. Its examples include the Elder Scrolls Online first-person head-bob setting. Same URL as above.
- [S] Game Accessibility Guidelines: set an appropriate default FOV for the viewing environment and allow adjusting it; offer to disable any difference between controller and camera movement. https://gameaccessibilityguidelines.com/full-list/ (search summary)
- [S] Half-Life's classic view bob scales with horizontal speed and is clamped (4 up, -7 down in its code) on a sine of a cycle timer: a bob is a speed-scaled sine, not a physical model. https://twhl.info/wiki/Tutorial:_View_bobbing:_Part_1
- [calc] Real walking at 1.4 m/s: about 4.5 cm peak to peak at about 1.8 Hz. A game bob of that size adds the oscillation the studies above link to vection.

**For us**
- [A] Head bob adds nothing a sample needs, and every accessibility source asks for an off switch. Default off; if the sample has it, it is one setting, vertical only, and reduced motion forces it off.
- [A] Terrain steps are not gait. A Ground Camera that follows sampled ground one-to-one jumps by the terrain's height step; Meta's "control camera elevation" and "soft camera collisions" point to smoothing height, and a critically damped follow with a short time constant reads as walking rather than as a fast view bob.
- [A] Up is the local vertical, from the planet centre. At 6,360 km radius and 1.4 m/s, the vertical turns about 1.3e-5 deg/s, invisible, but the camera must still re-derive up each frame or yaw and roll drift on long walks. Roll is zero by construction.

## 5. Field of view, mouse look, pitch

**Findings**
- [S] Wikipedia: consoles about 60 deg and PC 90 to 100 deg, both horizontal in most cases. Games rarely say which axis. https://en.wikipedia.org/wiki/Field_of_view_in_video_games
- [calc] `horizontal = 2 atan(tan(vertical / 2) * aspect)`. At 16:9, 60 deg vertical = 91 deg horizontal, 65 = 97, 70 = 102, 90 = 121.
- [S] Calculator guides advise 60 to 85 deg for TV at couch distance and 90 to 110 deg horizontal for a close monitor. Consumer pages, not studies; they disagree with each other by 10 to 20 deg.
- [S] Toet 2008 (TNO): a desktop simulation with image scale 0.5 or 2.0 gave more sickness than 1.0, so large mismatches between rendered and physical FOV hurt. https://publications.tno.nl/publication/34606587/yP0Sml/toet-2008-cybersickness.pdf (search summary)
- [V] XAG 117 cites Minecraft (FOV up to 110 deg) and Halo Infinite as examples of adjustable FOV.

**For us**
- [A] Store vertical FOV: it does not change with window shape in the way the horizontal does, and the sky, Moon and Sun sizes are then stable. Show the horizontal value in Settings.
- [A] Mouse look is raw, 1 to 1, with no smoothing or acceleration (lag is its own comfort problem). Pitch limit just short of the pole avoids the look-up singularity.

## Choices for the Dawn sample

1. **Universe Time runs at 20x by default.** It matches Skyrim's timescale and sits inside the 12x to 72x band; a 5 deg Moon clears the horizon in about a minute, the Sun follows about 9 min real later.
2. **The player starts 30 min of Universe Time before moonrise** (90 s real at 20x), so the first minute is calm real-time-scale sky, the Moon rises in view, and nothing is skipped or hidden at the start. (Sources do not give a number; this is our call.)
3. **Time warp is an Action, a toggle by default**: press to warp at 300x, press again to return to 20x. A Settings switch turns it into hold-to-warp. Toggle is the default because XAG advises against required holds; KSP also toggles, in steps.
4. **Warp ramps in log-rate over 1.0 s** both up and down (KSP eases its steps), so the sky never jumps rate. The Universe Time rate is a smooth function of real time; Scripted Runs set the rate directly.
5. **Warp is capped at 60x while the Sun is above -6 deg elevation** (twilight and day), by 1.0 s ramp. At 300x twilight lifts about 2 EV/s, at 60x about 0.4 EV/s. [calc]
6. **Auto exposure adapts on real time, not Universe Time**, as it already does, so warp does not speed the eye. The cap in choice 5 is how the sample avoids exposure lag; no extra adaptation speed.
7. **A small readout shows the current rate and the clock** (such as "300x") top-centre while it differs from the default, like KSP; it fades under reduced motion. No full-screen overlay and no fade to black.
8. **No head bob.** An optional Settings switch (default off, forced off by reduced motion) adds a vertical-only sine of 1.5 cm amplitude at 1.8 Hz times speed over 1.4. No roll, no sway.
9. **Ground height is smoothed**: critically damped follow of the sampled ground with a 0.12 s time constant. Eye height is fixed at 1.7 m above it.
10. **Walk 1.4 m/s, sprint 3.0 m/s** (Oculus guide's walk and jog). Speed ramps with an exponential approach of 0.15 s time constant onto the target and 0.10 s to stop. Sprint is a held Action with a toggle option, as in choice 3.
11. **Turn speed**: stick and keys turn at 90 deg/s at full deflection, with a 0.2 s ramp; mouse look is 1 to 1, unsmoothed. A Settings slider scales stick, key and mouse sensitivity. Meta calls smooth turning an opt-in, in VR; on a desktop screen we keep it on, and say so.
12. **Up is the local vertical, roll is zero.** Pitch is limited to +-85 deg. The Ground Camera re-derives up from the planet centre each frame and carries yaw across the curvature.
13. **Vertical FOV default 65 deg** (97 deg horizontal at 16:9), with a Settings slider of 50 to 90 deg in 5 deg steps, showing the horizontal figure beside it. Sources disagree (consoles about 60 horizontal; PCs 90 to 110 horizontal); 65 vertical sits at the top of the TV range and the bottom of the PC range, and the slider covers the rest.
