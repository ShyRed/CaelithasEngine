# Rails: Kepler solver, rise altitude and a golden orbit (M2 slice 4 research)

Extends sections 1 and 2 of [orbits-and-star-systems.md](orbits-and-star-systems.md) and [reference-frames.md](reference-frames.md); it does not repeat them. Legend: [V] checked at the primary source this session (URL given). [S] secondary. [M] from memory, verify before coding. [calc] computed here.

## 1. JPL "Approximate Positions of the Planets" as golden data

Source: E. M. Standish, https://ssd.jpl.nasa.gov/planets/approx_pos.html . The page text is from Standish and Williams, "Orbital Ephemerides of the Sun, Moon, and Planets" (1992) and says it is published "with permission from the author" [V]. The PDF is https://ssd.jpl.nasa.gov/txt/aprx_pos_planets.pdf and carries the same Table 1 [V]. The page itself links only to the article on ResearchGate [V].

**Table 1, valid 1800 AD to 2050 AD [V]**, value then rate per century, `a` in au, angles in degrees:

| Element | EM Bary | Mars |
| --- | --- | --- |
| a | 1.00000261, 0.00000562 | 1.52371034, 0.00001847 |
| e | 0.01671123, -0.00004392 | 0.09339410, 0.00007882 |
| I | -0.00001531, -0.01294668 | 1.84969142, -0.00813131 |
| L | 100.46457166, 35999.37244981 | -4.55343205, 19140.30268499 |
| long. peri | 102.93768193, 0.32327364 | -23.94362959, 0.44441088 |
| long. node | 0.0, 0.0 | 49.55953891, -0.29257343 |

Epoch J2000 (JD 2451545.0), `T` in Julian centuries [M, standard for this table; check against the page footnotes before coding]. Argument of perihelion = long. peri - long. node, mean anomaly `M = L - long. peri`.

**Stated accuracy [V]**, nominal errors, heliocentric: 1800-2050, EM Bary 20" in longitude, 8" in latitude, 6,000 km in distance; Mars 40", 2", 25,000 km. 3000 BC-3000 AD (Table 2): EM Bary 40", 15", 15,000 km; Mars 100", 40", 30,000 km. The elements "are not valid outside" their fit interval [V].

**Terms of use.** The page states no licence or citation request [V]. The JPL image policy covers images and video only, "any purpose without prior permission", credit "Courtesy NASA/JPL-Caltech" [V]: https://www.jpl.nasa.gov/jpl-image-use-policy . NASA content is generally not copyrighted in the US and NASA asks to be named as source [V]: https://www.nasa.gov/nasa-brand-center/images-and-media/ . [calc/judgement, not legal advice] Orbital elements are facts, and a dozen numbers in a test are not a copyrightable extract. Residual risk is the author-permission note. Conclusion: acceptable as golden test data in an MIT repo with attribution; do not copy the page prose or the full tables.

## 2. Rise altitude h0

