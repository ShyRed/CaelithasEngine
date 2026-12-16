# Plausible populations research (CaelithasEngine)

Legend: [V] checked against the linked page or search summary this session. [M] from memory or a secondary source, verify before relying on it. "inferred" = our reading, not published by the owner.

Follows [human-variation-and-content.md](human-variation-and-content.md) and [procedural-humans.md](procedural-humans.md). Question: how should the human **Generator** sample about 230 sliders from a **Seed** so townsfolk look plausible, varied, regional and related, under [ADR 0006](../adr/0006-pure-deterministic-generators.md), with the game owning the distributions? Draft decision context: [ADR 0026](../adr/0026-human-generator.md).

## 1. Anthropometric data and licences
**Findings**
- **ANSUR II** (US Army, 2012): 4,082 men and 1,986 women, 93 measurements plus demographics, raw CSVs released in 2017. The 3D scans are not public [M]: https://www.army.mil/article/188601/for_good_measure_natick_releases_raw_data_from_army_wide_anthropometric_survey . The technical report is marked "approved for public release; distribution is unlimited" [V, search summary]: https://apps.dtic.mil/sti/tr/pdf/ADA611869.pdf . The Army article and the Penn State download page state no licence or terms [V]: https://www.openlab.psu.edu/ansur2/ . Re-hosts label it differently (Kaggle CC0, TU Graz CC BY 4.0) and those labels are not an Army licence [V, search summary]. Penn State warns the sample is not the US civilian population [V].
- ANSUR II stats: men stature about 1.76 m (SD 0.08), mass 85.8 kg (SD 14.6); women 1.63 m (SD 0.064), 68.0 kg (SD 11.1) [V, secondary]: https://www.researchgate.net/publication/317634404_Anthropometry_model_generation_based_on_ANSUR_II_database . Among men, arm and leg length correlate about 0.75, arm length and chest circumference about 0.47, and mass is the most connected variable (mean correlation 0.56 with the rest) [V, one blog analysis]: https://allendowney.substack.com/p/how-correlated-are-you . Sitting height differs by sex by about 5 cm [V, secondary]: https://pmc.ncbi.nlm.nih.gov/articles/PMC10951375/ . Compute exact matrices from the CSVs.
- **CAESAR** (3D scans, civilians): licensed from SAE through UMTRI; scalar data is free for research only, commercial versions are priced on request; a third-party "derivative" vendor sells data [V, search summary]: https://biosciweb.umtri.umich.edu/CAESAR/ . Not usable.
- **NHANES** public-use files are downloadable, with a Data User Agreement link; restricted files go through NCHS [V]: https://wwwn.cdc.gov/nchs/nhanes/Default.aspx . CDC says most CDC material is public domain if you credit CDC, state no endorsement, and do not alter the content [V]: https://www.cdc.gov/other/agencymaterials.html .- **CDC 2000 growth charts**: LMS parameters by age and sex for stature, weight, BMI (2 to 20 y) and length, weight, head circumference (0 to 36 months), CSV, unchanged since 2000 [V]: https://www.cdc.gov/growthcharts/cdc-data-files.htm . The page itself has no terms; CDC's general policy above applies [inferred].
- **WHO child growth standards**: WHO material is CC BY-NC-SA 3.0 IGO and "permission is required for commercial uses" [V]: https://www.who.int/about/policies/publishing/copyright . The standards page states no separate terms for the LMS tables [V]: https://www.who.int/tools/child-growth-standards/standards . Whether the tables count as covered is unresolved in other projects [V, search summary].
- No CC0 or public-domain dataset of face measurements for slider-like parameters was found. ANSUR II has head and face breadths and lengths only.

**Recommendation**: raw files never ship. Derived statistics (means, SDs, correlations as numbers) are facts and are the only thing worth shipping. Verdicts in the final section. Computing statistics is a build-time tool, not engine code; record each as **Provenance**.

