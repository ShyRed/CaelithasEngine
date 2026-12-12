# Deterministic maths: fdlibm argument reduction and the .NET JIT (M2 research)

Extends [orbits-and-star-systems.md](orbits-and-star-systems.md) section 1, "Determinism without runtime trig". Written for `DetMath` (M2 slice 2), a fresh C# port of fdlibm's Sin, Cos, Exp, Log, Pow, Asin, Atan, Atan2, Sinh and Cosh that uses only `+ - * /` and `sqrt` in a fixed order. Legend: [V] checked at the source this session. [S] secondary. [M] from memory, verify before relying on it. [meas] measured here.

## 1. Argument reduction for sin and cos

Source: FDLIBM 5.3, https://netlib.org/fdlibm/ (`e_rem_pio2.c`, `k_rem_pio2.c`, `s_sin.c`, `k_sin.c`, `k_cos.c`) [V, fetched and ported]. FreeBSD's msun copy adds faster special cases for n = ±1..±4 (`ix <= 0x400f6a7a`, `ix <= 0x401c463b`) [V]: https://github.com/freebsd/freebsd-src/blob/main/lib/msun/src/e_rem_pio2.c . DetMath follows netlib, whose notice is Sun's alone.

**Cases, on the high word `ix` of |x| [V]**
- `ix <= 0x3fe921fb` (|x| ≤ ~π/4): no reduction, the kernel runs directly.
- `ix < 0x4002d97c` (|x| < 3π/4): n = ±1 with one subtraction of `pio2_1` (33 bits) and its tail. Near π/2 itself (`ix == 0x3ff921fb`) a second 33-bit piece is used.
- `ix <= 0x413921fb` (|x| ≲ 2^20·π/2 ≈ 1.65e6; the source comment says 2^19): the medium path, **Cody–Waite**.
- Larger finite |x|: **Payne–Hanek** via `__kernel_rem_pio2`. Infinity and NaN give NaN.

**Cody–Waite (medium path) [V]**
- `n = (int)(|x|·2/π + 0.5)`, then `r = |x| − n·pio2_1`, `w = n·pio2_1t`. The 33-bit pieces of π/2 make `n·pio2_k` exact for n < 2^20.
- Stage 1 is "good to 85 bits". If more than 16 bits cancelled (exponent of x minus exponent of the result), stage 2 subtracts the second piece: 118 bits. If more than 49 cancelled, stage 3: 151 bits, "will cover all possible cases". A table of the high words of n·π/2 (n ≤ 32) skips the check when no cancellation is possible.
- Output is a double-double (y0, y1) the kernels take as `x + y`. About 10 flops, no loop, no table beyond 32 ints [V structure].

**Payne–Hanek (huge path) [V]**
- |x| is scaled to 2^23..2^24 and split into three 24-bit pieces. It is multiplied by just the window of 2/π's bits that matters, from a table of 66 × 24-bit chunks (396 hex digits). When the leading bits cancel, more terms are taken and the product is recomputed (a data-dependent loop, but deterministic).
- Pieces of π/2 (8 × 24-bit doubles) turn the fraction back into radians. The result is good to the last bit at every exponent: Ng, "Argument reduction for huge arguments: good to the last bit" (SunPro, 1992) [M, not fetched]. The method is Payne and Hanek's (ACM SIGNUM Newsletter 18(1), 1983) [M].
- [meas] Measured in Bench (`DetMath.SinHuge`); see the slice 2 Result in [m2-slices.md](../plans/m2-slices.md).

**Decision.** Port both paths. The Payne–Hanek kernel is about 200 lines of integer and double arithmetic, with no allocation and four 20-element stack buffers that are cleared before use. Having it means Sin and Cos are exact over the whole double range, not only below 1.65e6 rad, and no caller has to know the limit. Angles still belong in integer time first ([orbits-and-star-systems.md](orbits-and-star-systems.md), "Time"): a huge angle is exact but meaningless.

## 2. What the .NET JIT may do to a double on x64

