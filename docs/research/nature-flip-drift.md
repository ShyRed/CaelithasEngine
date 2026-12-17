# FLIP drift bounds for Preview pictures

Date: 2026-12-17. N3b of the [nature foundation](../plans/nature-foundation-sessions-content.md#n3b-test-migration-and-flip-drift-checks), under [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md). Decides the Drift Bound that `preview --check` holds pictures of Visual Output to ([generator-contract.md](../design/generator-contract.md#preview-tool)). Tags: [V] read or measured this session, [calc] arithmetic on those numbers, [A] analysis.

## FLIP

- [V] LDR-FLIP (Andersson et al. 2020) scores how different two pictures look to someone flipping between them, per pixel from 0 to 1. A colour pipeline filters both by the eye's contrast sensitivity in YCxCz, clamps them to linear sRGB, and takes the HyAB distance in Hunt-adjusted L\*a\*b\*, redistributed so the green–blue distance is 1. A feature pipeline compares edge and point detector strengths on luminance. The error is the colour term raised to one minus the feature term. NVIDIA's reference implementation is BSD-3-Clause.
- [V] Its default viewing condition is a 0.7 m wide 3840-pixel monitor seen from 0.7 m, about 67 pixels per degree, which gives the filters radii of 10 and 9 pixels. Our sheets are reviewed at about that density, so the default stands.
- [V] `Flip` in CaelithasEngine.Testing is written from the paper and the reference's constants, with every filter separable as in the reference's C++ version. A separate non-separable NumPy and SciPy implementation of the paper's pipeline gave the means and maxima of three pairs: identical, black against white (0.9674, the closed form), and a square moved a pixel and made greener over a gradient (mean 0.0572, max 0.4715). `FlipTests` pins them to 2e-4, and the C# port met them on its first CI run.

## What drifts, and on which machines

- [V] The brief asked for FLIP on lavapipe sheets from Intel and AMD runners. Contact Sheets never touch a GPU: Preview draws them with its own CPU rasteriser, integer after one quantisation. So the numbers below come from CI runners' CPUs. Lavapipe screenshots are N3c's.
- [V] Six runners: four Linux on AMD EPYC (9V45 twice, 9V74, 7763), and two Windows, on an Intel Xeon Platinum 8573C and an AMD EPYC 7763. All 27 checked-in previews regenerated bit-identical to the lock on every one. Every variant below printed the same FLIP numbers, to the digits shown, on all six.
- [A] Today's Generators all still use the restricted arithmetic, so cross-machine drift is zero. The bound is for what ADR 0029 allows next: ordinary float maths in Visual Output, which differs between machines by a few units in the last place.

## Calibration

Each variant patched a scratch branch, then `--check` regenerated all 27 previews (13 s without drift, up to 43 s when FLIP runs on every sheet). The table shows the pictures each variant moved: the FLIP mean, 99th and 99.9th percentiles and maximum, each as a range over those pictures. The first pass ran on all six runners; the second, which added the 99.9th percentile and the squares, ran on an AMD EPYC 9V74 (Linux) and a 7763 (Windows), which agreed on every number but one, by a unit in the fourth decimal.

| Variant | Models | Pictures | Mean | p99 | p99.9 | Max |
| --- | --- | --- | --- | --- | --- | --- |
| Every vertex moved by 1e-6 of the bounding radius | Float maths in a mesh, about ten times worse than real | 13 mesh sheets and turntables | 0.00000–0.00009 | 0.0000–0.0017 | 0.0005–0.017 | ≤ 0.19 |
| Every vertex moved by 0.4 of the rasteriser's quantum (1e-4 of the radius) | A geometry change too small to see | 13 | 0.0005–0.0034 | 0.014–0.047 | 0.038–0.085 | ≤ 0.35 |
| One pixel in 64 a step greener | 8-bit rounding flips in maps, about 300 times more often than float maths would cause | 24 image sheets | 0.0013–0.0022 | 0.011–0.014 | 0.012–0.018 | ≤ 0.032 |
| Leaves 1% darker | A look change below a just-noticeable difference (well under 1 L\*) | 3 leaf sheets | 0.0003–0.0017 | 0.013–0.028 | 0.023–0.033 | ≤ 0.040 |
| Leaves 4% darker | A small look change a reviewer can see | 3 leaf sheets | 0.0008–0.0045 | 0.038–0.066 | 0.051–0.070 | ≤ 0.072 |
| Preview's leaf paint 3 steps greener | A tint change on trees and bushes | 4 flora sheets | 0.0046–0.0125 | 0.073–0.110 | 0.094–0.126 | ≤ 0.146 |
| One square in a sheet's first cell with its red inverted, 8, 16 or 32 pixels on a side | A local look change: a recoloured branch or patch | 24 sheets each | ≤ 0.0049 | mostly 0 | 8: 0–0.093; 16: 0.002–0.64; 32: 0.15–0.96 | ≤ 0.97 |

## The bound

**A picture passes while its FLIP mean is at most 0.003, its 99th percentile at most 0.02 and its 99.9th percentile at most 0.05.**

- [calc] Float maths in a mesh stays ten times under the 99th percentile, three times under the 99.9th and thirty times under the mean. The pessimistic rounding flips pass, with margins of 1.4 on the mean, 1.5 on the 99th and 2.9 on the 99.9th percentile.
- [calc] Every leaf sheet 4% darker fails, the needle sheet included (p99 0.038), and every tinted flora sheet fails. A 1% darkening fails on the broadleaf and birch sheets (p99 0.026 and 0.028), so the check catches it even below a just-noticeable difference.
- [calc] The 0.4-quantum geometry move fails 12 of 13 pictures. That is conservative: a change that large is a Generator change, not float drift, and wants its Look Revision.
- [A] Three statistics, because a sheet is mostly background. The mean is diluted by area: the needle sheet moved only 0.0008 while its leaves darkened 4%. The 99th percentile catches a change over at least 1% of the pixels, and the 99.9th one over at least 0.1%.
- [calc] The squares, at the bound's 99.9th percentile of 0.05 (the run printed its numbers under a trial cap of 0.25): a 32-pixel square fails on all 24 sheets, a 16-pixel one on 10 (the bark, leaf and most material sheets) and an 8-pixel one on 6. The 16-pixel square passes on the 4 × 4 flora and rock sheets, where its 256 pixels are 0.02%.
- [A] **Known limit:** a change on under about 0.1% of a picture's pixels can pass, such as a 16-pixel square on a 4 × 4 sheet. Its content hash still moves, and the rule stays a Look Revision bump for any intended change; the bound only decides what CI fails. A maximum would close the gap but trips on edge pixels: float-sized drift already reaches 0.19.
- [A] GLB files and pictures of all-Gameplay Generators (terrain) carry no bound: they must match exactly.

## The "Done when" run

- [V] The leaf atlas's front colour 4% darker with no Look Revision bump: `--check` failed all three leaf sheets past the bound (exit 1), and `--update` refused to rewrite them.
- [V] Then the Leaf Generator's Look Revision 0 → 1: `--check` named all three leaf sheets ("Look Revision 1, the lock has 0"). `--update` rewrote those three files and their lock entries, and `--check` passed.
- [V] Nothing else moved: `git status` showed the two source files, the three leaf PNGs and `preview.lock.json`. The CI test set passed: 1,647 tests, none failed.

## Sources

- Andersson, Nilsson, Akenine-Möller, Oskarsson, Åström and Fairchild, "FLIP: A Difference Evaluator for Alternating Images", Proc. ACM Comput. Graph. Interact. Tech. 3(2), 2020, doi:10.1145/3406183.
- NVIDIA, FLIP reference implementation, https://github.com/NVlabs/flip (BSD-3-Clause; constants and the separable filter layout in `src/cpp/FLIP.h`).
- Calibration: GitHub Actions runs 50134390504 and 50138700798 on the scratch branch `scratch/n3b-flip-calibration` (deleted after merge), with its patch script.
