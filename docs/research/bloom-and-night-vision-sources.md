# Bloom and night vision: the primary sources (CaelithasEngine) - 2026-12

Date: 2026-12-14. Legend as in [bloom-and-night-vision.md](bloom-and-night-vision.md): [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory; [calc] = our arithmetic; [A] = analysis.

Scope: the questions that write-up left open before M3 slice 22. They are the scotopic tint's constants, Jensen's and Kirk's night models, Jimenez's bloom, Spencer's glare PSF and the CIE 191 mesopic model. Not read: the Krawczyk 2005 paper (403; its talk slides were used), Jimenez's 407 MB slide deck (his page and replies were used), and CIE 191 itself (paywalled; BIPM quotes it).

## 1. Scotopic luminance and the blue tint

- [V] `V = Y (1.33 (1 + (Y + Z) / X) - 1.68)` is Larson, Rushmeier and Piatko 1997, eq. 13: a least-squares fit to the Macbeth chart, from CIE XYZ. It is not Durand and Dorsey's, who take rod input from a linear combination of RGB after Pattanaik et al. 1998 and do not print it. Thompson et al. 2002, eq. 7, repeat it and cite Larson. https://radsite.lbl.gov/radiance/papers/lbnl39882/tonemap.pdf, https://jamesferwerda.com/wp-content/uploads/2015/06/j09_thompson02_jgt.pdf
- [V] The tint (1.05, 0.97, 1.27) is Durand and Dorsey 2000, section 3.2. Hunt's data put a white seen in the dark at x = 0.3, y = 0.3, "normalized RGB = (1.05, 0.97, 1.27) on a typical NTSC display". Their eq. 5 adds it on the rod term only: `r_d = m_C r_w + 1.05 k m_R s_w`, and likewise for green and blue. Here k is a mesopic factor. They allow a bluer colour for drama. https://people.csail.mit.edu/fredo/PUBLI/EGWR2000/durandInteractiveTM.pdf
- [V] Krawczyk, Myszkowski and Seidel 2005 (talk slides) reuse the three numbers as `rgb / Y · L · (1 − σ) + tint · L · σ`, with rod sensitivity `σ(Y) = 0.04 / (0.04 + Y)` after Hunt. https://pdfs.semanticscholar.org/3fa5/791136c301cf6a4768057dffeb6728969978.pdf
- [calc] In linear Rec.709 with D65, xy (0.3, 0.3) at Y = 1 is (1.039, 0.962, 1.261), and its luminance is 1. The NTSC triple has Rec.709 luminance 1.0087.
- [V] Jensen et al. 2001 give no constants. They apply "the blue-shift … for XYZV images" from a "Night rendering" technical report, which this session could not find, and render 40 spectral samples, so their V is exact. https://graphics.stanford.edu/~henrik/papers/nightsky/nightsky.pdf
- [V] No canonical rod weights exist for linear Rec.709. One preprint gives (0.0184, 0.5673, 0.3498) against photopic Y. Across methods blue spans 0.14 to 0.63 once normalised, depending on the primary spectra assumed. Uchida, arXiv 2609.24819, Table 1. https://arxiv.org/pdf/2609.24819

## 2. Kirk 2011 and Patry 2021

- [V] Kirk and O'Brien (Berkeley report EECS-2011-91, of the SIGGRAPH 2011 paper) print the following.
  - The gains, eq. 5.3: `g = 1 / sqrt(1 + 0.33 (q_cone + κ q_rod))`, with κ1 = 0.25 for L and M and κ2 = 0.4 for S.
  - The opponent transform, eq. 5.4.
  - The shift, eq. 5.5, with ρ = 1.111, 0.939, 0.4 and 0.15, α = 0.619, gains x = y = 15 and z = 5, and cone maxima 0.637, 0.392 and 1.606.
  - The range reduction, eq. 5.9, with β = 1 and γ from 0.25 to 0.5.
  - The RGB route fits a 4 × 3 matrix H from RGB to LMSR by least squares, with "high residual". Neither H nor the display matrix is printed. https://www2.eecs.berkeley.edu/Pubs/TechRpts/2011/Archive/EECS-2011-91.pdf
- [V] Patry's real-time form (Sucker Punch, Advances 2021) is `rgb + matRgbFromLmsGain · rsqrt(1 + lmsr.xyz) · lmsr.w`, with two precomputed matrices.
  - His constants are refitted: m = (0.63721, 0.39242, 1.6064), k = (0.2, 0.2, 0.29), K = 45, S = 10, k3 = 0.6, r_w = 0.139, p = 0.6189.
  - The matrices are not published. https://advances.realtimerendering.com/s2021/jpatry_advances2021/index.html
- [A] Either model needs our own LMSR matrices for Rec.709 under D65, from the Stockman–Sharpe cone fundamentals and V′(λ). Nobody publishes them, so M3 uses the tint.

## 3. Jimenez's bloom (Call of Duty: Advanced Warfare, SIGGRAPH 2014)

- [V] From the author's own page and his replies to comments:
  - Karis weights `1 / (1 + luma)` act per 2 × 2 block, as a renormalised average, on the first down step only.
  - The tent and the 13 taps are filtered on the fly in both chains.
  - By default every level has the same radius in UV space.
  - There is no threshold, the bloom layer is mixed at "say 0.04", and he exposes after bloom, which he calls equivalent to bloom on the exposed image.
  - Levels add up the chain. No GPU cost and no mip count are given. https://www.iryoku.com/next-generation-post-processing-in-call-of-duty-advanced-warfare/
- [S] The tap groups, as LearnOpenGL transcribes them: four outer boxes at 0.125 and an inner box at 0.5. https://learnopengl.com/Guest-Articles/2022/Phys.-Based-Bloom
- [S] A study of Red Dead Redemption 2 finds the same shape (unthresholded, 7 mips, 13-tap down, tent up). https://imgeself.github.io/posts/2020-06-19-graphics-study-rdr2/
- [A] The sum grows with the level count, so dividing by N is our choice. It keeps an impulse's energy whatever the mip count.

## 4. Spencer et al. 1995: the glare PSF

- [V] Here θ is in degrees and λ in nm. Each part has unit volume over the hemisphere, `2π ∫ P(θ) sin θ dθ = 1`. https://papers.cumincad.org/data/works/att/0b96.content.pdf (text layer, cross-checked against the hdrvdp code, which is GPL: read, not copied)
  - `f0 = 2.61e6 exp(−(θ / 0.02)²)`, the central peak, "could be replaced by a delta function". hdrvdp's 0.002 is a typo: [calc] it integrates to 0.01.
  - `f1 = 20.91 / (θ + 0.02)³` (the corona, inside about 1°) and `f2 = 72.37 / (θ + 0.02)²` (the veil).
  - `f3 = 436.9 (568 / λ) exp(−19.75 (θ − 3λ / 568)²)`: the lenticular halo, a ring near 3° that grows with wavelength, so it is red outside and blue inside.
- [V] The weights of f0 to f3 sum to 1:
  - photopic (0.384, 0.478, 0.138, 0);
  - mesopic (0.368, 0.478, 0.138, 0.016);
  - scotopic (0.282, 0.478, 0.207, 0.033).
- [V] The needles are random antialiased radial lines of random intensity, renormalised so every neighbourhood averages 1, then multiplied onto the smooth filter. The corona and the halo get separate sets. Spencer applies the filter only to the excess over the display's maximum.
- [V] Ritschel et al. 2009 call the corona "the sharp needles" and the halo the coloured ring. https://ihrke.github.io/papers/Ritschel2009glare.pdf

## 5. CIE 191:2010, the mesopic model

- [V] MES2 iterates `L_mes,n = (m L_p + (1 − m) L_s V′(555)) / (m + (1 − m) V′(555))` and `m_n = 0.7670 + 0.3334 log10(L_mes,n)`, clamped to [0, 1]. L_p and L_s are the photopic and scotopic luminances of the adaptation field, and V′(555) = 0.402. Vision is scotopic below 0.005 cd/m² and photopic above 5. https://www.bipm.org/documents/20126/41749107/Principles+governing+photometry/8365350c-bf72-3cf2-bf03-324bf5c01b62
- [calc] With `L_mes = L` the line is 0.0004 at 0.005 and 1.0000 at 5, so the bounds are where the line meets 0 and 1.
- [S] Other bounds in use: Spencer 0.01 to 3, Larson 0.0056 to 5.6.
- [S] MES2 can have no solution or several (an Optics Express 2017 paper proposes new constants).

## What changed in the engine

- [A] **Tint:** Rec.709's (1.039, 0.962, 1.261) for Durand and Dorsey's chromaticity, not the NTSC triple, so the tint's luminance is exactly 1 and the luminance-kept mix needs no rescale. `OutputColor.NightTint` holds it.
- [A] **Night colour:** `lerp(c, tint · Y, (1 − m) · strength)`, after Krawczyk's form with CIE 191's `m` in place of σ. It keeps luminance per pixel. No Purkinje brightening, because Kirk's and Patry's matrices are not published; deriving them is a later option.
- [A] **Mesopic weight:** the single line on `max(L_adapt, L_pixel)` with no MES2 iteration. The iteration needs the field's scotopic luminance, which the meter does not have, and moves the knee by less than the uncertainty in the adaptation field.
- [A] **Bloom:** as Jimenez says, with each level divided by N inside the chain, so an FP16 level never exceeds the brightest input, and N = clamp(⌊log2(height / 16)⌋, 1, 8): 6 at 1080p and 1440p, 7 at 2160p.
- [A] **Glare PSF:** Spencer's f1 and f2 with photopic weights plus the mesopic f3 weight (0.016), so a dawn sun shows a faint ring. f0 is left out because the sun's own splat is the core. The needles carry 60% of f1 and f2; the halo has none, where Spencer gives it its own set, because at 0.016 its needles would not show. The window is `(1 − (θ / R)²)²`, and the sum is renormalised to 1. `GlareGenerator` makes it from a Recipe.
