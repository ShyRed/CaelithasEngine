# Orbits, Reference Frames, Star Systems and the star field (M2 research)

Extends [large-worlds.md](large-worlds.md) sections 5 and 6. Legend: [V] checked at the source this session. [S] secondary. [M] from memory, verify before coding. [calc] computed here. [meas] measured by a throwaway script.

## 1. Kepler Rails

**Solvers**
- Markley 1995 (Celest. Mech. Dyn. Astron. 63, 101): non-iterative, Pade-based cubic start plus one fifth-order step, full double precision for all `e < 1` [V abstract]: https://ntrs.nasa.gov/api/citations/19950021346/downloads/19950021346.pdf . Needs sqrt, cbrt and two trig calls.
- Danby's quartic (Fundamentals of Celestial Mechanics, 2nd ed., 1988) with start `E0 = M + 0.85 e sign(sin M)` [M]; Odell and Gooding 1986 and Gooding and Odell 1988 (hyperbolic) are the starter references [M].
- [meas] 20,000 random M per cell, tolerance 1e-12 on the step, residual under 1e-15 when converged. Max / mean iterations:

| e | Newton E0=M | Newton E0=pi | Newton, sign start | Danby, sign start |
| --- | --- | --- | --- | --- |
| 0.5 | 5 / 4.7 | 7 / 5.2 | 5 / 4.1 | 3 / 3.0 |
| 0.9 | 8 / 5.7 | 9 / 5.3 | 7 / 4.7 | 4 / 3.0 |
| 0.99 | fails (335 of 20,000 never converge) | 12 / 5.3 | 9 / 4.7 | 5 / 3.0 |
| 0.999 | fails (473) | 13 / 5.3 | 11 / 4.7 | 6 / 3.0 |

- The design rule (E0=M below 0.8 else pi, cap 8) needs 9 at e=0.9 and 12-13 at e>=0.99. Danby with the sign start needs at most 6 up to 0.999.
- Hyperbolic (`M = e sinh H - H`): start `asinh(M/e)` for small `|M|`, `sign(M) ln(2|M|/e + 1.8)` for large; Danby or Newton [M]. Build `sinh/cosh/asinh` from the exact `exp/log`.
- Near-parabolic (`|e-1| < 1e-3`) ill-conditions both forms; use a universal-variable solver (Vallado, Fundamentals of Astrodynamics and Applications) [M] or forbid that band. Generated planets and moons are bound; hyperbolic is for ships and comets.

**Determinism without runtime trig**
- `Math.Sin` "calls into the underlying C runtime, and the exact result ... may differ between different operating systems or architectures" [V]: https://learn.microsoft.com/en-us/dotnet/api/system.math.sin .
- `+ - * /` and `sqrt` are correctly rounded, so a fixed polynomial in a fixed order is bit-identical on every x64 OS if the JIT never fuses `a*b+c`. RyuJIT does not, except via `Math.FusedMultiplyAdd` [S]: https://github.com/mas-bandwidth/schema/pull/963 . A cross-OS golden test pins it.
- Recommended: port fdlibm-style `sin/cos/exp/log` (Cody-Waite reduction plus minimax polynomial). Its notice allows free use, copy, modification and distribution if kept [V]: https://github.com/v8/v8/blob/main/LICENSE.fdlibm ; ship it as ADR 0022 requires. Keep arguments small by reducing angles in integer time first (below). CORDIC needs ~50 iterations for 1e-15 and is no more exact; reject. Fixed-point turns suit rotation phase only.
- Cross-OS equality is the requirement; last-ulp correctness is not. M2 slice 2 follow-up: [deterministic-maths.md](deterministic-maths.md).

**Time**
- [calc] double seconds at 1,000 years (3.16e10 s) has spacing 3.8 microseconds: 3 cm for an 8 km/s body, 1.8 mm on a surface point of a 7.3e-5 rad/s body. `n*(t-t0)` also grows its error with `t`.
- [calc] `int64` microseconds span 292,000 years (nanoseconds only 292).
- Recommend `UniverseTime` = `long` microseconds, periods stored as tick counts. Mean anomaly `M = 2 pi ((t - t0) mod P) / P` and rotation `2 pi ((t - phase) mod Prot) / Prot`: the modulo is exact in integers, so precision does not decay with age.

## 2. Reference Frames for dawn and moonrise

