# Star System generation (M2 slice 5 research)

Legend: [V] checked at the primary source this session (URL). [S] secondary source (URL). [M] from memory, unverified. [calc] computed here. Extends section 3 of [orbits-and-star-systems.md](orbits-and-star-systems.md).

## 1. Habitable zone: Kopparapu et al.

- Formula: `S_eff = S_sun + a T + b T^2 + c T^3 + d T^4`, `T = Teff - 5780 K`, distance `d = sqrt((L/Lsun) / S_eff)` AU. Valid 2,600 K <= Teff <= 7,200 K [V]: https://arxiv.org/pdf/1301.6674 (v2, 7 Feb 2013).
- The published paper (ApJ 765, 131) lost proof-stage corrections. The erratum (ApJ 770, 82, 24 May 2013) replaced Table 3 [V]: https://iopscience.iop.org/article/10.1088/0004-637X/770/1/82/pdf . It says the coefficients changed by about 1.5%, so arXiv v2 holds the old numbers [V, same page]. Use the erratum.

**Erratum Table 3 (ApJ 770, 82), 1 Earth mass [V]:**

| | Recent Venus | Runaway Greenhouse | Moist Greenhouse | Maximum Greenhouse | Early Mars |
| --- | --- | --- | --- | --- | --- |
| S_eff_sun | 1.7763 | 1.0385 | 1.0146 | 0.3507 | 0.3207 |
| a | 1.4335e-4 | 1.2456e-4 | 8.1884e-5 | 5.9578e-5 | 5.4471e-5 |
| b | 3.3954e-9 | 1.4612e-8 | 1.9394e-9 | 1.6707e-9 | 1.5275e-9 |
| c | -7.6364e-12 | -7.6345e-12 | -4.3618e-12 | -3.0058e-12 | -2.1709e-12 |
| d | -1.1950e-15 | -1.7511e-15 | -6.8260e-16 | -5.1925e-16 | -3.8282e-16 |

The PDF text extraction scrambled the row labels, so the rows are mapped by order and magnitude; the S_eff_sun row (1.7763, 1.0385, ...) matches the sun-edge distances the erratum prints in its Table 1.

- Old arXiv v2 constants for contrast [V]: 1.7753, 1.0512, 1.0140, 0.3438, 0.3179. Its max-greenhouse edge is 1.70 AU, the erratum's is 1.67 AU.
- Kopparapu et al. 2014 (ApJ 787, L29) adds planet-mass dependence for the runaway edge only [V]: https://arxiv.org/pdf/1404.5292 (v2, 12 May 2014). Its 1 Me row also changed other edges (it is a later model, not an erratum fix):

| 2014 Table 1 | S_eff_sun | a | b | c | d |
| --- | --- | --- | --- | --- | --- |
| Runaway 1 Me | 1.107 | 1.332e-4 | 1.58e-8 | -8.308e-12 | -1.931e-15 |
| Runaway 5 Me | 1.188 | 1.433e-4 | 1.707e-8 | -8.968e-12 | -2.084e-15 |
| Runaway 0.1 Me | 0.99 | 1.209e-4 | 1.404e-8 | -7.418e-12 | -1.713e-15 |
| Max greenhouse | 0.356 | 6.171e-5 | 1.698e-9 | -3.198e-12 | -5.575e-16 |

- [calc] Sun (Teff 5780 K, L = 1), erratum: Recent Venus 0.750 AU, runaway 0.981, moist 0.993, max greenhouse 1.689, early Mars 1.766. 2014 1 Me: runaway 0.950, max 1.676.
- The erratum's own Table 1 prints 0.97 and 1.67 AU, about 1% off its Table 3 for these two edges [V vs calc]. Tests need a tolerance of about 2%.
- [calc] M dwarf (Teff 3000 K, L = 0.0015): runaway 0.042 AU, max greenhouse 0.081 AU. F star (7200 K, L = 5): 2.03 and 3.42 AU.
- Outside 2,600-7,200 K, clamp Teff and flag it. Giants and white dwarfs are out of range: use no HZ.

## 2. Tidal locking: Gladman et al. 1996

