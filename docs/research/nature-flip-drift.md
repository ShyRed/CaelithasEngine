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

Each variant patched the scratch branch, then `--check` regenerated all 27 previews (13 s without drift, up to 43 s when FLIP runs on every sheet). The table shows the pictures the variant moved: mean FLIP, 99th percentile and maximum, each as a range over those pictures.

| Variant | Models | Pictures | Mean | p99 | Max |
| --- | --- | --- | --- | --- | --- |
| Every vertex moved by 1e-6 of the bounding radius | Float maths in a mesh, about ten times worse than real | 13 mesh sheets and turntables | 0.00000–0.00009 | 0.0000–0.0017 | ≤ 0.19 |
| Every vertex moved by 0.4 of the rasteriser's quantum (1e-4 of the radius) | A geometry change too small to see | 13 | 0.0005–0.0034 | 0.014–0.047 | ≤ 0.35 |
| One pixel in 64 a step greener | 8-bit rounding flips in maps, about 300 times more often than float maths would cause | 24 image sheets | 0.0013–0.0022 | 0.011–0.014 | ≤ 0.032 |
| Leaves 1% darker | A look change below a just-noticeable difference (well under 1 L\*) | 3 leaf sheets | 0.0003–0.0017 | 0.013–0.028 | ≤ 0.040 |
| Leaves 4% darker | A small look change a reviewer can see | 3 leaf sheets | 0.0008–0.0045 | 0.038–0.066 | ≤ 0.072 |
| Preview's leaf paint 3 steps greener | A tint change on trees and bushes | 4 flora sheets | 0.0046–0.0125 | 0.073–0.110 | ≤ 0.146 |

## The bound

**A picture passes while its FLIP mean is at most 0.003 and its 99th percentile at most 0.02.**

- [calc] Float maths in a mesh stays ten times under the percentile and thirty times under the mean. The pessimistic rounding flips pass, with a margin of 1.4 on the mean and 1.5 on the percentile.
- [calc] Every leaf sheet 4% darker fails, the needle sheet included (p99 0.038), and every tinted flora sheet fails. A 1% darkening fails on the broadleaf and birch sheets (p99 0.026 and 0.028), so the check catches it even below a just-noticeable difference.
- [calc] The 0.4-quantum geometry move fails 12 of 13 pictures. That is conservative: a change that large is a Generator change, not float drift, and wants its Look Revision.
- [A] Two statistics, because a sheet is mostly background. The mean is diluted by area: the needle sheet moved only 0.0008 while its leaves darkened 4%. The 99th percentile catches any change over at least 1% of the pixels.
- [A] **Known limit:** a change confined to under 1% of a picture's pixels, such as a detail of a few texels, can pass both. Its content hash still moves, and the rule stays a Look Revision bump for any intended change; the bound only decides what CI fails.
- [A] GLB files carry no bound: their bytes must match, so a mesh change shows there even when its pictures pass.

## The "Done when" run

- [V] The leaf atlas's front colour 4% darker with no Look Revision bump: `--check` failed the broadleaf and birch leaf sheets past the bound (exit 1).
- [V] Then the Leaf Generator's Look Revision 0 → 1: `--check` named all three leaf sheets ("Look Revision 1, the lock has 0"). `--update` rewrote those three files and their lock entries, and `--check` passed.
- [V] Nothing else moved: `git status` showed the two source files, the three leaf PNGs and `preview.lock.json`, and the CI test set passed apart from the encoder test's placeholder hashes, which the pull request pins.

## Sources

- Andersson, Nilsson, Akenine-Möller, Oskarsson, Åström and Fairchild, "FLIP: A Difference Evaluator for Alternating Images", Proc. ACM Comput. Graph. Interact. Tech. 3(2), 2020, doi:10.1145/3406183.
- NVIDIA, FLIP reference implementation, https://github.com/NVlabs/flip (BSD-3-Clause; constants and the separable filter layout in `src/cpp/FLIP.h`).
- Calibration: GitHub Actions run 50134390504 on the scratch branch `scratch/n3b-flip-calibration` (deleted after merge), with its patch script.
