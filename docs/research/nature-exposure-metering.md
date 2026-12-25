# Nature #248: why the meadow lands dark against photographs

Date: 2026-12-20. Part of the [nature foundation index](index-nature-foundation.md). Issue #248; builds on [exposure.md](../design/exposure.md), [auto-exposure.md](auto-exposure.md) and [nature-forest-light.md](nature-forest-light.md#3-exposure). Research only: the look is the maintainer's decision.

Tags: [V] read at the cited source or in our code this session, [S] a secondary source, [M] memory, unverified, [calc] our arithmetic, [A] our assessment, [run] the check below.

## 1. Why the sheets look dark and +1 EV looked weak

**The stills were HDR, and the sheets decode them as SDR** [V, run]:

- **The stills were never SDR.** `RenderingSettings.Hdr` defaults to `HdrMode.Auto`, so on an HDR display every `--screenshot` is a 16-bit PQ PNG in Rec. 2020 (`cICP` 9/16/0/1), as `Screenshot` documents. The pinned "SDR" had no switch behind it (#251). N10a's final stills are such PNGs.
- **The sheet tool ignores the colour space** (#252). It decodes with SkiaSharp's `SKCodec`, which ignores `cICP`, so a PQ code value lands on the sheet as an sRGB code value.
- **The numbers match.** Read that way, our Meadow stills give sky 79.5 → 94.5 and ground 69.8 → 84.6 (mean codes) for +1 EV. N10a's B2 sheet shows 79.5 → 93.8 and 67.9 → 81.3.
- **What it does to a sheet** [calc]: Middle Grey at 80-nit paper white is 14.4 nits, PQ code 0.33, so it shows as sRGB code 84 instead of the 118 SDR AgX gives. That is about a stop darker. Near grey, one real stop moves 15 codes, which read as sRGB is +0.50 EV (+0.53 a stop lower). So **a full +1 EV shows as about +0.5 EV**. Measured on the sheet's mean codes and taken back through the AgX toe, that is the +0.45 EV reported. It is roughly half of SDR's contrast: the "dark and grey".
- **The same scene in SDR** [run] (`HdrMode.Sdr`, 8-bit sRGB): the Meadow sky averages code 105.7 and the ground 87.4, against 79.5 and 69.8 on a PQ-as-sRGB sheet. +1 EV takes them to 140.9 and 120.1. The SDR still shows a blue sky and a lit meadow, unlike any N10a sheet.
- **What is not affected**: 8-bit stills (N9b's, for example) and the photographs, which are JPEGs.

**+1 EV was a full stop in the game** [run]: the meter went from 14.699 to 13.705 at Edge and from 14.824 to 13.829 at Meadow, and the linear Meadow still brightened by 0.99 EV. Neither stop reaches `MaxEv100 = 15`, so the clamp is not the cause. Compensation acts as the code says (§2).

## 2. The exposure path, from the code

- **Metering** [V] (`ExposureMeter.TryMeter`): the `exposure` pass counts every second pixel of each axis of the pre-exposed Scene Target into 128 log2 bins. The CPU takes the mean log2 luminance of the pixels *ranked* between `LowPercentile` 0.6 and `HighPercentile` 0.95: the brightest 40% of the frame, less its brightest 5%. That mean goes to Middle Grey (0.18). Target EV100 = scene EV − `Compensation` − curve, clamped to `MinEv100`..`MaxEv100`.
- **The sample's settings** [V] (`DawnScene.cs:224`): `MinEv100 = −4`, `MaxEv100 = 15`, `ForestCurve = (−2, −2), (0, 0)`, `Compensation` 0. The curve's input is the band's mean against a grey card in the open light (`AmbientLight.sh[0].w`). It is flat at 0 for a scene as bright as open ground or brighter, so **it can darken a forest but never lifts a meadow**.
- **What the band holds at our stops**: with the camera 8° up and a 65° field of view, the horizon sits about 61% down the frame [calc]; at Meadow the sky fills 61% of it [run]. So the 60th-to-95th band is all sky, and no ground pixel enters the mean. The meter exposes the sky to grey, and the ground falls under it by the sky-to-ground ratio.
- **Why the band is there** [V] (exposure.md, "Metering"): the band moved from 75 to 60 in M3 slice 21, chosen on the *dawn* goldens to keep the sun out and the horizon glow from clipping, at a time when the ground lacked sky ambient. The daytime meadow was never a tuning scene.
- **Adaptation and settling** [V]: compensation sits inside the target, the curve's input does not move with exposure (both sides are pre-exposed alike), and `--settle` waits until the EV moves under 0.01 EV/s over two half-second windows (`ExposureSettle`). So a settled +1 EV is a full stop, unless the clamp binds.

## 3. The check: metering with and without the sky

[run] Pinned settings (1920×1080, High, Render Scale 67%, Photoreal, TAA), on a laptop RTX 3070 (115 W), main at 7bce57c, which has no clouds yet. The first stills were HDR (§1). The meter numbers do not depend on the output, and SDR reruns logged the same values. A temporary patch, never committed, logged the meter twice a second. A linear still (Clip tonemapper, no bloom or glare) was metered by rows; paper white came out as 80 nits by matching the logged whole-frame mean.

**Meadow, sunrise+150m** (sun in view, sky 61% of the frame, horizon at row 665). EV100 settles at 14.82.

| Metered over | EV against Middle Grey |
| --- | --- |
| 60th–95th band (what the game meters; all sky) | 0.00 |
| Sky rows, mean | −0.38 |
| Whole frame, mean | −0.69 |
| Ground rows, median | −1.03 |
| Grey card in the open light (relEv +1.06; curve 0) | −1.06 |
| Ground rows, mean | −1.19 |

So metering the ground, or the open light, would expose **1.06 to 1.19 EV brighter**. Metering the whole frame would expose 0.69 EV brighter. The sky's share is worth more than a stop, the threshold #248 set.

Absolute values [calc, L = value · 1.2 · 2^EV]: the open light is 52.6 klx on level ground, the ground 2,750 cd/m² (luminous reflectance about 0.16, within grass's range), and the sky rows 4,800 cd/m². **The sky is only 0.8 EV brighter than the ground**, so the frame has little range for any exposure to work with.

**Edge, sunrise+330m.** EV100 settles at 14.70, unclamped. The dark treeline pulls the band under the open light (relEv −0.57), so `ForestCurve` darkens the meadow by 0.57 EV. The whole-frame mean sits 1.31 EV under grey. The curve was meant for a forest's interior: at the edge it bites on open ground.

**Against the photographs.** This light is about 1 EV under midday. A photographer's matrix or ground reading would give about 13.6 to 14.1 here (§4: the photographs' 14 to 15.3, less that EV), against our 14.82.

## 4. Measured numbers to compare with

**Photographers' exposures** [V, EXIF of the Commons originals via the Commons API, 2026-12-20]. Each one is the Reference Set photograph named.

| Photograph (library file) | EV100 | Metering, bias | Time |
| --- | --- | --- | --- |
| cumulus_scattered-prairie | 15.0 | centre-weighted, 0 | May, 12:06 |
| cumulus_meadow-bright | 15.0 | matrix, 0 | May, 15:46 |
| cumulus_scattered-humilis | 15.0 | matrix, 0 | May, 16:26 |
| cumulus_plateau-flat-bases | 14.9 | matrix, 0 | April, 11:37 |
| cumulus_sun-side | 14.6 | matrix, 0 | May, 15:49 |
| cumulus_meadow-broken-cover | 15.3 | spot, 0 | May, 14:18 |
| cumulus_warm-light-haze | 13.9 | matrix, 0 | May, 16:25 |
| meadow_dense-mown | 14.0 | matrix, 0 | July, 16:12 |
| meadow_flower-drifts | 14.4 | average, −0.8 | May, 17:57 |
| forest-edge_path-to-edge | 14.0 | matrix, 0 | September, 12:30 |
| meadow_hay-bale (low sun) | 12.8 | matrix, 0 | November, 15:24 |

So sunlit meadows under cumulus were shot at **EV100 14 to 15.3**, almost all on matrix metering with no bias. The one low-sun frame sits at 12.8.

**Camera and standard values**:

- Sunny 16 is EV100 15; hazy sun 14; at sunset 12; side light −1 EV and backlight −2 EV against frontlit (Wikipedia's EV table, after ANSI PH2.7) [S]. A reflected meter's K = 12.5 gives L = 2^(EV − 3) cd/m² at a mean exposed to the meter's grey [S].
- Green grass albedo about 0.25 broadband [S, Wikipedia "Albedo"]. Its visible (luminous) reflectance is lower, since chlorophyll absorbs red and blue [S]. Sunlit grass at EV 15 is a few thousand cd/m² [calc].
- Centre-weighted meters put 60 to 80% of the weight on the centre [S]. Matrix and evaluative meters recognise a bright top band as sky. Nikon's highlight-weighted mode exposes about 1.3 stops darker than matrix on a scene with bright highlights [V, Nikon USA]. Adams placed "average dark foliage" at Zone IV, one stop under grey [S].

**Engines** [V unless marked]:

| Engine | Default metering | Band | Sky handling |
| --- | --- | --- | --- |
| Unity HDRP (`Exposure.cs`) | Center Weighted | histogram 40% to 90% | none by default; Mask Weighted and Procedural Mask, with an EV100 cut-off |
| Bevy (`AutoExposure`) | whole frame | filter 10% to 90% | none by default; `metering_mask` texture |
| Unreal | histogram | suggested Low 70–80, High 80–95 (docs give no defaults) | none by default; Metering Mask texture |
| Godot | scene average | none documented | none |
| Ours | whole frame | 60% to 95% | none |

No engine found excludes the sky by default. All of them offer a mask for it. Ours meters the brightest band of any default seen except Unreal's suggested range [A].

**Gaps**: horizontal illuminance by sun altitude, absolute clear-sky luminance, a source for graduated-ND practice, and Frostbite's §5.1 were not read this session. CIE S 011 and NIST NBSIR 85-3251 are the routes.

## 5. Options

| Option | Cost | Effect | Risk |
| --- | --- | --- | --- |
| A. Fix the captures first: a real SDR switch for Scripted Runs (`Hdr = Sdr`), and the sheet tool tone-maps or refuses PQ stills | a flag in the sample or engine and a check in `sheet.cs` | sheets show the game as an SDR player sees it: about a stop brighter, with twice the contrast (#251, #252) | none; needed before any look decision |
| B. Leave the metering | none | the ground stays 1.0 to 1.2 EV under grey at Meadow | the frame stays darker than photographs, once A shows it right |
| C. Lower or widen the band (40–90 as in HDRP, or 10–90 as in Bevy) | one default, plus golden recaptures | 10–90 gives about +0.67 EV at Meadow (the whole frame's −0.69 minus the meter's lean) | the dawn goldens shift; the band was tuned for dawn (exposure.md) |
| D. Meter the ground: weight sky pixels down (depth at the far plane) | `exposure.slang` reads depth, two weights; tests | up to +1.19 EV at Meadow; independent of how much sky is in view | a frame of all sky needs a floor; splitscreen shares the histogram |
| E. Meter the open light: `CompensationCurve` of slope 1 everywhere (an incident meter, as `ExposureTests` already checks) | the sample's curve, one line | +1.06 EV at Meadow; Edge already meters this way (its relEv lies on the curve's slope) | the scene's own brightness no longer counts; snow and night need the clamp and the forest points |
| F. Key `ForestCurve` lower (for example points at −3 and −1) so a treeline does not trigger it | one line in the sample | +0.57 EV at Edge (the band's reading again) | a thin wood meters as open ground |
| G. A brighter sky (atmosphere, cloud albedo) or a punchier tone curve | a look slice | contrast and colour | outside #248; AgX's flat base is deliberate |

**Recommendation** [A]: A first, since every sheet so far has misshown the game, then a fresh SDR comparison before any look change. If the ground still lands dark against the photographs, E gives the most with the least: it exposes by the light, as a photographer exposing for the land does. Alternatively D keeps the reflected meter and drops the sky. C is the smallest change, but it is the weakest effect and moves the dawn goldens. The maintainer decides.

## 6. What was built

2026-12-25, with clouds, their shadows and the forest in, on an RTX 5090 at High, 67% to 1920 × 1080, SDR, sunrise + 150 min. Linear stills, and the exposure pass's own histograms, once with every pixel and once with surfaces only.

**The light holds up; the stops stand in a cloud's shadow** [run]. Ratios within one picture, in EV:

| Pair | Engine | Photographs, sRGB decoded |
| --- | --- | --- |
| Shaded meadow against sunlit | −1.7 (0.30) | −2.8 (0.14, [nature-cloud-shadows.md](nature-cloud-shadows.md)) |
| Cloud against sunlit meadow | +1.7 | +0.9 to +2.3 (4 photographs) |
| Cloud against shaded meadow | +3.4 | +3.7, +4.5 (2 photographs) |
| Forest edge's trees against the meadow, both sunlit | −1.5 | −1.1 to −1.8 (3 photographs) |

Sunlit grass reflects 0.20 of the open light and the edge's trees 0.07. Inside the forest a fleck is about 21 times the shade, within Chazdon and Pearcy's 10 to 100. The photographs' tone curves are unknown, so their ratios are guides [A].

**What each stop asks for** [run], EV100 of the metered mean before curve and clamp:

| Metered over | Meadow | Edge | Interior | Sunrise + 8 min |
| --- | --- | --- | --- | --- |
| 60–95%, all pixels (before) | 15.90 | 14.17 | 8.89 | 12.50 |
| 10–90%, all pixels | 14.58 | 12.69 | 8.35 | 11.59 |
| 10–90%, the sky at 0.25 | 13.69 | 12.03 | 8.39 | 11.03 |
| **10–90%, the sky at 0.1 (built)** | 13.31 | 11.87 | 8.40 | 10.79 |
| 10–90%, no sky | 12.99 | 11.76 | 8.41 | 10.58 |
| The open light (option E) | 13.77 | 13.77 | 13.77 | 8.65 |

- **C and D together.** Unreal moved its default window from 80–98.3% to 10–90% because the old one looked only at the highlights, and its default compensation from 0 to +1 because 0 was "too dark in most cases" ([Epic, 4.27](https://dev.epicgames.com/documentation/en-us/unreal-engine/auto-exposure-eye-adaptation?application_version=4.27)) [V]. That window alone leaves the meadow's near ground 2.5 stops under grey, as 61% of that picture is sky.
- **Sunrise** gets the rest from the curve, which gives back up to 1.75 stops where the picture is brighter than the open light.
- **Why not no sky at all:** a view of sky alone would have nothing to meter.
- **Why not E:** it exposes sunrise 3.8 EV brighter than before, and a cloud's shadow stays dark, since the open light is the clear sky's.
- HDRP gives pixels above a chosen EV100 no weight (Mask Max Intensity) ([docs](https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.0/manual/reference-override-exposure.html)) [V]: it needs a number per hour of the day, where the depth needs none [A].