- Icarus 122, 166-192, DOI 10.1006/icar.1996.0117 [S, abstract page only]: https://www.sciencedirect.com/science/article/pii/S0019103596901177 . The full text was not reachable.
- Despin time `t = omega a^6 I Q / (3 G m_p^2 k2 R^5)`, `I = 0.4 m_s R^2`, `k2 = 1.5 / (1 + 19 mu / (2 rho g R))`, `g = G m / R^2`, mu = 3e10 N/m^2 rock, 4e9 icy, Q = 100 typical [S, formula reproduced with this attribution]: https://arxiv.org/pdf/1407.1214 (eqs. 6-7, written there for the primary). Same formula on Wikipedia "Tidal locking" citing pp. 169-170 [S].
- Caveats stated by the citing paper: it assumes low eccentricity and may be off by orders of magnitude [S].
- [calc] Moon (omega from 12 h, a = 384,400 km, mu = 3e10, Q = 100): rho = 3342 kg/m^3, g = 1.62 m/s^2, k2 = 0.048, t = 2.4e7 yr (24 Myr).
- [calc] Earth by the Moon (24 h start, same mu and Q): k2 = 0.82, t = 7.7e9 yr. Real Earth is not locked after 4.5 Gyr, so the order is plausible.
- `t` scales as a^6: halving `a` cuts `t` by 64.
- [calc] For a planet despun by its moon at a fixed angular size `theta`, `a ~ R_m / theta` and `m_m ~ R_m^3`, so `t ~ theta^-6` whatever the moon's radius: 7.7 Gyr for our moon (0.52 deg), about 0.15 Gyr at 1 deg, 2 Myr at 2 deg. A large physical moon stands only beside a young planet or a locked one; the formula holds `a` fixed, while tides push the moon outward.

## 3. Main sequence: Eker et al. 2018

All [V], https://arxiv.org/pdf/1807.02568 (MNRAS 479, 5491), Tables 4 and 5.

| M (Msun) | 0.179-0.45 | 0.45-0.72 | 0.72-1.05 | 1.05-2.4 | 2.4-7 | 7-31 |
| --- | --- | --- | --- | --- | --- | --- |
| a | 2.028 | 4.572 | 5.743 | 4.329 | 3.967 | 2.865 |
| b | -0.976 | -0.102 | -0.007 | 0.010 | 0.093 | 1.105 |

- `log10(L/Lsun) = a log10(M/Msun) + b`.
- Radius, 0.179-1.5 Msun: `R = 0.438 M^2 + 0.479 M + 0.075` (Rsun; scatter 0.176 Rsun).
- Teff, 1.5 < M <= 31: `log10 Teff = -0.170 (log10 M)^2 + 0.888 log10 M + 3.671`. Radius there comes from `L = 4 pi R^2 sigma Teff^4`; Teff below 1.5 Msun likewise.
- Pieces are discontinuous at the breaks. Below 0.179 Msun the relations are extrapolated: flag it.

## 4. Mass function, lifetimes, giants and white dwarfs