## 2. Sampling under ADR 0006
**Findings**
- Allowed operations: `+ - * /`, comparisons, `floor ceil abs min max clamp sqrt`. IEEE 754 requires `sqrt` and basic operations to be correctly rounded, which is why they are safe [M]. Fused multiply-add must be avoided, and summation order must be fixed.
- Multivariate Gaussian: `x = mean + L z` with `L` the Cholesky factor of the covariance. Needs only `* + /` and `sqrt` [M, standard]. Better: ship `L` (or PCA components and their standard deviations) in the profile, so no factorisation runs at load and no `sqrt` is needed.
- Normal `z` without `log`/`cos` (Box-Muller): (a) Irwin-Hall, the sum of N uniforms minus N/2, scaled by `sqrt(12/N)`; N=12 gives unit variance with tails cut at 6 sigma and only `+` [M]. (b) A quantile table with piecewise-linear interpolation (for example 33 knots from -4 to 4): exact, and the table is data [inferred]. (c) A rational inverse-CDF such as Acklam's (relative error under 1.15e-9) has a central region that is a pure rational function, but its tails use `log` and `sqrt` [V for accuracy, M for tails]: https://tug.org/pipermail/pstricks/2010/008329.html . Use only its central part, or avoid it. (d) A ziggurat (Marsaglia and Tsang) needs `exp` only to build tables, which could ship as constants [M].
- Uniform from a SplitMix64 value: take the top 53 bits times 2^-53; exact in double precision [M].
- PCA bases are the standard approach in statistical models: a Gaussian prior on PCA coefficients measures face plausibility (Blanz and Vetter, 1999, about 200 scans) [V, search summary]: https://cseweb.ucsd.edu/~ravir/6998/papers/p187-blanz.pdf . Caveats: random coefficient vectors give smooth, unrealistic faces, and the mean face is itself improbable because real faces keep some distinctiveness (Patel and Smith, 2009) [V, search summary]: https://people.computing.clemson.edu/~ekp/courses/cpsc9500/assets/3dmmrevisited2009.pdf . In high dimensions most Gaussian mass sits at a radius near sqrt(dim) [M], so clamp radius, not the centre.
- Truncation: clamp each slider to its range is cheap but piles mass on the edges. Redrawing only the offending coordinate (bounded tries) keeps shape; redrawing whole vectors over many dimensions rejects almost everything [inferred].
- MPFB's random human takes a neutral value and maximum deviation per attribute, a global distribution (flat, bell, pyramid, peak), optional symmetry and a seed [V]: https://static.makehumancommunity.org/mpfb/releases/release_2017.html . It ignores correlations, which is the weakness named in the question [inferred].
- Regions: pick a mixture component by keyed hash, then sample within it [M]. Marginals: a Gaussian copula, with each marginal stored as quantile knots at fixed `z` values, so no normal CDF is needed [inferred]. Dwarf Fortress stores seven-value ranges per appearance modifier in data, each interval equally likely [V]: https://dwarffortresswiki.org/index.php/v0.31:Dwarf/raw . That is the same idea at coarse resolution.

**Recommendation**: correlated `z` from Irwin-Hall (N=12 or 16) or a quantile table, then `L z`, then per-slider quantile knots; reject per latent coordinate, and cap the radius at sqrt(dim) plus a margin. All exact-arithmetic.

## 3. Face plausibility
**Findings**
- Public face work targets fitting a photo, not random draws: Face-to-Parameter predicts 264 (male) or 310 (female) game parameters, continuous and discrete, from face embeddings [V, search summary]: https://arxiv.org/abs/2008.07132 . It shows parameter sets of our size are tractable but gives no sampler [inferred].
- No source was found for correlations among the 140 MakeHuman face sliders. They must be authored or derived from our own bakes (for example PCA of the baked face meshes at random slider draws, then measuring which sliders move the same vertices) [inferred].
- Practical structure [inferred]: 8 to 12 latent face factors (width, jaw, eye set, nose, lips, brow, ...) with a loading matrix to the 140 sliders, plus small per-slider noise. Reject extremes on the latent factors only: 2.5 sigma on each of 230 sliders would accept about 6% of draws.
- Symmetry: left/right slider pairs share one sampled value plus a small asymmetry term (about 0.1 sigma) from a separate keyed Seed. MakeHuman's own random tab offers a symmetry slider from fully asymmetrical to symmetrical [V, search summary]: https://howtomakehuman.blogspot.com/2021/07/the-makehuman-modelling-random-subtab.html . Slight asymmetry reads natural, strong asymmetry reads wrong [M].

