# Galaxy and sky query (M2 slice 6 research)

Scope: numbers for a procedural Milky-Way-like galaxy (8 ly Sectors, Poisson star counts from thin disc + thick disc + bulge + spiral modulation) and a sky query returning stars to apparent V 6.5 (~9,100 all-sky) plus glow tiles. Covers structure, local density, dust, bolometric correction, V to lux, CIE colour data and licences, and bright-star statistics. Extends section 4 of [orbits-and-star-systems.md](orbits-and-star-systems.md) and [star-systems.md](star-systems.md).

Legend: [V] checked at the primary source this session (URL). [S] secondary source (URL). [M] from memory, unverified. [calc] computed here.

## 1. Galaxy structure

Bland-Hawthorn & Gerhard 2016 (ARA&A 54, 529), PDF text read [V]: https://arxiv.org/abs/1602.07702

- Sun: R0 = 8.2 +- 0.1 kpc ("adopted best estimate"); z0 = 25 +- 5 pc above the plane [V].
- Thin disc: exponential scale length Rt ~ 2.6 kpc (20% uncertainty); scale height zt = 300 +- 50 pc [V].
- Thick disc: RT = 2.0 +- 0.2 kpc (high-[alpha/Fe] definition); zT = 900 +- 180 pc [V].
- Thick/thin local density ratio f = 4% +- 2% (25 photometric surveys); column-density ratio 12% +- 4%; dynamics give ~6% [V]. Ratios are 2.6x higher extrapolated to the Galactic Centre [V].
- Masses: thin disc 3.5 +- 1 e10 Msun, thick disc 6 +- 3 e9, total stellar 5 +- 1 e10; bulge plus inner disc in the VVV box ~1.5e10 (bulge dynamical 1.84 +- 0.07 e10) [V].
- Long bar: half-length 5.0 +- 0.2 kpc [V]. Bulge scale lengths inside 1 kpc: (0.70 : 0.44 : 0.18) kpc along (x : y : z), nearly exponential [V].
- Juric et al. 2008 (ApJ 673, 864; SDSS M dwarfs, 35% binary-corrected): thin L1 = 2600 pc, H1 = 300 pc; thick L2 = 3600 pc, H2 = 900 pc; thick/thin 12% [V]: https://arxiv.org/abs/astro-ph/0510520 . BHG16 prefers the shorter RT and f = 4% (Juric is high on f) [V, BHG16].
- [calc] Thin-disc surface density at the Sun: `M/(2 pi Rd^2) exp(-R0/Rd)` = 35 Msun/pc^2; mid-plane mass density 35/(2 x 300) = 0.058 Msun/pc^3, plausible.
- Spiral arms: Reid et al. 2019 (ApJ 885, 131), ~200 maser parallaxes: four-arm spiral; average pitch angle ~10 deg for Norma-Outer, Sct-Cen-OSC, Sgr-Car, Perseus; R0 = 8.15 +- 0.15 kpc; arm widths 0.2-0.65 kpc (young stars, not old) [V]: https://arxiv.org/abs/1910.03357 .
- Old-star arm contrast is weak: Drimmel & Spergel 2001 (ApJ 556, 181; COBE/DIRBE) model the stars as a disc (scale length 0.28 R0, ~2.2 kpc) plus two dominant arms; the arm/inter-arm NIR surface-brightness ratio is only 1.2 (J) and 1.32 (K) [V]: https://arxiv.org/abs/astro-ph/0101259 .
- [calc] With `(1 + A cos)` modulation, ratio `(1+A)/(1-A)` = 1.32 gives A = 0.14. Young-star arms are far stronger (not needed for the Poisson field).

## 2. Local stellar density