- **Excess precision.** ECMA-335 lets a CLI keep floating-point values at higher internal precision, narrowing only at stores and `conv.r8` [M, Partition I 12.1.3; the PDF did not extract this session]. RyuJIT on x64 uses scalar SSE2 for `double`, always 64-bit; x87 appears only on 32-bit x86 [S]: https://github.com/dotnet/csharplang/discussions/4074 . The engine targets x64 only (ADR 0016).
- **No implicit FMA.** Tanner Gooding (dotnet/runtime): implicitly using `fma` "is a value changing optimization"; C++ does it only under `/fp:fast` [V]: https://github.com/dotnet/runtime/issues/56855 . FMA is emitted only for `Math.FusedMultiplyAdd` [V]: https://learn.microsoft.com/en-us/dotnet/api/system.math.fusedmultiplyadd . `double.MultiplyAddEstimate` is documented only as an estimate, so it may fuse on one CPU and not another [V]: https://learn.microsoft.com/en-us/dotnet/api/system.double.multiplyaddestimate .
- **No reassociation.** The "fast math" proposal (fuse `a*b+c`, `a/c` to `a*(1/c)`, reassociate) was closed with no plans; .NET stays "precise" [V]: https://github.com/dotnet/runtime/issues/12753 . That issue also records `Math` differing in the last digit between Windows and macOS, which is why DetMath exists.
- **FMA fallback hazard.** Without FMA3, `Math.FusedMultiplyAdd` calls the C runtime's `fma`, which ucrtbase got wrong [V]: https://github.com/dotnet/runtime/issues/98704 . Another reason never to use it.
- **Tiering, PGO, OSR, AOT** change inlining and registers, not the value of an IEEE `+ - * /` [M]. [meas] The DetMath golden hashes are equal in Debug (JIT optimisation off) and Release (Tier-0 then Tier-1 over a million calls). A test, `OptimisedCode_NeverFusesMultiplyAndAdd`, checks that `(1+2^-30)(1−2^-30) − 1` stays 0 in an `AggressiveOptimization` method. A fused result would be −2^-60.
- **Platform.** `Math.Sin` and its relatives call the platform's libm, and "the exact result ... may differ between different operating systems or architectures" [V]: https://learn.microsoft.com/en-us/dotnet/api/system.math.sin . `+ - * /`, `Math.Sqrt`, `Floor`, `Abs`, `CopySign` and `BitConverter` bit casts are exact IEEE operations, the same on Windows and Linux [M]. `Math.ScaleB`'s subnormal rounding was not checked; DetMath has its own fdlibm `scalbn` [M].
- **Constants.** Roslyn parses C# double literals at compile time, so the IL constant is the same everywhere [M]. DetMath still states every fdlibm coefficient by its hex bits.
- **Vectors.** `Vector128` lane operations are IEEE per lane, but cross-lane sums have no fixed order [M]. DetMath uses none.

## 3. What DetMath does

- Only `+ - * /`, `Math.Sqrt`, `Math.Floor`, `Math.Abs`, `Math.CopySign`, comparisons and `BitConverter` bit casts. No `Math.FusedMultiplyAdd`, `MultiplyAddEstimate` or vector maths. Analyzer `CE0003` checks the class (`[Deterministic]`).
- fdlibm's expression shapes and evaluation order, kept verbatim, and coefficients from their hex words.
- Special values follow fdlibm, except `Pow`, which follows C99 as `Math.Pow` does: `Pow(1, y)` is 1 and `Pow(−1, ±∞)` is 1, where fdlibm gives NaN. Every NaN result is the canonical `double.NaN`, so payloads never reach a hash.
- **An fdlibm 5.3 accuracy bug, fixed.** In `e_pow.c`, for |y| > 2^31 and |1 − x| < 2^-20, `u = ivln2_h * t` is assumed exact, but `t` has up to 33 significant bits and `ivln2_h` has 24. [meas] `Pow(0.9999999004498431, 2994004332.129056)` was 247 ulp off (3.605448753427444e-130 against the correctly rounded 3.6054487534273452e-130, from 60-digit decimal arithmetic). DetMath splits `t` into a 21-bit high part and a tail, which makes the product exact, and now gives the correctly rounded value.
- [meas] Maximum error against .NET's `Math` on Windows x64 (UCRT), over the million inputs per function the golden test uses: 1 ulp for Sin, Cos, Exp, Log, Pow, Asin, Atan and Atan2. The test asserts at most 2 for these on each CI OS and logs the maximum.
- [meas] Sinh and Cosh are checked against correctly rounded values instead (60-digit `decimal`, 82 inputs). On 45,000 inputs, DetMath is within 1 ulp, and within 2 past 709.78, where fdlibm computes `exp(|x|/2)²/2`. Neither libm is a fair yardstick there: UCRT is up to 1 ulp off, and CI's glibc was 3 ulp from DetMath at x = 710.451142749002, so it is at least 1 ulp off the other way.
- Golden values come from this port, not from a C build: no C compiler was at hand. The cross-check is the ulp sweep against two independent libms (UCRT locally, glibc in CI) plus the decimal references.
- Notice: Sun's fdlibm notice allows use, copying, modification and distribution if it is kept (SPDX `SunPro`). It ships as `notices/CaelithasEngine.Core/fdlibm-NOTICE.txt` (ADR 0022).