**Recommendation**: factor model plus per-slider noise, paired sliders with a small asymmetry term, a radius cap, and the game owning the caps.

## 4. Families and populations
**Findings**
- Crusader Kings 3 (Paradox, Dev Diary 34): DNA of many genes, over ten times CK2's count; features inherit separately (nose tip from one parent, ridge from the other); recessive genes pass from grandparents; mixed parents give blends; skin colour sits on a palette coordinate between the parents [V, secondary via forum quotes and press]: https://forum.paradoxplaza.com/forum/developer-diary/ck3-dev-diary-34-its-all-about-appearances.1406933/ .- The Sims 4: features blend the parents plus noise, skin near the midpoint, hair and eye colour from one parent, no recessive carry-over [V, fan wiki, disputed]: https://sims.fandom.com/wiki/Genetics .
- Mount and Blade II: Bannerlord stores a face as a hex key plus `age`, `weight` and `build` floats, so age and build change while the key stays [V, modding pages]: https://yigu-studio.gitbook.io/bannerlord-modding-cn/_xmldocs/npccharacters/npccharacter/face/bodyproperties . Inferred: the same split as our identity sliders against the Age slider.
- Dwarf Fortress offers per-modifier genetic models DOMINANT_MORE, DOMINANT_LESS and MIX [V]: https://dwarffortresswiki.org/index.php/v0.31:Dwarf/raw .
- Quantitative genetics: a child is the mid-parent value plus segregation noise of half the population variance, so population variance stays constant; parent-offspring regression is about 0.5 per parent for polygenic traits [M, Fisher's infinitesimal model]. Sibling correlation about 0.5.
- Ageing: keep identity coordinates age-free (a latent vector) and let Age alter the macro and `head-age` sliders; hold limb and face factors fixed [inferred]. The MakeHuman Age macro blends corners at about 1, 11, 25 and 90 years [V, secondary, see the earlier note].
- Clones: visible identity rests on few factors (skin, hair, face width), so look-alikes occur in a crowd despite 230 dimensions [inferred].

**Recommendation**: whiten the identity vector `z`; child `z = (zA + zB)/2 + sqrt(1/2) e`, with `e` from the child's Seed, per factor group; a hash-chosen "take from one parent" switch for chosen groups gives CK3-style feature splits. Ancestry weights blend linearly (mid-parent) and renormalise.

## Recommendation for CaelithasEngine
**Sampling method.** One `HumanSampler` inside the human Generator: `Seed -> z (Irwin-Hall N=12 or a quantile table) -> L z -> marginal quantile knots -> slider vector`. A latent coordinate past its sigma cap is redrawn alone from a keyed child Seed (max 8, then clamped), so variance is kept; sliders clamp to range last. Only `+ - * /`, `min max clamp sqrt`. Summation order fixed, no FMA. Use SplitMix64 top 53 bits for uniforms.

**Population profile (new term, add to GLOSSARY once accepted).** A game-owned data **Asset** with a schema version, source-generated JSON. It is sampler input, not part of a character: an NPC that persists stores its sampled slider vector in its own **Recipe**, so editing a profile or an ancestor never changes saved villagers. Per sex and age band holds: macro marginals as quantile knots (for example `z` at -3, -2, -1, 0, 1, 2, 3); a correlation structure as Cholesky `L` or latent factors with loadings; ancestry and race components with weights and within-component jitter; face factors, noise and asymmetry sigma; slider ranges; radius cap and retry limit; inheritance switches per slider group (blend, take-one-parent, mid-parent plus noise). A village profile is a mixture of regional profiles with weights. 

**Datasets that may seed defaults** (verdicts below): a neutral default profile with body correlations computed from ANSUR II and CDC charts; absolute means are game choices. Face loadings come from our own bakes. Fantasy races and regions are game data.

**Family and inheritance model.** `Family` has two parent Seeds; child Seed = `Hash(parentA, parentB, "child", index)`. Identity `z` inherited as above, then stored with the child, so its Recipe is self-contained; Age is separate and set by the game's clock, so ageing needs no resample. The adult-age rule of ADR 0027 applies after sampling, whatever the profile says.

**Variety.** For a village, stratify the two or three most visible factors by index and reject anyone too close (Mahalanobis in those factors) to an earlier index. Deterministic, as index order is fixed.

**Tests.** Over `--seeds 0..999 --stats`: per-slider mean and SD within about 3 standard errors of the profile (for 1,000 draws the standard error of a correlation is about 0.03); sample correlations of named pairs (stature with leg length, weight with waist) within tolerance; no value out of range; share of rejected draws below a bound; no pair of faces closer than the threshold in a 200-person village; child mean near mid-parent, child variance near parent variance, sibling correlation near 0.5 on heritable groups. One golden test hashing the first 64 Recipes of the default profile pins the sampler and its version.

**Open questions to spike**
- Map each MakeHuman slider to centimetres by measuring baked meshes, so ANSUR II statistics apply to sliders at all. Sliders are not linear in length [inferred].
- Irwin-Hall N=12 against a 33-knot quantile table: tail shape and speed.
- Derive face factors by PCA of baked meshes and compare against visual review of 1,000 seeds.
- Gaussian copula against a plain Gaussian on sliders: is the marginal-shaping worth it?
- Whether ageing with a fixed identity `z` looks right at 1, 11, 25 and 90 years.
- Read the NHANES Data User Agreement and the Penn State terms page; ask NSRDEC in writing about ANSUR II; ask WHO if LMS tables are wanted.

## Licence verdicts (not legal advice)
| Dataset | Verdict for derived statistics in an MIT repository |
| --- | --- |
| ANSUR II | Conditional yes: raw CSVs not shipped; no formal licence found; release is public with unlimited distribution; facts are not copyrightable and works of US federal employees are public domain [M, 17 USC 105, Feist]. Get written confirmation. |
| CAESAR | No: commercial licence required. |
| NHANES public-use | Probably yes: CDC public domain policy with credit and no-endorsement notice; read the Data User Agreement first. |
| CDC 2000 growth charts | Yes with CDC credit and disclaimer; no terms on the data page. |
| WHO growth standards | No (CC BY-NC-SA 3.0 IGO, commercial use needs permission); use CDC charts instead. |
| ANSUR II re-hosts (Kaggle, TU Graz) | Not authoritative; cite the Army source. |

## Sources
- https://www.army.mil/article/188601/for_good_measure_natick_releases_raw_data_from_army_wide_anthropometric_survey
- https://www.openlab.psu.edu/ansur2/
- https://apps.dtic.mil/sti/tr/pdf/ADA611869.pdf
- https://allendowney.substack.com/p/how-correlated-are-you
- https://pmc.ncbi.nlm.nih.gov/articles/PMC10951375/
- https://biosciweb.umtri.umich.edu/CAESAR/
- https://wwwn.cdc.gov/nchs/nhanes/Default.aspx
- https://www.cdc.gov/other/agencymaterials.html
- https://www.cdc.gov/growthcharts/cdc-data-files.htm
- https://www.who.int/about/policies/publishing/copyright
- https://www.who.int/tools/child-growth-standards/standards
- https://cseweb.ucsd.edu/~ravir/6998/papers/p187-blanz.pdf
- https://people.computing.clemson.edu/~ekp/courses/cpsc9500/assets/3dmmrevisited2009.pdf
- https://arxiv.org/abs/2008.07132
- https://static.makehumancommunity.org/mpfb/releases/release_2017.html
- https://forum.paradoxplaza.com/forum/developer-diary/ck3-dev-diary-34-its-all-about-appearances.1406933/
- https://sims.fandom.com/wiki/Genetics
- https://yigu-studio.gitbook.io/bannerlord-modding-cn/_xmldocs/npccharacters/npccharacter/face/bodyproperties
- https://dwarffortresswiki.org/index.php/v0.31:Dwarf/raw