- Gaia Catalogue of Nearby Stars (Smart et al. 2021, A&A 649, A6): luminosity function gives 0.081 +- 0.003 main-sequence stars/pc^3 (M_G 2 to 20.5, "including part of giant stars" up to late-L) [V]: https://arxiv.org/abs/2012.02061 . Counts Gaia sources (resolved components), not systems; white dwarfs are separate [V] (their own density was not extracted this session).
- RECONS (Henry et al. 2018): 52 systems within 5 pc = 0.099 systems/pc^3 [V]: https://arxiv.org/abs/1804.08812 . Counts systems, includes the whole sample (white dwarfs, M dwarfs, brown dwarfs not separated here).
- Older figure 0.14 stars/pc^3 = 0.0040/ly^3 [S, textbook, from slice 5 notes]: higher than both [V] values. [calc] 1 pc^3 = 34.69 ly^3; Sector = 512 ly^3 = 14.8 pc^3.
- [calc] Mean per Sector at the Sun: 0.081 gives 1.20 stars; 0.099 systems gives 1.46 systems; 0.14 gives 2.05. Resolve to stars (e.g. 0.081 MS + ~0.005 WD [M] ~ 0.086/pc^3) and expand multiples in the star-system generator, not in the Sector count.

## 3. Dust

- Gontcharov 2016 (arXiv:1606.09483) uses a Parenago layer `A_V = A0 ZA (1 - exp(-r |sin b| / ZA)) / |sin b|` with typical A0 = 1.5 mag/kpc in the equatorial plane and ZA = 0.1 kpc [V]: https://arxiv.org/abs/1606.09483 . Its table of literature fits spans ~1.2 to 2.2 mag/kpc (column labels lost in text extraction, so unattributed) [V].
- Drimmel & Spergel 2001 dust: exponential disc with scale length 0.28 R0 (~2.2 kpc; R0 = 8 kpc in that paper) [V]; scale height flaring 134 pc (inner) to 188 pc at the Solar circle, near the "F98" 152 pc [V]; four spiral arms plus the local Orion arm [V]. Source: the arXiv paper above.
- R_V = A_V/E(B-V) = 3.1 [M] (Cardelli, Clayton & Mathis 1989; not fetched).
- 0.7 mag/kpc not found at a primary source; 1-2 mag/kpc is supported. Misiriotis et al. 2006 not fetched.

## 4. Bolometric correction

- Flower 1996 polynomials as reprinted by Torres 2010 (AJ 140, 1158), Table 1 [V]: https://arxiv.org/abs/1008.3913 . `BC_V = a + b x + c x^2 + d x^3 + e x^4 + f x^5`, `x = log10 Teff`.

| coeff | x < 3.70 | 3.70 < x < 3.90 | x > 3.90 |
| --- | --- | --- | --- |
| a | -0.190537291496456E+05 | -0.370510203809015E+05 | -0.118115450538963E+06 |
| b | 0.155144866764412E+05 | 0.385672629965804E+05 | 0.137145973583929E+06 |
| c | -0.421278819301717E+04 | -0.150651486316025E+05 | -0.636233812100225E+05 |
| d | 0.381476328422343E+03 | 0.261724637119416E+04 | 0.147412923562646E+05 |
| e | none | -0.170623810323864E+03 | -0.170587278406872E+04 |
| f | none | none | 0.788731721804990E+02 |

- Torres states no outer limits (only the three intervals); Flower's table spans roughly 3.5 to 4.6 [M]. Cool end is poor: BC_V is too negative by 1.2 mag (CU Cnc) and 1.7 mag (CM Dra) for M dwarfs [V].
- [calc] Evaluated: 3,500 K -2.31; 4,500 K -0.60; 5,772 K -0.08; 6,500 K +0.01 (positive, as Torres notes tables can violate BC <= 0); 10,000 K -0.25; 20,000 K -1.89; 30,000 K -2.89; 40,000 K -3.80. Max near 6,500 K.
- Zero point: `M_bol = M_V + BC_V = V + 31.572 + BC_V` for the Sun; a BC table fixes M_bol,sun; with V_sun = -26.76 +- 0.03 and 4.74, BC_sun = -0.072 [V, Torres eq. 7; calc], Flower gives -0.08 [calc].
- IAU 2015 B2: `M_Bol = 0` is L = 3.0128e28 W; `m_Bol = 0` is 2.518021002e-8 W/m^2; M_Bol = 4.74 for the nominal L_sun = 3.828e26 W [V]: https://arxiv.org/abs/1510.06262 (full text read). Apparent: `M_bol = 4.74 - 2.5 log10(L/Lsun)`, `M_V = M_bol - BC_V`.