**Chain.** Star barycentre (inertial) -> home-body inertial -> body-fixed (rotation about the tilted axis) -> local tangent (east, north, up) -> Zone, as in universe.md. Direction to sun or moon: subtract positions in double, rotate by the inverse body rotation, then into the tangent frame. Altitude `asin(d.up)`, azimuth `atan2(d.east, d.north)` are for tests and UI; the renderer uses the vector.

**Day lengths.** Solar day `1/(1/Psid - 1/Porb)` for prograde spin and orbit [calc]. A moon rises later than the sun by about 4 min per degree of east elongation (Earth/Moon ratio: 12.19 deg/day against a 24 h day) [calc]. Illuminated fraction `k = (1 - cos i)/2` with `i` the sun-moon-body phase angle (Meeus, Astronomical Algorithms, ch. 48 [M]).

**Rise definition.** Sunrise is the upper limb on the horizon: centre at 90 deg 50 arcmin zenith distance (34' refraction + 16' semidiameter) [V]: https://aa.usno.navy.mil/faq/asa_glossary . Moon: `h0 = -34' - semidiameter`; airless body: `-semidiameter`.

**Choosing time and place.** Find the root of `alt(t) - h0`: sample each 5 min, bisect on a sign change (40 steps). A full synodic cycle at 5 min is ~8,500 samples, so a headless tool scans every candidate latitude. Do it at authoring time, store `(lat, lon, t0)` in the sample Recipe, pin with a golden test.
- [calc] A moon that rises soon after sunrise has a small east elongation: 15 deg gives about 1 h and `k` ~ 1.7%, a near-new moon in the glare. "Watch the moon rise at dawn" is better met by (a) moonrise 30-90 min before sunrise in twilight (waning crescent, `k` 5-25%) so the sun rises during the scene; (b) a large moon as a daytime crescent; or (c) high latitude plus tilt, which shifts rise times by hours.
- [calc, Earth mass, lunar-size moon] `SkyFeature` angular size fixes the orbit: 4 deg -> 49,750 km, 30.7 h; 6 deg -> 33,150 km, 16.7 h; 12 deg -> 16,530 km, 5.9 h. Earth's synchronous radius is 42,163 km, so 6 deg and 12 deg moons orbit faster than the spin and rise in the west. The fluid Roche limit `2.44 R (rho_p/rho_m)^(1/3)` [M] is ~18,400 km, so a lunar-size 12 deg moon is inside it.

## 3. Star System generation

**IMF.** Kroupa 2001 (MNRAS 322, 231): `xi ~ m^-alpha`, alpha = 0.3 (0.01-0.08), 1.3 (0.08-0.5), 2.3 (0.5-1.0), 2.3 (above 1.0) [V eq. 2]: https://arxiv.org/abs/astro-ph/0009005 . Chabrier 2003 (PASP 115, 763): power law above 1 Msun, lognormal below [V abstract]: https://arxiv.org/abs/astro-ph/0304382 ; parameters (peak ~0.08, sigma ~0.69) [M]. Use Kroupa: one inverse CDF per segment.
- A present-day mass function is not the IMF. Weight by `min(1, t_ms/T)`, `t_ms ~ 10 Gyr M^-2.5` [M], `T` = 10 Gyr for constant star formation; at 8 Msun the weight is 0.5%, so skipping it overproduces massive stars about 200x [calc].