- Kroupa 2001 [V eq. 1-2], https://arxiv.org/pdf/astro-ph/0009005 : `xi(m) ~ m^-alpha`, alpha = 0.3 (0.01-0.08), 1.3 (0.08-0.5), 2.3 (0.5-1.0), 2.3 (above 1.0). Break masses 0.08 and 0.5 Msun. Uncertainties +-0.7, 0.5, 0.3, 0.7. Segments 3 and 4 share alpha, so use one tail above 0.5.
- Lifetime `t_ms ~ 10 Gyr (M/Msun)^-2.5` [M]: textbook scaling from `L ~ M^3.5` at fixed fuel fraction. [calc] weight `t_ms/T` at 8 Msun is 0.0055 for T = 10 Gyr, so skipping it overproduces massive stars about 180x. The 1 Msun real value is nearer 10 Gyr and falls faster than M^-2.5 at high mass: fine for a game.
- Local census, giants: the Gaia Catalogue of Nearby Stars (100 pc, 331,312 objects) finds 1,573 giants with `M_G < 3.85` and `G_BP-G_RP > 0.91` [V]: https://arxiv.org/pdf/2012.02061 . [calc] 0.47%. A mass-limited volume sample has even fewer giants per star.
- Within 10 pc: 20 white dwarfs among 375 stars F to early L (about 5%), and no giants, only four subgiants [S, via search summary of Reyle et al. 2021, A&A, https://www.aanda.org/articles/aa/full_html/2021/06/aa40985-21/aa40985-21.html ; page blocked, not read]. RECONS: red dwarfs are 75% of stars within 10 pc [S]: https://ui.adsabs.harvard.edu/abs/2018AAS...23134917H/abstract .
- Evolution rule (suggestion, [M] for the 10% giant phase; roughly right for a 1 Msun star): age < t_ms: main sequence. t_ms <= age < 1.1 t_ms: giant. Older: white dwarf. Remnant mass about 0.6 Msun (the observed white dwarf peak [V], https://arxiv.org/pdf/1007.2659 ), radius about 0.0125 Rsun (R ~ M^(-1/3), 0.01 Rsun quoted for the same mass there [V]).
- White dwarf cooling, Mestel's law `t_cool ~ (1e8 yr / A) (M/Msun)^(5/7) (L/Lsun)^(-5/7)`, A = atomic weight (12 for carbon) [V eq. 22; the prefactor digits were garbled in text extraction, so confirmed by [calc]: A = 12, L = 10^-4.5 gives 1.4e10 yr, and the paper says about 1e10 yr]: https://arxiv.org/pdf/1007.2659 .
- Inverted [calc]: `L/Lsun = (M/Msun) (1e8 / (A t_cool/yr))^(7/5)`. At A = 12, 1 Gyr gives about 1.2e-3 Lsun, 10 Gyr about 4.6e-5. Teff from `L` and `R`.

## 5. Roche limit

- Fluid satellite `d = 2.44 R_p (rho_p / rho_m)^(1/3)`; Chandrasekhar's more precise 2.423; rigid `d = R_p (2 rho_p/rho_m)^(1/3) = 1.26 R_p (...)^(1/3)` [S]: https://www.wikiwand.com/en/Roche_limit , https://arxiv.org/pdf/0708.1678 (uses 2.423). One paper cites 2.455 for Chandrasekhar [S, https://arxiv.org/pdf/2005.06744]; sources disagree between 2.42 and 2.46. Not checked at a primary source.
- [calc] Earth and a Moon-density body: fluid 18,240 km (2.423) or 18,370 (2.44); rigid 9,490 km.
- Rule: inner moon limit = 2.44 for rocky moons (fluid, conservative), 1.26 never needed.

## 6. Moon stability: Domingos, Winter and Yokoyama 2006

- MNRAS 373, 1227, "Stable satellites around extrasolar giant planets". Critical semi-major axis in Hill radii [S, ADS abstract text through search; the PDF and abstract page were blocked]: https://ui.adsabs.harvard.edu/abs/2006MNRAS.373.1227D/abstract
  - Prograde: `a_E = 0.4895 (1 - 1.0305 e_p - 0.2738 e_sat) R_H`.
  - Retrograde: `a_E = 0.9309 (1 - 1.0764 e_p - 0.9812 e_sat) R_H`.
- Fitted for mass ratio <= 1e-3 [S]. A 2026 paper argues the fit overestimates a_crit [S]: https://link.springer.com/article/10.1134/S0038094626600204 . Use a safety factor (e.g. 0.5 of a_E).
- `R_H = a (m / 3M)^(1/3)` [M, standard]. [calc] Earth: R_H = 1.50e6 km, prograde limit (e = 0) 7.3e5 km.

## 7. Planet spacing

- Gladman 1993 (Icarus 106, 247): two planets stable for separation > `2 sqrt(3)` mutual Hill radii [S, quoted in the abstract of Chambers et al., not read at source].
- Chambers, Wetherill and Boss 1996 (Icarus 119, 261): three or more planets with Delta < 10 mutual Hill radii are always unstable; wider ones may be; `log t = b Delta + c` for first close encounter [S, ADS abstract by search]: https://ui.adsabs.harvard.edu/abs/1996Icar..119..261C/abstract . The slope scales with mass `m^(1/4)` [S].
- Pu and Wu 2015 (ApJ 807, 44): Kepler systems with four or more planets cluster near 12 mutual Hill radii. Their N-body runs: survive 1 Gyr at Delta >= 10 if circular and coplanar, >= 12 if e ~ 0.02 [V abstract]: https://arxiv.org/abs/1502.05449 . Note: the brief's "median ~20" is not in the abstract; use 12.
- `R_H,m = ((a1+a2)/2) ((m1+m2)/(3 M*))^(1/3)`. Heuristic: `a(i+1) = a(i) + K R_H,m`, K drawn in [10, 14] (Pu and Wu draw K from a normal around a mean, eq. 9 [V]).
- Do not spread beyond 20 or the system looks sparse; stay above 10.

## 8. Planet radius: Chen and Kipping 2017 ("Forecaster")

ApJ 834, 17 [V], https://arxiv.org/pdf/1603.08614 Table 1, median values:

| Class | `R ~ M^S`, S | Range |
| --- | --- | --- |
| Terran | 0.279 (+0.009, -0.009) | up to 2.04 Me (+0.66, -0.59) |
| Neptunian | 0.589 (+0.044, -0.031) | 2.04 Me to 0.414 MJ (+0.057, -0.065) |
| Jovian | -0.044 (+0.017, -0.019) | 0.414 MJ to 0.0800 Msun (+0.0081, -0.0072) |
| Stellar | 0.881 (+0.025, -0.024) | above 0.08 Msun |

- Terran constant 1.008 R_earth at 1 Me (+0.046, -0.045) [V]. Dispersions: 4.0%, 14.6%, 7.4%, 4.4% [V]. Exact printed S(1) was "0.2790".
- [calc] 0.414 MJ = 131.6 Me with M_J = 317.8 Me [M]. Continuity fixes the constants of the upper pieces.

## 9. Frost line

- Kennedy and Kenyon 2008 locate the snow line where the disc mid-plane is 170 K, and say it crosses "the canonical distance of 2.7 AU" at 5e5 yr for the Sun; Hayashi 1981 is their minimum-mass nebula reference [V]: https://arxiv.org/pdf/0710.1065 . They find a weak mass dependence once pre-main-sequence evolution is included [S, via search summary].
- [calc] A blackbody grain at 170 K sits at `a = 2.7 sqrt(L/Lsun)` AU if `T = 280 K (L/Lsun)^(1/4) (a/AU)^(-1/2)` (Hayashi's 280 K [M]; 280/170 squared = 2.71). Use this as the game rule and say so in code.

## 10. How other tools let authors override physics (ideas only)

Both are closed source.

| Tool | Author sets | Derived | On conflict |
| --- | --- | --- | --- |
| SpaceEngine | Per planet script [V]: Mass, Radius, RotationPeriod, Obliquity, TidalLocked, Orbit SemiMajorAxis or Period or MeanMotion or GravParam, e, i, angles | Period from SemiMajorAxis and parent mass if omitted; with TidalLocked, rotation values are ignored and derived from the orbit; unlisted tags generated unless disabled by flags | Explicit value wins; tidal lock overrides hand-set rotation. https://spaceengine.org/manual/making-addons/creating-a-planet/ |
| Universe Sandbox | Mass, radius, orbital elements in the editor [S] | Density from mass and radius; orbital elements are read off the simulated motion relative to the Orbital Parent [S] | Lock icons: keeping one value fixed forces the tied ones to change, e.g. mass up with radius locked gives higher density [S]. Changing a parent's mass changes the child's elements [S]. https://universesandbox.fandom.com/wiki/Orbital_Parent |

Idea for us: an explicit author value always wins and the rest is derived. Where an explicit value breaks a derivation, say so (a Reported flag) instead of silently overriding.

## Consequences for slice 5

- Kopparapu: erratum Table 3 constants (section 1), clamp Teff to 2,600-7,200. Sun, test: runaway 0.95-1.00 AU, moist 0.99 +-0.02, max greenhouse 1.67-1.70, Recent Venus 0.75, early Mars 1.77 (2% tolerance). Inner edge = Runaway, outer = Maximum Greenhouse.
- Eker 2018: six-piece L(M), quadratic radius to 1.5 Msun, Teff(M) above. Test: Sun-mass star near 1 Lsun within 20%.
- Kroupa: alpha 1.3 on 0.08-0.5, 2.3 above 0.5, weight by `min(1, 10 Gyr M^-2.5 / T)`.
- Lifecycle: age < t_ms main sequence; 10% of t_ms giant; then 0.6 Msun, 0.0125 Rsun white dwarf with Mestel `L`. Giants and white dwarfs have no HZ.
- Roche: fluid 2.44 R_p (rho_p/rho_m)^(1/3) as the inner moon limit. Outer: 0.4895 (1 - 1.0305 e_p - 0.2738 e_m) R_H times a safety factor; reject if the inner limit exceeds the outer.
- Tide lock: Gladman formula, mu = 3e10 (rock) or 4e9 (ice), Q = 100, I = 0.4 m R^2. Test: Moon about 2.4e7 yr, order 1e7-1e8.
- Spacing: K in [10, 14] mutual Hill radii, `a(i+1) = a(i) + K R_H,m`. Test: all adjacent gaps >= 10.
- Frost line `2.7 sqrt(L/Lsun)` AU. Planet radius: Forecaster exponents 0.279 / 0.589 / -0.044, breaks 2.04 Me and 0.414 MJ.
- Overrides: author values win, rest derived, conflicts reported (section 10).
- Unverified: Gladman full text, Domingos at the paper, Roche 2.423 at a primary, lifetime exponent, giant fraction at 10 pc.
