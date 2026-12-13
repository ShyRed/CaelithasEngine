# Sky Objects research (CaelithasEngine) - 2026-12

Date: 2026-12-13. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: Moon photometry, star twinkling and its accessibility, solar limb darkening, star splats and the dawn visibility threshold. Units, EV100 and pre-exposure are in [atmosphere.md](atmosphere.md) and [sky-rendering.md](sky-rendering.md). Lux zero point: `E = 10^(-0.4 (m + 13.99))`.

## 1. Moon: albedo, phase law, surge, earthshine

**Findings**
- [V] Moon: geometric albedo 0.12, Bond albedo 0.11, V = -12.74 at opposition, semimajor axis 384,400 km, mean radius 1737.4 km. https://nssdc.gsfc.nasa.gov/planetary/factsheet/moonfact.html
- [V] Earth: geometric albedo 0.434, Bond albedo 0.294. https://nssdc.gsfc.nasa.gov/planetary/factsheet/earthfact.html
- [calc] `E = E_sun p (R/d)^2` with E_sun = 127.5 klx (1361 W/m2 x 93.7 lm/W, our assumption) gives 0.313 lx. V = -12.74 gives 0.316 lx, and `10^(-0.4 (6.5 + 13.99))` = 6.4e-9 lx. So 0.31 lx and p = 0.12 agree to 1%.
- [S] Phase law `V = -12.74 + 0.026 |a| + 4e-9 a^4` (a in degrees), credited to Allen (2000) by the Go package astrogo. https://pkg.go.dev/github.com/TuSKan/astrogo/magnitude . The package says it gives +2.0 at new Moon; [calc] it gives -3.9 at 180 deg, so use it only up to about 150 deg. I found no source tying it to Rougier by name. Allen's text was not read: [M] for the exact form.
- [calc] Check: at 90 deg it gives V = -10.14. Schaefer's table lists Quarter Moon -10.13 [V]. https://www.uai.it/pianeti/wp-content/uploads/2021/03/ppr_Sch93-1.pdf . So `Phi(90) = 0.091`.
- [V] Lommel-Seeliger (LS) sphere: flux factor `1 - sin(a/2) tan(a/2) ln(cot(a/4))`, which is 1 at a = 0. Jensen eq. 5 uses it with the Moon's average albedo C = 0.072 and a factor 2/3. https://graphics.stanford.edu/~henrik/papers/nightsky/nightsky.pdf . [S] Same form, with single-scattering albedo w: https://www.aanda.org/articles/aa/full_html/2015/12/aa26456-15/aa26456-15.html
- [calc] LS radiance factor is `(w/4) mu0/(mu0+mu)`. At a = 0 it is `w/8` on the whole disc, so p = w/8 and the full Moon has no limb darkening. Per pixel: `L = E_perp/pi * 2 p * mu0/(mu0+mu)`. Its disc integral is `E_sun p (R/d)^2 Phi_LS(a)`, so it matches the engine's E at a = 0.
- [calc] The LS sphere is far too bright off full: `Phi_LS` is 0.86, 0.62, 0.38, 0.18 at 30, 60, 90, 120 deg; the Allen law gives 0.49, 0.23, 0.091, 0.026. Rough regolith and shadows darken the real Moon.
- [V] Jensen also uses a retrodirective term `B(a, g)`, g = 0.6 (0.4 to 0.8), and a scattering term fitted to Rougier, t = 0.1. It states that the full Moon has no limb darkening. The Moon is a textured mesh with an albedo map. Earthshine: Earth is a second directional light, scaled by the lit fraction of Earth, with 0.19 W/m2 at full Earth.
- [V] Opposition surge: about 20% brighter below 0.25 deg (Clementine, Buratti et al. 1996). https://ntrs.nasa.gov/citations/20060038000 . [S] Shadow hiding dominates; LROC WAC shows a coherent-backscatter part 1-4 deg wide with at most 8% (search summary of Icarus papers). I did not get Hapke B0 and h values. [M] B0 near 1 and h near 0.05 for the Moon: re-verify.
- [calc] Earthshine: full Earth's irradiance at the Moon is `p_E (R_E/d)^2` = 1.19e-4 of the Sun's (0.16 W/m2; Jensen has 0.19). That is 9.8 mag below the full Moon, about -2.9 at best.

**For us** [A]
- Keep `E = E_sun p (R/d)^2 Phi(a)`. Defaults: p = 0.12 (range 0.05 to 0.5 for fantasy moons), `Phi(a) = 10^(-0.4 (b a + 4e-9 a^4))` with slope b = 0.026 mag/deg, cut off past 150 deg.
- Shade the disc with LS using the same p. Multiply it by `Phi(a)/Phi_LS(a)` so the sum over the disc still equals E (the factor is 0.24 at 90 deg).
- Skip the surge in E: at 2 deg the law gives 0.95. Offer an optional Hapke term `1 + B0/(1 + tan(a/2)/h)`, default B0 = 0 for generated moons.
- Earthshine, only for a moon that has a parent planet: `E_es = E_sun p_P (R_P/d)^2 Phi_P(180 deg - a)`, lit as if a = 0 for the Moon, with a Lambert-sphere `Phi_P` (our choice).