**Main sequence.** Eker et al. 2018 (MNRAS 479, 5491), `log L = a log M + b` [V Table 4, https://arxiv.org/abs/1807.02568 ]:

| M (Msun) | 0.179-0.45 | 0.45-0.72 | 0.72-1.05 | 1.05-2.4 | 2.4-7 | 7-31 |
| --- | --- | --- | --- | --- | --- | --- |
| a | 2.028 | 4.572 | 5.743 | 4.329 | 3.967 | 2.865 |
| b | -0.976 | -0.102 | -0.007 | 0.010 | 0.093 | 1.105 |

- Radius `R = 0.438 M^2 + 0.479 M + 0.075` for 0.179-1.5 Msun [V Table 5]. Above 1.5 Msun: `log Teff = -0.170 (log M)^2 + 0.888 log M + 3.671` [V], then `R = sqrt(L/(4 pi sigma T^4))`; below 1.5 get Teff from `L` and `R` the same way. The pieces are discontinuous at breaks; document or blend. Below 0.179 Msun extrapolate and flag.

**Habitable zone and frost line.** Kopparapu 2013 (ApJ 765, 131): Sun 0.99-1.70 AU, valid 2,600-7,200 K [V abstract]: https://arxiv.org/abs/1301.6674 . Form `S_eff = S_sun + aT + bT^2 + cT^3 + dT^4`, `T = Teff - 5780`, `d = sqrt(L/S_eff)` AU [M]; copy coefficients from the paper. Frost line ~2.7 AU * sqrt(L/Lsun) [M]; cite one source in code.

**Spacing.** Two planets on circular orbits are Hill-stable beyond `2 sqrt(3)` mutual Hill radii (Gladman 1993, Icarus 106, 247) [S]; three or more need over ~10 (Chambers, Wetherill and Boss 1996, Icarus 119, 261) [S abstract]: https://www.sciencedirect.com/science/article/abs/pii/S0019103596900196 . `R_H = ((a1+a2)/2) ((m1+m2)/(3 Msun))^(1/3)`. Heuristic: `a(i+1) = a(i) + K R_H`, `K` drawn in [10, 20].

**Dole 1969 "accrete".** The RAND paper has no code [S]. Burdick's Starform/Accrete has only an informal "free unless sold" permission; one 1991 Usenet C version says public domain; some ports are MIT or Apache-2.0 [S]: https://github.com/zakski/accrete-starform-stargen . Do not port: the licence chain is unclear, and the heuristic above is simpler to keep pure and golden-testable.

**Home body with a moon.** `HabitableHome`: `a` inside the Kopparapu band. Moon mass ratio in [0.001, 0.02]; orbit between the Roche limit and `0.4 R_Hill` (prograde stable range [M]); `SkyFeature` size sets `a` via the section 2 table, rejected if outside that range. Retry up to 16 seeds, as designed.

**Tidal lock.** Despin time `omega a^6 I Q / (3 G m_p^2 k2 R^5)` (Gladman et al. 1996, Icarus 122, 166) [S; formula not fetched]. Rule: lock if under 1 Gyr with fixed `Q`, `k2` per body kind.

## 4. Galaxy and star field

**Density.** Bland-Hawthorn and Gerhard 2016 (ARA&A 54, 529): thin disc scale length 2.6 kpc, height 300 pc; thick disc 2.0 kpc, 900 pc; Sun at 8.2 kpc; bar half-length 5 kpc [V via search]: https://www.physics.sydney.edu.au/~jbh/share/Papers/ARAA_Galaxy_2016.pdf . Model `rho = rho0 [exp(-R/Rd - |z|/hz) + bulge(r)] (1 + A cos(m(phi - ln(R/R0)/tan(pitch))))`, pitch ~12 deg [M].
- Local density: 0.14 stars pc^-3 = 0.004 ly^-3 [S, textbook]. RECONS counts systems: 0.099 pc^-3 within 5 pc [S]: https://arxiv.org/abs/1804.08812 . Decide whether `rho0` counts stars or systems.
- Poisson count per Sector: mean from restricted arithmetic with exact `exp`, draw from `hash64`.

**How many stars.** The Yale Bright Star Catalogue (5th ed.) lists 9,110 objects to V 6.5, ~9,095 stars; half are up at once [S]: https://www-kpno.kpno.noirlab.edu/Info/Caches/Catalogs/BSC5/bsc5.html .
- [meas] A naive main-sequence Monte Carlo (Kroupa, Eker, 0.14 pc^-3, 300 pc scale height, lifetime weighting, no bolometric correction, no extinction) gives ~42,000 stars to 6.5, 4.5x too many, 36,000 of them 3-50 Msun. Add bolometric correction (hot stars 2-4 mag), extinction ~1 mag per kpc [M], and an evolved population (giants dominate the real bright sky) and calibrate to the count.

**Colour.** Planck `B = 2hc^2/lambda^5 / (exp(hc/lambda kT) - 1)` [M], integrated against the CIE 1931 2 deg functions to XYZ, then linear sRGB or Rec.2020. Colour is visual-only, so ADR 0006 permits normal maths; an offline tool writes a 64-entry table over 1,000-40,000 K. Analytic fits: Wyman, Sloan and Shirley, JCGT 2(2), 2013 [V]: https://jcgt.org/published/0002/02/01/paper.pdf (chromaticity error near zero [S]). Charity's blackbody table has no clear licence [M]: avoid.

**Magnitude to flux.** IAU 2015 B2: `m_bol = 0` is `2.518021002e-8 W/m^2`; the nominal 1361 W/m^2 sun is `m_bol = -26.832`; `L_sun = 3.828e26 W` (B3) [V]: https://arxiv.org/abs/1510.06262 . `F/F_sun = 10^(-0.4 (m + 26.832))`: magnitude 6.5 is `4.7e-14` [calc]. Apply exposure before the float16 target (min normal 6.1e-5).

**Point stars.** Splat each star as a Gaussian PSF (`sigma` 0.6-1 px) integrated over the pixel, energy proportional to flux, so sub-pixel motion does not flicker. Brighter stars grow; fainter than a pixel lowers the peak, not the size. A glare sprite above a flux threshold [S]: https://celestia.space/forum/viewtopic.php?f=10&t=16031 . Stellarium and Celestia are GPL-2+, SpaceEngine is closed [S]: read ideas, never copy code.

**Night sky.** Natural zenith ~22 mag/arcsec^2 (V), 1.7e-4 cd/m^2; atlas baseline 174 microcandela/m^2 [V]: https://www.science.org/doi/10.1126/sciadv.1600377 . The Milky Way band is the aggregated glow tiles from the same density model.

## Consequences for M2

**Types and algorithms**
- `UniverseTime` is `long` microseconds; Recipes hold periods in ticks.
- Core `DetMath` gains `Sin/Cos/Exp/Log/Pow/Asin/Atan2/Sinh/Cosh` (fdlibm-derived), with a cross-OS golden hash of 1e6 inputs.
- `KeplerSolver`: Danby quartic, sign start, `|dE| < 1e-12`, cap 12, bisection fallback; hyperbolic with asinh start; reject `0.999 < e < 1.001`. Budget: under 200 ns per body.
- `StarSystemGenerator`: Kroupa with lifetime weighting, Eker, Kopparapu, Hill spacing K in [10, 20], moon in [Roche, 0.4 R_Hill].
- `GalaxySky.Query`: Poisson per Sector, bolometric correction and extinction, calibrated to ~9,000 stars to 6.5. Star instance 16 bytes (direction, log flux, colour index); all-sky buffer under 200 KB. Query under 1 ms.

**Confirms**
- universe.md:15, :68 and procedural.md:15: runtime `Math.Sin` differs per OS.
- universe.md:74: Kroupa IMF and ~0.004 stars/ly^3 (a stars-versus-systems caveat).
- universe.md:76 and rendering.md:129: 6.5 cut with PSF point sprites, matching the Bright Star Catalogue.
- universe.md:151: Newton from E=M fails at e>=0.99 [meas].

**Contradicts or needs change**
- universe.md:65 (and large-worlds.md:75): cap 8 is too low for e>=0.9 [meas]; use Danby.
- universe.md:67: double seconds loses precision over long runs; use `long` microseconds.
- universe.md:74 and large-worlds.md:63: IMF plus main-sequence alone overcounts B stars 4.5x and gives no giants [meas].
- universe.md:84: 4-12 deg moons sit near or inside Roche limit, and above ~4.4 deg orbit faster than the spin [calc].
- Slice text "moonrise soon after sunrise" means a near-new moon; target pre-dawn moonrise.

**Headless tests**
- Kepler residual under 1e-14 over `e` in 0..0.999, plus a hash of 1e5 positions equal on every CI OS; `|r|` and energy conserved to 1e-12 over 1,000 years.
- Golden orbits: Standish elements (https://ssd.jpl.nasa.gov/planets/approx_pos.html, terms unchecked) at J2000 and +100 years within the stated error.
- Rise search returns `|alt - h0| < 1e-4 deg`; equatorial zero-tilt sunrise at a quarter day +/- 2 min.
- Star field: golden Sector hashes per `GenVersion`; all-sky count to 6.5 within +/-20% of 9,100; 5,772 K near white, 3,000 K red-dominant; a 1e6-sample IMF histogram within 1% of Kroupa segment masses.

**Slices**
1. `DetMath`, `UniverseTime`, `KeplerSolver`, Rails goldens.
2. Frame chain, body rotation, local sun and moon direction, rise search tool.
3. `StarSystemGenerator` and the home-with-moon Recipe.
4. Galaxy density, Sector hashing, `GalaxySky.Query`, count calibration.
5. Colour table and the HDR star splat (Rendering).
