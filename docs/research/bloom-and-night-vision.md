# Bloom and night vision research (CaelithasEngine) - 2026-12

Date: 2026-12-14. The sources this left open are read in [bloom-and-night-vision-sources.md](bloom-and-night-vision-sources.md), which also lists what they changed. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: bloom, glare around the sun, local exposure and scotopic vision, for M3. They run on the pre-exposed FP16 Scene Target before the AgX tonemap. Exposure, metering and adaptation speeds are in [exposure.md](../design/exposure.md) and [auto-exposure.md](auto-exposure.md); paper white, peak and AgX in [hdr-output.md](../design/hdr-output.md); sun and star splats in [sky-objects.md](sky-objects.md). Budget: under 0.4 ms in total at 1440p.

## 1. Bloom

**Findings**
- [V] Call of Duty: Advanced Warfare (Jimenez, SIGGRAPH 2014) filters a down chain with a 13-tap kernel and adds the up chain with a 3x3 tent. The author's page links the slides; its comments say a PBR scene needs no threshold, as a layer weight near 0.04 makes only very bright pixels bloom. https://www.iryoku.com/next-generation-post-processing-in-call-of-duty-advanced-warfare/
- [V] Kernel weights (LearnOpenGL's transcription): centre 0.125, four corners 0.03125, four edge midpoints 0.0625, four inner taps 0.125. They sum to 1. The tent is 1-2-1 / 2-4-2 / 1-2-1 over 16. Karis average, `1 / (1 + luma)` per 2x2 group, on the first down step only, stops single hot pixels flickering. Mix weight 0.04, useful range 0.03 to 0.15, 5 to 6 mips. The article states no code licence. https://learnopengl.com/Guest-Articles/2022/Phys.-Based-Bloom
- [V] Unreal's standard bloom is added to the scene, is "not energy conserving" and brightens the image. Convolution bloom (FFT, from a kernel image) is energy conserving, but is meant for cinematics or high-end hardware; the page gives no cost. https://dev.epicgames.com/documentation/en-us/unreal-engine/bloom-in-unreal-engine
- [V] Unreal's threshold is in luminance units with a one-unit transition, and -1 turns it off. Same URL. [V] UE 4.8 changed the default threshold to -1 (off) and the intensity to 0.675. https://www.froyok.fr/blog/2021-12-ue4-custom-bloom/
- [V] On a Radeon 5600 XT at 1080p, a Call of Duty-style chain costs 0.72 ms against 0.79 ms for UE4's default. The author replaces the add with a lerp in the tonemapper and keeps intensity at 0.3 or less. Same Froyok URL.
- [calc] The 13 weights sum to 1 (0.125 + 0.125 + 0.25 + 0.5), so one level keeps energy. A sum of N levels needs a divide by N, or per-level weights summing to 1.
- [calc] Cost by bandwidth: about 80 MB of FP16 traffic for 6 mips at 1440p, 0.05 ms at 1.8 TB/s. Scaling Froyok's 0.72 ms by pixels (1.78x) and bandwidth (288 to 1790 GB/s) gives 0.2 ms. Expect 0.1 to 0.2 ms.

**For us**
- [A] Use the Call of Duty chain, in compute or graphics, FP16 mips. Mip count keeps the base radius constant in angle: 6 at 1440p, 7 at 2160p.
- [A] Energy conserving: `out = scene * (1 - s) + bloom * s`, where `bloom` is the chain's sum divided by N. No threshold in Photoreal; Karis on the first level only.
- [A] The pass reads the Scene Target after the `exposure` pass, so bloom never biases metering.
- [A] No FFT convolution: it is built for cinematics, and the budget has no room.

## 2. Glare around the sun

**Findings**
- [V] Spencer et al. 1995 is the glare filter Jensen 2001 uses as the star flare, and it fits Navarro and Losada's eye measurements. https://graphics.stanford.edu/~henrik/papers/nightsky/nightsky.pdf
- [V] Ritschel et al. 2009 convolve the whole image with the eye's PSF by FFT, where older work drew a billboard on each bright pixel. On a GeForce 8800 GTX, billboards ran 52.4 fps and the convolution 30.2 fps. Building a dynamic PSF took 9 ms at 256 squared and 55 ms at 1024 squared. They warn that glare is personal and say to choose moderate values. https://ihrke.github.io/papers/Ritschel2009glare.pdf
- [A] The eye's PSF is fixed apart from pupil size, so a static PSF made once (Seed in, texture out) costs nothing at run time.

**For us**
- [A] The sun only. A PSF texture (256 squared, RGBA16F for the colour fringe) drawn as one additive quad at the sun's position, after the `exposure` pass and before bloom. Whole-image convolution is out: it costs milliseconds and the sun is the only source that needs it. Lamps and moons stay with bloom.
- [A] Make the PSF a **Generator** (Spencer's four parts: lenticular halo, ciliary corona, veil, needles), normalised to sum 1, with a golden. Scale the quad by the sun's visible fraction and a Shading Preset strength.
- [A] Visible fraction: 16 depth taps around the sun, smoothed with a 0.15 s time constant. In a forest, canopy gaps would otherwise make the glare strobe (see section 6).
- [A] HDR: the quad adds before the tonemap, and AgX saturates at the headroom ([hdr-output.md](../design/hdr-output.md)), so glare cannot pass peak. Clamp the quad to the FP16 range and keep its integral small, since MaxFALL counts it.

## 3. Local exposure

**Findings**
- [V] Unreal has two methods: Bilateral (a base layer, whose contrast is cut) and Fusion. Highlight and Shadow Contrast suggest 0.6 to 1, Blurred Luminance Blend 0.4 to 0.6, Detail Strength 1. https://dev.epicgames.com/documentation/en-us/unreal-engine/auto-exposure-in-unreal-engine [S] Defaults are all identity (contrasts 1, detail 1, blend 0.6, kernel 50%): https://github.com/WeakKnight/LocalExposure/blob/main/docs/unreal-local-exposure.md
- [V] Sucker Punch (Patry, Advances 2021): a bilateral grid of log luminance, 64 x 32 x 64, blended 40% bilateral and 60% Gaussian, `I_o = c (B - M) + d (I_i - B) + M`. About 250 us on a base PS4 at 1080p, and it "fits alongside" histogram generation. https://advances.realtimerendering.com/s2021/jpatry_advances2021/index.html
- [V] Wronski 2022, Exposure Fusion (Mertens 2007 for synthetic exposures): three exposures, run at quarter resolution and guided-upsampled. The cost is mostly tonemapping each exposure. It targets LDR, can halo or wash out, and he measured nothing. His demo is public domain. https://bartwronski.com/2022/02/28/exposure-fusion-local-tonemapping-for-real-time-rendering/
- [calc] Forest noon: sunlit leaf 100 klx gives 6 400 cd/m2 at albedo 0.2, and a floor in 3% shade is 5 stops below it, well inside the 16 or so stops AgX holds.

**For us**
- [A] A forest does not need it. The sky-to-understory ratio is the hard part and the tonemapper holds it. Ship the bilateral grid, default identity (off), as a Shading Preset hook and a Preview tool control.
- [A] Prefer the grid over Fusion: it has a measured cost and works in HDR. The grid can fill from the same 1-in-4 pixels the histogram reads. Apply the offset as a per-pixel factor on RGB, so hue stays.
- [A] Expect 0.05 to 0.1 ms (Sucker Punch's 250 us scaled by pixels and bandwidth, about 0.05).

## 4. Scotopic vision

**Findings**
- [V] Jensen 2001 tonemaps night with Ward's histogram method, then applies a blue shift on XYZV images (V is scotopic). It names the shift as "very important". https://graphics.stanford.edu/~henrik/papers/nightsky/nightsky.pdf
- [S] Thompson et al. 2002 write the shift as `c_night = k V c_blue`, with k and c_blue chosen by eye, and add noise and acuity loss. https://www.cis.rit.edu/people/faculty/ferwerda/publications/jgt02_paper.pdf.
- [V] Kirk and O'Brien 2011 model the rod response in opponent space. Patry gives a real-time form: LMS plus rod from RGB, `g = rsqrt(1 + lmsr)`, then add the rod term scaled by g. The matrices are not in the talk. https://advances.realtimerendering.com/s2021/jpatry_advances2021/index.html
- [V] Mesopic below about 3 cd/m2, cones lose sensitivity. https://www.cl.cam.ac.uk/~rkm38/pdfs/wanat14lum_retargeting.pdf [S] CIE 191:2010 (MES2): mesopic between 0.005 and 5 cd/m2 with `m = 0.3334 log10(L) + 0.767`, 0 below and 1 above. It needs an adaptation luminance, which it does not define. https://cie.co.at/eilvterm/17-21-035
- [calc] `m` is 0 at 0.005 and 1.00 at 5. Full Moon on grey (0.0178 cd/m2, [auto-exposure.md](auto-exposure.md)) gives m = 0.18, so 82% scotopic. Twilight at 0.5 gives 0.67.
- [V] Scotopic luminance from XYZ is Larson et al. 1997's `V = Y (1.33 (1 + (Y + Z) / X) - 1.68)`, not Durand and Dorsey's. The blue tint (1.05, 0.97, 1.27) is Durand and Dorsey 2000's, xy (0.3, 0.3) on an NTSC display; in Rec.709 it is (1.039, 0.962, 1.261), luminance 1. Sources in [bloom-and-night-vision-sources.md](bloom-and-night-vision-sources.md#1-scotopic-luminance-and-the-blue-tint).
- [V] Dark adaptation takes 5 to 8 min to the rod-cone break and 40 min to level off. https://www.webvision.pitt.edu/book/part-viii-psychophysics-of-vision/light-and-dark-adaptation/

**For us**
- [A] Colour weight `s = 1 - m(L)`, with `L = max(L_adapt, L_pixel)`. `L_adapt = 0.18 / Scale` of the adapted Exposure (metering aims the mean at 0.18, [calc]). `L_pixel = Y / Scale`. A lamp then stays warm in a dark scene, and a shadow at noon never turns blue.
- [A] Output `lerp(c, V' * tint, s)`, with V' scaled so luminance is kept. Not Kirk's full model: its matrices are not in any source I fetched. Revisit with the Berkeley report (EECS-2011-91).
- [A] No second adaptation state. L_adapt follows the adapted EV, so colour loss tracks dark speed (1 EV/s, [exposure.md](../design/exposure.md)): minutes compressed to seconds. A slower rod state is a later Shading Preset option.
- [A] Skip acuity loss and noise in M3: they cost a blur and a grain pass for little in a forest at night.
- [A] It lives in the final pass, fused with the tonemap: a few multiply-adds, about 0.01 ms.

## 5. Shading Preset hooks

- [A] One `PostEffects` record per **Shading Preset**: bloom (strength, threshold, knee, tint), glare strength, local exposure (two contrasts, detail), scotopic strength.
- [A] Photoreal: strength 0.04, threshold off, glare on, local exposure off, scotopic on.
- [A] Anime: threshold 1.0 (paper white, in Scene Target units) with knee 0.5, strength 0.15, tint allowed, glare off, scotopic 0 (colour stays).

## 6. Accessibility

- [V] WCAG 2.3.1: no more than three flashes in one second, or below the general and red flash thresholds. https://www.w3.org/WAI/WCAG22/quickref/ [S] summary: https://accessibility.build/wcag/2-3-1
- [A] The risks are the glare through leaves, bloom on a flickering source, and a fast EV swing. Glare, bloom intensity and local exposure are all smoothed in time (glare 0.15 s). Ritschel's moving lashes are not used.
- [A] A reduced-motion setting turns off glare changes (a fixed visible fraction), caps both adaptation speeds at 1 EV/s, and keeps star twinkle off ([exposure.md](../design/exposure.md)).
- [A] A setting for each effect: bloom, glare, local exposure, night colour.

## Choices this drives

- **Bloom:** Call of Duty 13-tap down, tent up, Karis on level 0, lerp mix, mips by height, FP16. Default 0.04. Budget 0.15 ms.
- **Sun glare:** one static PSF quad from a pure **Generator**, scaled by smoothed sun visibility. Budget 0.02 ms. No whole-image FFT.
- **Local exposure:** bilateral grid, identity by default. Budget 0.06 ms when on.
- **Scotopic:** CIE 191 `m` on max(adapted, pixel) luminance, luminance-kept blue tint, in the final pass. Budget 0.01 ms.
- **Total:** about 0.24 ms, 0.4 ms with margin. Measure on the RTX 5090 with [gpu-timing.md](gpu-timing.md).
- **Order:** scene, `exposure` count, glare quad, bloom, final pass (local exposure, scotopic, AgX, UI).
- **Tests:**
  - Bloom reference: a CPU twin of the chain keeps an impulse's energy (sum 1 within 1e-4) and a flat image flat; one theory over mip counts.
  - Scotopic as a pure function: `m` is 0 at 0.005, 1 at 5, never falls; luminance is kept for every colour (CsCheck); above 5 cd/m2 it is the identity.
  - Local exposure at contrast 1 and detail 1 is the identity.
  - Goldens: the night Dawn scene with and without scotopic, an Anime threshold bloom, the sun glare PSF.
- **Licences:** all code is written from published taps and formulas. Unreal is not borrowed. Wronski's demo is public domain. LearnOpenGL states no licence, so only the tap weights are used.
- **Design changes:** [exposure.md](../design/exposure.md) "Not done" and "Metering" (L_adapt); [hdr-output.md](../design/hdr-output.md) pass order; roadmap M3 row.