## 5. V magnitude to lux

- Form: `m_V = -2.5 log10(E/lux) + C`.
- Allen (1973, p. 197): a V = 0 star outside the atmosphere gives E = 2.54e-6 lx, so C = -13.99 [S, quoted in Bara et al., arXiv:1710.06755]: https://arxiv.org/abs/1710.06755 (Allen itself not read). That paper derives 2.55e-6 lx for a Vega-like 9,550 K blackbody with Johnson V rescaled so Vega = 0.00 [V].
- Wikipedia/vCalc use C = -14.18 (E0 = 2.13e-6 lx), 16% lower [S, not primary]: https://en.wikipedia.org/wiki/Illuminance . Spread between sources ~0.2 mag. Use -13.99.
- [calc] Sun at V = -26.76: 1.3e5 lx (the usual ~1.3e5 lx). V = 6.5: 6.5e-9 lx. Flux scales with spectrum: a cool star's photopic lux per V differs by a few percent from Vega's.

## 6. CIE colour data, licences, sRGB

- CIE 1931 2 deg CMFs, 360-830 nm at 1 nm, from CIE 018:2019 Table 6; DOI 10.25039/CIE.DS.xvudnb9b [V]: https://cie.co.at/datatable/cie-1931-colour-matching-functions-2-degree-observer . The dataset metadata JSON lists licence "Creative Commons Attribution-ShareAlike 4.0 International (CC BY-SA 4.0)" [V]: https://files.cie.co.at/Publications-datasets/CIE_xyz_1931_2deg.csv_metadata.json . The CSV has 471 rows [V]. CC BY-SA is a share-alike licence: shipping the table or a derived table in a game may impose SA on that data file. Legal reading is not mine [M]; prefer the analytic fit below.
- CVRL (cvrl.ucl.ac.uk): home page fetched; no copyright or licence text found; cvrl.org itself was unreachable. Terms unverified, so do not rely on it.
- Wyman, Sloan & Shirley 2013, JCGT 2(2), 1-11 [V]: https://jcgt.org/published/0002/02/01/paper.pdf . Licence: the paper is CC BY-ND 3.0; authors allow reuse of first-page text and images for scholarly summaries with citation [V]. Coefficients are numbers; implement the formula and cite [M].
- Formula: `x = 0.362 g(w;442.0,.0624,.0374) + 1.056 g(w;599.8,.0264,.0323) - 0.065 g(w;501.1,.0490,.0382)`; `y = 0.821 g(w;568.8,.0213,.0247) + 0.286 g(w;530.9,.0613,.0322)`; `z = 1.217 g(w;437.0,.0845,.0278) + 0.681 g(w;459.0,.0385,.0725)`; `g(w;m,a,b) = exp(-0.5 ((w-m) s)^2)`, `s = a` for w < m else `b`, w in nm [V].
- Accuracy: max squared error 2.0e-4 (x), 6.4e-5 (y), 4.9e-4 (z); mean squared 3.1e-5, 7.1e-6, 1.6e-5, below between-subject measured variance (1.2e-3, 3.8e-4, 3.7e-3 max) [V]. The single-lobe fit is cruder.
- Illuminant A: Planckian radiator, CIE defines the SPD with T = 2848 K and c2 = 1.435e-2 m K (the 1931 value), equal to 2856 K at c2 = 1.4388e-2 [S]: https://en.wikipedia.org/wiki/Standard_illuminant ; chromaticity x = 0.44757 (0.44758), y = 0.40745 [S]. CIE standard text not fetched.
- [calc] Integrating Planck over the CIE CSV: 2848 K / c2 1.435e-2 gives (0.447574, 0.407439); 2856 K / 1.4388e-2 gives (0.447539, 0.407429). Both match to 1e-4. The 1.4388e-2 constant with 2848 K does not (0.4481, 0.4076). With the Wyman fit: (0.4468, 0.4088), error ~1.4e-3, fine for colour.
- sRGB, IEC 61966-2-1, W3C/ICC copy (matrix text read; minus signs lost in extraction) [V]: https://www.w3.org/Graphics/Color/srgb.pdf . XYZ (D65) to linear: `[ 3.2406255 -1.537208 -0.4986286; -0.9689307 1.8757561 0.0415175; 0.0557101 -0.2040211 1.0569959 ]`. Encoding threshold 0.0031308 / 0.04045 [V].