- USNO: sunrise when the Sun's centre is at zenith distance 90.8333 deg: 16' solar radius plus 34' refraction [V]: https://aa.usno.navy.mil/faq/RST_defs . Moon: zenith distance "90.5666 degrees + Moon's apparent angular radius - Moon's horizontal parallax"; radius varies 15'-17', parallax 54'-61' [V, same page].
- Meeus, Astronomical Algorithms ch. 15: `h0` = -0 deg 34' stars and planets, -0 deg 50' Sun, Moon `0.7275 pi - 0 deg 34'` with `pi` the horizontal parallax [M for the Moon formula; the Sun and star values and the Moon mean +0.125 deg are [S]: https://pkg.go.dev/github.com/soniakeys/meeus/rise ]. [calc] 0.7275 = 1 - 0.2725 (Moon radius / Earth radius), so it equals USNO's `parallax - radius - 34'`; at pi = 57.0' it gives +0.125 deg, matching the mean.
- Refraction at the horizon is nominally 34', 35.4' by another model, and only 29' half a degree up [S]: https://www.jgiesen.de/refract/ , https://en.wikipedia.org/wiki/Atmospheric_refraction . Saemundsson (true altitude) `R = 1.02 / tan(h + 10.3/(h + 5.11))` arcmin, Bennett (apparent altitude) `R = 1 / tan(h + 7.31/(h + 4.4))`, for 10 C and 1010 hPa; they agree within 0.4" [S, same sources]. Pressure and temperature scale `R` by `(P/1010)(283/(273+T))`; about 1% per 3 C and 1% per 9 hPa [S]. [calc] -30 C gives +16.5% (+5.6'); 4 km altitude (~616 hPa) gives -39% (about 21'). Near the horizon real refraction is also varied by inversions, so a few arcmin is the floor of what a model can claim.
- Airless body: no refraction, only the apparent semi-diameter.

## 3. Danby's solver, starters, conditioning

**Elliptic.** J. M. A. Danby, "The solution of Kepler's equation, III", Celest. Mech. 40, 303-312 (1987), compares iterations and starters [S, abstract via search]: https://www.semanticscholar.org/paper/The-solution-of-Kepler's-equation,-III-Danby/a171391c635c30dfba8d9d0442b9dc2e8f09ad73 . Springer and the Fundamentals book are paywalled; the formulas below are [S] from papers that cite Danby 1988:
- `f = E - e sin E - M`, `f' = 1 - e cos E`, `f'' = e sin E`, `f''' = e cos E`.
- `d1 = -f/f'`, `d2 = -f/(f' + d1 f''/2)`, `d3 = -f/(f' + d2 f''/2 + d2^2 f'''/6)`, `E += d3` [S]: https://arxiv.org/pdf/2103.15829 . A second paper writes `d3` with `d1` in the denominator instead [S]: https://arxiv.org/pdf/0812.2976 ; use the `d2` form above (the Halley-then-cubic chain) and let a test settle it.
- Starter `E0 = M + 0.85 e sign(sin M)`, `M` in [0, 2 pi), "a few iterations for nearly all e and M" [S, 0812.2976]; attributed to Danby 1988, with Danby 1987 the usual reference [S, 2103.15829 is the other attribution: not resolved, cite both]. 1e-12 within three iterations is claimed [S]. [meas] in orbits-and-star-systems.md section 1: at most 6 iterations to e = 0.999.
- Odell and Gooding 1986 (Celest. Mech. 38, 307) catalogue ten starters S1-S10 and prove a Newton bound `|E_n - E| <= (1/2)^(2^n - 1) |E0 - E|` for a starter in [0, pi] [S, via arXiv:1401.4681 section 1]: https://arxiv.org/html/1401.4681v1 . `M + 0.85e` is not among their ten [S, same page], so it is Danby's own. I could not verify any published error bound on it [M].

**Hyperbolic.** `M = e sinh H - H`: `f = e sinh H - H - M`, `f' = e cosh H - 1`, `f'' = e sinh H`, `f''' = e cosh H`; the same `d1..d3` apply [calc, by substitution]. Starters of the form `H0 = ln(2M/e + k)` are credited to Burkardt and Danby 1983 [S]: https://www.aanda.org/articles/aa/full_html/2018/11/aa33162-18/aa33162-18.html . Gooding and Odell 1988, "The hyperbolic Kepler equation (and the elliptic equation revisited)", Celest. Mech. 44, 267: title and journal confirmed [S]: https://link.springer.com/article/10.1007/BF01235540 ; abstract not reachable (paywall redirect), so `k = 1.8` and the small-`M` `asinh(M/e)` start stay [M] (already in the sibling note).

**Conditioning and precision [calc].** `dE/dM = 1/(1 - e cos E)`; at `E` near 0 this is `1/(1-e)`, so `e` = 0.999 amplifies an error in `M` by 1,000 and `e` = 1 is singular. Within `0.999 < e < 1.001` the forward error of any `E` solver exceeds 1e3 ulp of `M`, so reject the band as designed. Attainable residual: one ulp of `E` near pi is 4.4e-16, and `E - e sin E - M` has three roundings, so expect a floor of about 1e-15; a tolerance below 4e-16 can fail to converge.

## 4. Consequences for slice 4

- **h0 per body** (altitude of the centre, topocentric direction): `h0 = -refraction - asin(R_body / d)`, `refraction` = 34' (0.5667 deg) if the home body has an Atmosphere at its reference pressure, else 0. With exact 3D positions parallax is already in the direction, so add no `pi` term. [calc] Earth Sun: asin(R/d) = 16' so h0 = -0.8333 deg (USNO). Earth Moon: -34' - 15.5' to -17' relative to the topocentric centre; USNO's +0.125 deg is a geocentric figure and must not be added again. Airless: `-asin(R/d)`. Optional later: scale refraction by `(P/1010)(283/(273+T))`, max 34'.
- **Golden orbit:** the EM Bary row at `T = 0` (`a`, `e`, `L`, long. peri) is a test fixture: a physical orbit from that `a` and IAU/CODATA masses must give the sidereal year, 365.25636 d. Positions are not compared with JPL's: our elements are fixed, theirs drift by the rates, and the stated accuracy (20" / 6,000 km) is far looser than any test would need. Test data does not ship, so it needs no notice ([third-party-notices.md](third-party-notices.md)); the citation sits beside the numbers in the test. Use only the EM Bary and Mars rows.
- **Solver** (as the slice spec fixes it): Danby quartic, starter `E0 = M + 0.85 e sign(sin M)` with `M` reduced to [-pi, pi], stop at `|d3| < 1e-12` (the quartic step leaves a residual at the rounding floor), cap 12, bisection fallback. A residual property test over `e` up to 0.999 and a golden hash of positions pin it.
- **Hyperbolic:** `e > 1.001`; starter `asinh(M/e)`, then the same `d1..d3` with `DetMath.Sinh`/`Cosh` and `asinh` from `DetMath.Log`.

## 5. Measured in slice 4 [meas]

200,000 solves per `e`, half with `M` within 1e-3 rad of periapsis, Windows x64:

| Variant | e = 0.5 | e = 0.9 | e = 0.999 | e = 1.001 |
| --- | --- | --- | --- | --- |
| Danby start, a step out of the bracket falls back to bisection | 38% bisect | 0.2% | 0.3% | 0.1% |
| ... a step out of the bracket halves it instead | max 6, 0 bisect | max 9 | max 9 | max 8 |
| ... and the start clamped to `M/(1 - e)` (since `sin E <= E`) | max 3, mean 2.4 | max 9, mean 2.5 | max 9, mean 3.8 | max 8, mean 3.1 |

- The slow cases cluster near `M = 0.57` (and `2 pi - 0.57`) for `e >= 0.9`: 232 of 1.6 million solves took 7 to 9 steps. The sibling note measured at most 6 unguarded steps with uniform `M`; the bracket's halving steps cost up to 3 more in this band, well inside the cap of 12, which is never reached.
- Residual: worst under 1e-14 for every `e` up to 0.999 (the property test's bound). Energy `v^2/2 - mu/r` at periapsis: with `cos E - e` and `1 - e cos E` taken plainly, worst 5.3e-14 / 5.0e-12 / 3.4e-10 at e = 0.9 / 0.99 / 0.999, growing as `(1+e)/(1-e)^2`; worked from `1 - e` and `1 - cos E = sin^2 E / (1 + cos E)`, 2.8e-14 / 1.8e-13 / 7.9e-13, the conditioning of `v^2/2 - mu/r` itself. Those maxima came from too few samples. Over 1.2 million states, a third at periapsis, the worst is 1.6e-15 (1+e)/(1-e), and 1.4e-15 once `mu = (n a)^2 a` shares its rounding with the velocity's `n a`. The floor is the perifocal basis, whose norm is off by up to 5 ulp.
- Bench (Ryzen 7 9800X3D): 70 ns a solve, 107 ns a position.
- h0: an equatorial sunrise on a zero-tilt body comes 1.06 min before a quarter day with the sun's 16' alone, and 3.3 min with 34' refraction added, as `50' / 15' per min` predicts (3.40 min on a body tilted 23.44 deg).
