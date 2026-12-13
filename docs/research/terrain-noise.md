# Terrain noise (M2 slice 14)

Primary-source note for the height function of the cube-sphere terrain: which 3D noise, which hash, which licences. Legend: [V] verified at the source this session, [S] secondary source, [M] memory/unverified, [calc] computed here. Formulas are restated, no code is copied. The patent reading is a plain-language summary, not legal advice.

## 1. OpenSimplex2

Sources: [repo](https://github.com/KdotJPG/OpenSimplex2), [LICENSE](https://github.com/KdotJPG/OpenSimplex2/blob/master/LICENSE), [OpenSimplex2.java](https://github.com/KdotJPG/OpenSimplex2/blob/master/java/OpenSimplex2.java), [OpenSimplex2S.java](https://github.com/KdotJPG/OpenSimplex2/blob/master/java/OpenSimplex2S.java).

| Item | Value | Tag |
| --- | --- | --- |
| Licence | CC0 1.0 Universal (public-domain dedication with a fallback licence). Most files are CC0; some directories (pull requests, legacy OpenSimplex with third-party tables) are Unlicense | [V] |
| Variants | 2F ("OpenSimplex2.java", fast, looks like Simplex, speed near common Simplex) and 2S (smoother, larger vertex ranges, better 3D/4D uniformity, suggested for ridged noise) | [V] |
| Dimensions | 2D, 3D, 4D | [V] |
| 3D lattice | 2F: rotated body-centred cubic (two offset rotated cubic grids), nearest 2 points per grid. 2S: same idea, nearest 4 points per grid | [V] |
| 3D entry points | `noise3_ImproveXY` (Z is the odd axis; for animation or Z-up), `noise3_ImproveXZ` (Y is the odd axis; for Y-up terrain), `noise3_Fallback` (plain rotation, more diagonal bias) | [V] |
| Gradients 3D | Table of 256 slots (2^8). 2F tiles 48 base vectors | [V] |
| Kernel | Falloff `a = R^2 - |d|^2`, contribution `a^4 * dot(grad, d)`. 2F: R^2 = 0.6 (3D); 2S: R^2 = 3/4 (3D) | [V] |
| Normaliser | One constant per dimension divides the gradients (3D: about 0.0797 for 2F, about 0.278 for 2S) | [V] |
| Output range | Not stated in source or comments | [V] |
| Analytic derivatives | None: every function returns one float | [V] |
| Hashing | No permutation table. Lattice coordinates times 64-bit primes, XOR seed, times a 64-bit constant, xorshift, mask to a gradient index | [V] |
| Value type | Java reference returns `float` | [V] |

Consequence: the hash needs 64-bit integer multiplies. A GPU twin needs 64-bit integers or a rewrite, and a rewrite changes the output.

## 2. Gradient noise with derivatives (Quilez)

Sources: [gradientnoise](https://iquilezles.org/articles/gradientnoise/), [morenoise](https://iquilezles.org/articles/morenoise/).

| Item | Value | Tag |
| --- | --- | --- |
| Fade | Quintic `u = f^3 (6 f^2 - 15 f + 10)`, derivative `du = 30 f^2 (f - 1)^2` | [V] |
| Assembly | Value and gradient come from the same corner values. Derivative = trilinear blend of the corner gradients plus a `du`-scaled term built from corner-projection differences and permuted `u` components | [V] |
| Cost claim | Extra work is "only a few more computations"; faster than finite differences (central differences need extra samples) | [V] |
| fBm use | Accumulate each octave's derivative into a slope `d`; divide each octave's amplitude by `1 + dot(d, d)`. Steep areas lose fine detail, flat areas keep it: an erosion-like look | [V] |
| Analytic normals | Normal comes from the summed derivative with no extra samples; the article says central differences are about 5x slower | [V] |
| Article range | The articles state no output range for gradient noise | [V] |
| Article licence | The two articles state no licence for text or code | [V] |
| Code licence | His 2D gradient-derivative shader header reads MIT, 2017; the 3D shader page returned 403, so its header is unread | [S] |

The articles' code is not used here. Slice 14 restates the maths and writes its own code. If a Quilez shader is ever ported line by line, read its header first.

## 3. Simplex noise patent

Source: [US 6,867,776 B2 on Google Patents](https://patents.google.com/patent/US6867776B2/en), titled "Standard for perlin noise".

| Item | Value | Tag |
| --- | --- | --- |
| Priority | 10 Jan 2001 (provisional 60/260,751) | [V] |
| Filed | 8 Jan 2002 (application 10/042,647) | [V] |
| Published | 26 Sep 2002 (US20020135590A1) | [V] |
| Granted | 15 Mar 2005 | [V] |
| Status | "Expired - Lifetime". Google states its status is an assumption, not a legal conclusion | [V] |
| Anticipated expiry | 8 Jan 2022 (20 years from filing) | [V] |
| Expired in Dec 2026 | Yes, by about 4.9 years | [calc] |
| Claim 1 | Method producing textured images from an integer lattice point (i, j, k): bit manipulation gives a 6-bit value, which selects a gradient. Three coordinates; no 2D; no simplex grid | [V] |
| Claims 2-4 | Add a simplicial grid: skew the point, find the cube, evaluate four vertices | [V] |
| Claims 5-6 | n-dimensional hypercube split into n! simplices, n >= 3; cost of order n^2 | [V] |
| Common reading | The claims target 3D and higher; 2D simplex was left free | [M] |

The patent is expired, so neither Perlin-style nor simplex noise is encumbered by it. OpenSimplex was built to avoid it, and no longer needs to.

## 4. Counter-based hashing

Sources: [Jarzynski and Olano, JCGT 9(3), 2020](https://jcgt.org/published/0009/03/02/paper.pdf), [Reed's summary](https://www.reedbeta.com/blog/hash-functions-for-gpu-rendering/), [PCG3D repo](https://github.com/markjarzynski/PCG3D), [Salmon et al., SC11](https://dl.acm.org/doi/10.1145/2063384.2063405), [Random123 licence](https://github.com/DEShawResearch/random123/blob/main/LICENSE).

| Item | Value | Tag |
| --- | --- | --- |
| Method | Paper tests many hashes for quality (TestU01) and GPU speed, then keeps the Pareto frontier | [S] |
| Recommendation | `pcg3d` and `pcg4d` as defaults for multi-dimensional input and output; `xxhash32` for 3 inputs to 1 output | [S] |
| Not recommended | `lcg`, `xorshift128` | [S] |
| Wang hash | Tested, not on the frontier | [S] |
| pcg3d steps | On `uint3`: `v = v * 1664525 + 1013904223`; three cross-mixing adds (`x += y*z`, `y += z*x`, `z += x*y`); `v ^= v >> 16`; the three adds again | [V] |
| pcg3d ops | uint32 multiply, add, shift, xor only | [V] |
| pcg3d licence | MIT, copyright 2020 Jarzynski and Olano. The paper itself is CC BY-ND | [V] / [S] |
| Counter-based RNG | A keyed transform of a counter: no sequential state, any value reachable by index. Philox (wide multiplies) suits GPUs; Threefry suits CPUs. All pass BigCrush | [S] |
| Random123 licence | BSD-style, three clause | [V] |

Why a hash of (seed, lattice coordinate) beats a permutation table here [calc]:

- It is a pure function of the Recipe seed and the integer cell. ADR 0006 asks for exactly that.
- It needs no table to build, store or upload, and no per-seed state to carry.
- uint32 wrapping arithmetic gives identical bits in C# and in HLSL/GLSL/WGSL, so a CPU/GPU twin picks the same gradient for every cell.
- Negative and huge cell indices work without wrap-around bias from a 256-entry table (period 256 repeats the terrain).
- Fold the seed in as an extra input word, or pre-mix it, so one function serves all seeds.

## 5. Improved Perlin noise

Sources: [Perlin 2002](https://mrl.cs.nyu.edu/~perlin/paper445.pdf) (PDF was not machine-readable here, so facts rest on [secondary summaries](https://dl.acm.org/doi/abs/10.1145/566570.566636)), plus the sampling below.

| Item | Value | Tag |
| --- | --- | --- |
| Fade | `6t^5 - 15t^4 + 10t^3`; first and second derivatives are 0 at t = 0 and 1. The old `3t^2 - 2t^3` had a second-derivative jump at cell edges | [S] |
| Gradients | 12 vectors from the cube centre to the edge midpoints: all `(+-1, +-1, 0)` and the two axis permutations. Each has length sqrt(2). Avoids axis and long-diagonal clumping | [S] |
| Gradient pick | Permutation result mod 12 in the original; a hash can pick the index instead | [S] |
| Value range | Stated nowhere in the sources read | [V] |
| Value bound, 12 edge gradients | Grid search over the cell, best gradient per corner: maximum about 1.036 at roughly (0.5, 0.48, 0.35). So |noise| <= 1.04 in practice, not exactly 1 | [calc] |
| Derivative bound | Random gradient assignments reached |grad| of 2.67 in 20,000 samples. That is a floor, not a bound; no proven bound found | [calc] |

A sampled maximum is a lower bound on the true maximum, so treat 1.04 as a minimum safe scale. Slice 14 should scale the output by a constant at or above it (for example divide by 1.05) so heights stay inside a known amplitude. A test can confirm it by sampling.

## 6. Comparison for a cube-sphere planet

Heights are a pure function of a 3D unit direction (times a radius), in `double` on the CPU, matched later by a GPU twin.

| Criterion | 3D gradient noise with derivatives (Perlin-style, quintic) | OpenSimplex2 (2F or 2S) |
| --- | --- | --- |
| Cost per sample | 8 corners, 8 hashes, trilinear blend. Derivatives add a few ops [V] | 2F: 4 lattice points per lattice, two lattices [V]; 2S roughly double that [V]. Cost vs Perlin: [M] |
| Derivatives | Analytic, cheap, well documented [V] | None; would need finite differences (extra samples) or a hand derivation of the `a^4` kernel [V] / [calc] |
| Axis artefacts | Cubic lattice: some axis alignment; the 12 edge gradients reduce it [S]. On a sphere the cube axes cross every face, so artefacts appear at fixed world axes | Rotated BCC lattice lowers grid bias; ImproveXZ aims one diagonal at the vertical axis, which is a terrain-plane tweak, not a sphere fix [V] |
| Licence | Perlin's patent expired [V]; own code, no licence issue | CC0 [V] |
| GPU matching | uint32 hash (pcg3d), float or double maths; direct port [V] / [calc] | 64-bit integer hash; 32-bit rewrite changes output [V] / [calc] |
| Double precision | Easy: the maths is plain floating point [calc] | Reference is `float`; a `double` port needs its own golden tests [V] / [calc] |

## What slice 14 takes

- **Noise:** 3D gradient noise, 12 edge gradients, quintic fade, analytic derivatives. Reason: cheap derivatives feed analytic normals and the erosion-like fBm, and it ports to a GPU twin exactly. [V] [S]
- **Hash:** `pcg3d` on `uint3` cell coordinates, with the seed mixed into the input. uint32 only; no table. [V] [S]
- **Range:** scale the output by a constant at or above 1.04 so fBm amplitude is bounded. Confirm with a sampling test. [calc]
- **Why not OpenSimplex2:** no derivatives, a 64-bit hash, a float-only reference. CC0 is not the problem. Keep it as a fallback if cubic-lattice artefacts show on the planet. [V] [calc]
- **Patent:** no constraint. US 6,867,776 expired on 8 Jan 2022 (per Google Patents). [V]
- **Licence hygiene:** pcg3d is MIT, so keep its notice if code is derived from it; the formulas here are restated. Quilez's article code has no stated licence, so write original code. [V] [S]
- **Open items:** read Perlin's 2002 text directly; read the JCGT PDF's quality tables; find a proven bound on the derivative magnitude. [M]