## 7. Bright star counts

- BSC 5th ed. (Hoffleit & Warren): "contains 9110 objects", "magnitude 6.5 and brighter" [V]: https://www-kpno.kpno.noirlab.edu/Info/Caches/Catalogs/BSC5/bsc5.html . 14 of these are novae or extragalactic, so 9,096 stars [S]: https://cdsarc.u-strasbg.fr/viz-bin/ReadMe/V/50 . The BSC data file itself could not be downloaded.
- Luminosity classes [calc from HYG v4.1, a secondary merge of Hipparcos, Yale and Gliese]: https://github.com/astronexus/HYG-Database . 8,920 stars with mag <= 6.5; crude parse of the spectral type: III 3,702; V 2,757; IV 937; II 223; I 333; WD 4; unclassified 964. Of the 7,956 classified: giants (II + III) 49%, dwarfs (V) 35%, subgiants 12%, supergiants 4%. Treat as +-5%, not authoritative.

## Consequences for slice 6

- Constants: R0 = 8.2 kpc, z0 = 25 pc, thin Rd 2.6 kpc / hz 300 pc, thick RT 2.0 kpc / hT 900 pc, f = 4% (BHG16) [V]. Use exponential vertical profiles (BHG16 and Juric fits are exponential).
- Normalisation: local density 0.081 MS stars/pc^3 (+ WD) = 0.0023/ly^3, 1.2 stars per Sector [V, calc]. Calibrate so thick adds f x thin at the Sun.
- Bulge: ellipsoid with scales (0.70, 0.44, 0.18) kpc inside 1 kpc, bar half-length 5 kpc, bulge mass ~0.3 of 5e10 total stellar [V]; mass-ratio normalisation then number-ratio equals mass-ratio at the same mean stellar mass.
- Spiral: four arms, pitch ~10 deg, modulation `1 + A cos(m(phi - ln(R/R0)/tan(pitch)))` with A about 0.15 (arm/inter-arm 1.3) for old stars [V, calc]. Tunable; not measured as a volume contrast.
- Dust: `A_V = 1.5 mag/kpc` equatorial, Parenago layer ZA ~100 pc (or ~150 pc scale height), radial scale 2.2 kpc; R_V 3.1 [V, M]. Total to 1 kpc in plane ~1.5 mag.
- Photometry: `M_bol = 4.74 - 2.5 log10 L`, `V = M_bol - BC(Teff) + 5 log10(d/10 pc) + A_V`; BC polynomials from section 4. Clamp BC below 3,500 K (M dwarfs wrong by >1 mag), cap hot end near 40,000 K.
- Lux: `E = 10^(-(m_V + 13.99)/2.5)` lux; V = 6.5 is 6.5e-9 lx [S, calc]. Uncertainty ~0.2 mag between sources.
- Colour: Wyman fit in the offline/colour tool, then XYZ to sRGB with the W3C matrix; sanity gate with Illuminant A (0.4476, 0.4074) and the 1e-3 tolerance for the fit. Do not embed the CIE CSV unless CC BY-SA is acceptable (record in `third-party-notices.md`).
- Count target: ~9,096 stars to V 6.5; expect about half giants (II+III), 35% dwarfs [calc]. Use this split to calibrate the luminosity function, not just an IMF; the 42,000 MS-only count is the failure mode.

## Outcome

Built in slice 6 ([universe-galaxy.md](../design/universe-galaxy.md)). With 0.086 stars/pc³ (Gaia's 0.081 over the population's 94% main-sequence and giant share) and the dust above, the sky from the Sun's place holds 9,825 stars to V 6.5. That took giants for 15% of the main-sequence life, not 10% (7,600 stars); 45% of the sky's stars are then giants, near HYG's 49%. The colour table uses the Wyman fit, so no CIE data is embedded and nothing needs a notice.