## 2. Star twinkling and reduced motion

**Findings**
- [S] Young (1967): `sigma^2 = 10e-6 D^(-4/3) t^(-1) sec(z)^3 exp(-2 h_obs/H)`, D in m, t in s, H = 8000 m. Osborn et al. 2015 multiply by `C_Y^2` (mean about 1.5) because Young underestimates. https://arxiv.org/pdf/1506.06921 and https://academic.oup.com/mnras/article/452/2/1707/1067913 (search snippets only).
- [M] Dravins et al. 1997-1998 (PASP 109, 173; 110, 610, doi 10.1086/316161) measure scintillation versus aperture; I recall airmass^1.75 for the index. I did not read their numbers.
- [calc] Naked eye, D = 7 mm, t = 0.1 s, sea level: sigma = 0.26 at zenith, 0.44 at 45 deg, 0.73 at 60 deg. The formula is for weak scintillation and for telescopes, so treat these as order of magnitude. Timescale: [S] optical-SETI work quotes 10-50% changes every 1-50 ms (https://arxiv.org/pdf/1804.01251, snippet). [M] The eye sees a few to tens of Hz.
- [V] WCAG 2.2 SC 2.3.3 (AAA): interaction-triggered motion must be disableable unless essential. https://www.w3.org/WAI/WCAG22/Understanding/animation-from-interactions.html
- [V] SC 2.2.2 (A): moving or blinking content that starts by itself, lasts over 5 s and sits beside other content needs pause, stop or hide, unless essential. https://www.w3.org/WAI/WCAG22/Understanding/pause-stop-hide.html
- [V] SC 2.3.1 (A): at most 3 flashes per second, or a flash area under 0.006 sr (341 x 256 CSS px). https://www.w3.org/WAI/WCAG22/Understanding/three-flashes-or-below-threshold.html
- [V] `prefers-reduced-motion` (`no-preference`, `reduce`) is in Media Queries Level 5. https://developer.mozilla.org/en-US/docs/Web/CSS/@media/prefers-reduced-motion
- [V] XAG 117: let players pause, stop or hide moving or blinking content, and avoid or offer off for camera shake, bob and motion blur. A "turn off background animation" toggle is its example. https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/117 . [S] The Game Accessibility Guidelines list similar items (page not fetched).

**For us** [A]
- Twinkle is a few small points changing brightness. It is far below the flash area limit, and it is not parallax or vestibular motion. No criterion strictly requires turning it off.
- It is still ambient, non-essential, constant motion. Tie it to the one engine-wide Reduce Motion setting (default from the OS, as `prefers-reduced-motion` does). When on, set amplitude to 0 and keep stars steady.
- Default twinkle: relative sigma = 0.2 x `sec(z)^1.5`, capped at 0.5, as a multiplier on the star's lux, with a few Hz of band-limited noise and a per-star phase. The Moon and planets do not twinkle.

## 3. Solar limb darkening

**Findings**
- [V] Hestroffer and Magnan 1998, A&A 333, 338: `I(mu)/I(1) = mu^alpha`, one parameter per wavelength, fitted to Pierce and Slaughter (PS) and Neckel and Labs (NL) data. Table 2 (PS column): alpha = 0.600 at 468.3 nm, 0.503 at 552.2 nm, 0.452 at 611.0 nm. https://legacy.adsabs.harvard.edu/pdf/1998A&A...333..338H
- [V] Their fit for lambda above 417 nm: `alpha = -0.023 + 0.292 / lambda_um`, accurate to about 0.02. [calc] It gives 0.605, 0.508, 0.455 at 465, 550 and 610 nm, matching Table 2.
- [calc] Disc mean: `F/I(1) = 2/(alpha + 2)` = 0.769, 0.799, 0.816 for B, G, R. To keep the sun's luminance, the radiance is `L_mean (alpha + 2)/2 mu^alpha`.
- [S] Neckel and Labs 1994, Solar Phys. 153, 91: a 5th-order polynomial in mu per wavelength, 303 to 1099 nm (search snippet; Springer, not fetched, numbers not seen). https://link.springer.com/article/10.1007/BF00712494
- [M] Licence: A&A 1998 text is copyright ESO/EDP and the scan is free to read. Numbers in a fitted table are facts, and we copy three values plus one linear fit with a citation, not the table (our reading, not legal advice). Neckel and Labs is behind a Springer paywall.

**For us** [A]
- Use Hestroffer: `alpha_RGB = (0.455, 0.508, 0.605)` at 610, 550, 465 nm via the linear fit. Document the three wavelengths in the doc comment.
- The sun's limb darkens toward blue, so the limb reddens. At mu = 0.3 [calc]: R 0.58, G 0.54, B 0.48 of centre, a warm edge.
- `mu^alpha` has zero radiance at mu = 0 (real sun: about 0.1-0.2 at the limb). Clamp `mu` to 0.02. The disc is 0.27 deg in radius, so this is under one pixel at most FOVs.

## 4. Star splats and dawn visibility

**Findings**
- [V] Jensen 2001 turns magnitude into irradiance, colours stars by B-V temperature, and adds the Spencer et al. glare filter as the flare. It does not give a splat size. https://graphics.stanford.edu/~henrik/papers/nightsky/nightsky.pdf . [S] Spencer et al. 1995, SIGGRAPH '95, 325-334: a physically based glare point spread function (PSF) that adds apparent brightness to light sources. https://www.graphics.cornell.edu/pubs/1995/SSZG95.html (abstract only). No public source found for Space Engine, Elite Dangerous or sky plugins.
- [calc] Pixel energy of a unit Gaussian (separable, `0.5 (erf(b/(s sqrt2)) - erf(a/(s sqrt2)))` per axis). Peak pixel when the star is at a pixel edge or corner, against the centre; the ratio is the flicker under sub-pixel motion:

| sigma (px) | 0.4 | 0.5 | 0.6 | 0.7 | 0.8 | 1.0 |
| --- | --- | --- | --- | --- | --- | --- |
| centre / corner peak | 2.55 | 2.05 | 1.73 | 1.54 | 1.41 | 1.26 |

- [V] Hecht (1947), via Schaefer 1993 (Vistas Astron. 36, 311, eq. 34): `I_th = c (1 + sqrt(k B))^2`; for log B < 3.17 (nanolamberts) log c = -9.80, log k = -1.90, otherwise log c = -8.35, log k = -5.90. I (foot-candles) and B (nL) are my reading; the page does not say. https://www.uai.it/pianeti/wp-content/uploads/2021/03/ppr_Sch93-1.pdf . Schaefer 1990 (PASP 102, 212) itself was not fetched.
- [V] Crumey 2014 (MNRAS 442, 2600) gives SI: `(c, K) = (1.706e-9, 1.259e3)` for B <= 1.645e-2 cd/m2 and `(4.808e-8, 1.259e-1)` above, I in lux. His point-source model: `I = (r1 B^(1/4) + r2 B^(1/2))^2`, scotopic Blackwell r1 = 6.505e-4, r2 = -8.461e-4, photopic r3 = 2.55e-4, r4 = 4.42e-5. https://arxiv.org/pdf/1405.4209 (text extracted from the PDF)
- [calc] Conversion: `c` x 10.764 lx/fc reproduces his `c` exactly. His K differs from Schaefer's by a factor pi: 1 nL = 3.183e-6 cd/m2 gives K = 3955 and 0.3955. I do not know which is right. Schaefer-converted K gives 6.5 mag at a dark sky, and Crumey's as printed gives 7.05.

| B (cd/m2) | 2e-4 | 1e-3 | 1e-2 | 0.1 | 1 | 10 | 100 | 1000 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| I_th (lx), Schaefer SI | 6.1e-9 | 1.5e-8 | 5.4e-8 | 6.9e-8 | 1.3e-7 | 4.3e-7 | 2.6e-6 | 2.1e-5 |
| mag | 6.55 | 5.55 | 4.17 | 3.91 | 3.25 | 1.93 | 0.0 | -2.3 |

- [calc] Crumey's scotopic formula gives 4.3e-9 lx (6.9 mag) at 2e-4 and 1.5e-8 (5.6 mag) at 1e-2, then climbs too fast above about 0.1 cd/m2, so it is not usable for twilight. The naked-eye limit 6.5 mag is 6.4e-9 lx.

**For us** [A]
- Splat: draw a quad of radius `ceil(r)` pixels, with each pixel's weight from the exact erf box integral, so the sum equals the star's lux times pre-exposure. Use sigma = 0.8 px (flicker 1.4x, FWHM 1.9 px) as base, at 1080p-equivalent; scale with vertical resolution.
- Adaptive size: keep one fixed core, and let brightness decide how far the tail shows. Clip `r = sigma sqrt(2 ln(E_peak / E_vis))` where `E_vis` is the pixel visibility floor from 4b. Add a faint wide halo (about 2% of the energy at 4 sigma) for the brightest stars only; Spencer's PSF is the reference. Defer the choice to a render test.
- Dawn fade: `I_th(B)` from Schaefer-converted Hecht, with B the smoothed sky luminance near the star. Fade with `smoothstep(-0.3, 0.5, log10(E_star / I_th))`. Blend the two branches over a decade around 4.7e-3 cd/m2 to avoid the jump. Moonlit sky (about 0.01) hides stars fainter than about 4 mag.
- Record the factor-pi gap in the code comment and recheck against Schaefer 1990 before shipping.
