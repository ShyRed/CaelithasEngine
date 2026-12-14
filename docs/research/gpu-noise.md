# GPU noise and CPU/GPU parity research (CaelithasEngine) - 2026-12

Date: 2026-12-14. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: M3 GPU noise for visual detail and visual-only Scatter, and a parity probe that checks the shader copy against the C# `Procedural.Noise` code. Which hash and which noise are chosen for the CPU is in [terrain-noise.md](terrain-noise.md); exact CPU maths is in [deterministic-maths.md](deterministic-maths.md); the rules are in [ADR 0006](../adr/0006-pure-deterministic-generators.md). None of that is repeated here.

## 1. Integer hashes: exact on both sides

**Findings**
- [S] Jarzynski and Olano (JCGT 9(3), 2020) recommend `pcg3d`/`pcg4d` for multi-input hashes and `xxhash32` for many inputs to one output. Reed's summary calls PCG "probably your default GPU hash" and gives no timings. https://www.reedbeta.com/blog/hash-functions-for-gpu-rendering/ (the JCGT page returned no text this session; the paper is already cited in terrain-noise.md section 4).
- [A] Every step is uint32 multiply, add, shift or xor. These are exact in SPIR-V (integer ops wrap) and in C#, so the output is bit-identical. `GradientNoise` already uses `pcg3d` this way.
- [V] Float is the risk, not integers. `gpu-bitexact` (MIT) found a Slang/Vulkan hazard even for `int(floor(x + 0.5))` on AMD LLPC, and signed `%` with a negative operand is undefined in Vulkan (an NVIDIA GPU got 21,626 of 65,536 cases right). https://github.com/gpu-bitexact/gpu-bitexact
- [calc] The Seed gives a `NoiseKey` of three uint32 (`NoiseKey.From`), so the GPU takes three uints as a push constant or uniform. No 64-bit integer is needed on the GPU (`Seed.At` stays on the CPU).

**For us**
- Use `pcg3d` for cells and a `pcg4d` or second round for per-instance values. Use unsigned maths only; wrap cell coordinates by `uint(int(floor(x)))`, never `%`.
- A hash output is the one thing a parity probe may demand bit for bit.

## 2. How far float noise can match

**Findings**
- [S] Vulkan: `OpFAdd`, `OpFSub` and `OpFMul` are correctly rounded; `OpFDiv` is 2.5 ULP. https://docs.vulkan.org/spec/latest/appendices/spirvenv.html (section "Precision of Individual Operations", via search summary; the table itself was not in the fetched text).
- [V] Without `NoContraction`, an operation is assumed to allow contraction, reassociation and reciprocal use. Same URL. So `a*b + c` may become one FMA on a GPU, which gives a different bit pattern from C#, where no FMA is ever emitted ([deterministic-maths.md](deterministic-maths.md) section 2).
- [V] Denormals: by default a denormal input or result may be flushed to zero; `DenormPreserve` must be declared to keep them, and support is per width (`shaderDenormPreserveFloat32`). Same URL.
- [V] Slang: with `slangc` 2026.17 the `precise` keyword emitted no `NoContraction` in the default mode; `-fp-mode precise` did, on every float op. https://github.com/gpu-bitexact/gpu-bitexact . Slang issue 12198 was closed as fixed on 2026-09-23 by a change that decorates per `precise` value. https://github.com/shader-slang/slang/issues/12198 . [S] Reports conflict on older versions, so check the SPIR-V, not the source.
- [V] `gpu-bitexact` rules: compile with `-fp-mode precise`; allow only `+ - *`, comparisons, `floor` and integer ops; avoid hardware `/`, `sqrt`, `min`/`max`, `mix`, `dot` (division was up to 2 ulp off); declare `RoundingModeRTE`; audit the compiled SPIR-V. `NoContraction` cost 0-3.4% on fBm. NVIDIA flushes denormals unless `DenormPreserve` is declared (it reports `shaderDenormPreserveFloat32 = false`). Same URL.
- [V] The same page: lavapipe did not fuse `a*b+c` even without `NoContraction`, so a pass there "says nothing about GPUs". Four desktop GPUs matched its core tests; one old Intel iGPU differed in 3 of 64 fBm entries. A passing probe "does not show that every kernel will be compiled the same way": one AMD application kernel differed at 43% of points while the probe passed.
- [S] A CrossTL paper reports lavapipe matching while MoltenVK diverged, because MoltenVK fuses. https://arxiv.org/pdf/2508.21256
- [A] `GradientNoise` is double on the CPU. A float GPU twin differs from it by rounding at every step, whatever the flags. Its subtraction `point - floor(point)` is exact in float for |p| below 2^23, and the cell offset must be integer so far coordinates keep precision ([terrain.md](../design/terrain.md#noise)).

**For us**
- Two grades of parity. **Exact**: hashes, integer fixed-point Scatter maths. **Bounded**: float noise, because a C# `double` oracle cannot be bit-equal to a GPU float.
- To get a bit-exact float check, add a C# `float` twin (`GradientNoiseF`, same op order, `[Deterministic]`, no FMA). With `-fp-mode precise` and no denormals in range it should match the GPU bit for bit, which makes a mismatch a real fault. [A] untested; measure first.
- Denormals: noise values near lattice points are zero, not denormal, but `fbm` octaves multiply small numbers. Clamp (`abs(v) < 2^-100` becomes 0) in both copies, or declare `DenormPreserve` where supported.

## 3. The parity probe

**Tolerance** [calc]
- Float epsilon is 2^-24 = 6e-8. A 3D gradient sample is about 40 rounded ops on values of size 1, so the worst-case error against `double` is below 40 x 6e-8 = 2.4e-6. Use **1e-5 absolute** for value, **1e-4** for gradient (slopes reach 3.75, curvature 14.6, so the error is a few times larger), and the same per octave sum scaled by amplitude. Tighten after measuring on three GPUs.
- Hash outputs: zero mismatches. Float twin: zero mismatches, or 1 ulp if a device proves to fuse (then record the device).

**Shape** [A]
- A fixed point set made from the integer hash itself (so no stored data): 4,096 points, mixed. Include negative coordinates, cell faces and edges (ties for `floor`), points a few cells from 2^20 (the largest local offset), and tiny values.
- One compute dispatch writes `asuint` results (hash words, value, gradient) to a storage buffer; the CPU reads it back and compares. Never compare on the GPU.
- **Tests** (`Gpu` trait, nightly on lavapipe, like the atmosphere oracle in [atmosphere-and-sky.md](../design/atmosphere-and-sky.md)): the full 4,096 points. Headless tests (no GPU): float twin vs `double` inside the tolerance, as a CsCheck property; pinned goldens of the hash words; the constants test (section 4).
- **Run-time probe**: 64 points at device start-up, under 1 ms [A], one dispatch. It yields `NoiseParity { Exact, Bounded, Failed }`. `Failed` means GPU Scatter that must match the CPU falls back to CPU instances uploaded per Surface Chunk, and the log names the device. Purely visual noise keeps running. The probe is a filter for known-bad devices, not proof for every kernel, so keep the lavapipe test on each shipped kernel too.
- The probe does not replace Golden Tests: those pin CPU output; this pins the shader copy.

## 4. Sharing constants

**Findings**
- [V] Slang compiles to SPIR-V and also to a CPU target, but the C# side cannot run that target at run time without the toolchain. https://github.com/gpu-bitexact/gpu-bitexact (it uses the CPU target as a mirror only for testing) .
- [A] Constants to share: hash multipliers and shifts, the 12 gradients, the fade coefficients, the bounds, and a `NoiseVersion`.

**For us**
- Keep one source of truth in C# (`NoiseConstants`), and a hand-written `noise-constants.slang` of `static const` values. A headless test parses the `.slang` file and compares every value bit for bit with C#, and fails if a name is missing either side. [A] No build step, no generator, and the AOT rules stay simple.
- The `NoiseVersion` is also written into the shader's push constants, so a stale cached shader fails the probe at once.

## 5. Noise kinds and GPU cost

**Findings**
- [M] Gradient noise 3D: 8 corners, 8 hashes, 8 dot products; with analytic derivatives about 1.3x the cost. Quilez's derivative form is already in terrain-noise.md section 2.
- [M] Simplex/OpenSimplex2: 4 corners in 3D, fewer than gradient noise, but more branches and a skew. OpenSimplex2 is CC0 ([terrain-noise.md](terrain-noise.md) section 1).
- [M] Worley F1/F2: a 3 x 3 x 3 scan is 27 hashes; 2D scan is 9 (use 2 x 2 x 2 or a jittered-grid trick for 3D F1 only). Costs most of the set; bounded by the jitter amplitude, so the scan size is fixed.
- [A] Ridged is `1 - abs(n)` per octave (free). Domain warp is two or three noise calls feeding a fourth, so it costs 3-4x one sample. Derivatives through a warp need the chain rule; the warp's own gradient is needed per octave.

**For us**
- Port in this order: gradient with derivatives, fBm and ridged, domain warp, Worley F1/F2, then simplex only if a Recipe wants it. All counter-based, one `pcg3d` per corner.
- Cost budgets belong in Bench, not here: measure per kind per octave, on the mid-range GPU, before fixing octave counts in the material and flora Generators. [A]

## 6. What Scatter needs from the GPU hash

**Findings**
- [A] Matern thinning ([procedural.md](../design/procedural-content.md#scatter)) needs: candidate position per cell, a priority per candidate, and a distance test. All three can be integers.
- [A] Candidate position = cell + a fixed-point fraction taken from hash bits (for example 16.16, or 24 bits per axis). The distance test is squared integer distance against an integer radius. Priority is a 32-bit hash with the candidate's cell as tie-break. Then CPU and GPU agree exactly.
- [A] Float enters only through masks: slope, height, biome. A threshold near a boundary can flip between CPU and GPU.

**For us**
- GPU Scatter reads the height, slope and material tiles that the CPU **Surface Chunk** already holds; it never recomputes terrain noise. Then a mask flip cannot happen, and the integer part matches exactly.
- Where grass is suppressed under trees, the GPU reads the CPU tree list (uploaded), not its own guess. The parity probe then needs only the integer Scatter test: candidate positions, priority and winner set for fixed cells, bit-exact.
- Per-instance random values (scale, rotation, wind phase) come from `pcg4d(cell, key)`, converted with `float(h >> 8) * 2^-24` (exact in float); the C# side uses the same expression.

## Choices this drives

- **Hashes:** `pcg3d` and `pcg4d`, uint32 only, unsigned wrap; no `%`, no signed shifts. Zero-mismatch probe.
- **Compile flags:** shader build uses `-fp-mode precise` for noise kernels; a build step audits the SPIR-V for `NoContraction` on every float op and for forbidden ops (`OpFDiv`, `Sqrt`, `FMix`, `Dot`) [A]; request `DenormPreserve` where the device reports it.
- **Parity grades:** Exact for integers (hashes, Scatter), Bounded for float noise (1e-5 value, 1e-4 gradient, to tighten), Exact against a C# `float` twin, allowing what flushed denormals explain (section 7).
- **Probe:** a 4,096-point nightly test on lavapipe; a 64-point start-up probe giving `NoiseParity`; `Failed` falls back to CPU Scatter uploads.
- **Constants:** C# is the source; a test reads the `.slang` constants file and compares bit for bit.
- **Scatter:** integer fixed-point placement and priority; masks read from the Surface Chunk tiles, never recomputed on the GPU.
- **Design docs to change:** [procedural.md](../design/procedural.md) Building blocks ("Noise" bullet) to add the float twin, the grades and the constants file; [rendering.md](../design/rendering.md) (Scatter paragraph) to state that GPU Scatter reads CPU tiles and tree lists; [terrain.md](../design/terrain.md#noise) Precision paragraph to give the tolerance.
- **Open:** whether to keep Vulkan's lavapipe-only coverage on fused ops. The Slang and `DenormPreserve` questions are answered in section 7.

## 7. Answers measured in M3 slice 2

**Findings**
- [V] The pinned native Slang is 2026.7 (its version string in `slang-compiler.dll`; `Directory.Packages.props` pins it on purpose). Issue 12198 was fixed by PR 12208 (merged 2026-09-23, commit `b1f63b2`), first released in v2026.18.3 (2026-09-25), not in 18.2. https://github.com/shader-slang/slang/pull/12208 , https://github.com/shader-slang/slang/releases/tag/v2026.18.3
- [V] `slang.h`: `SlangFloatingPointMode` PRECISE = 2, compiler option `FloatingPointMode` = 43, `DenormalModeFp32` = 126 with `PRESERVE` = 1. There is no rounding-mode option. https://github.com/shader-slang/slang/blob/master/include/slang.h
- [calc] Measured: Slang 2026.7 emits **no** `NoContraction` at all, with `FloatingPointMode` precise set on the target and as a compiler option: 2,164 of 2,164 float operations of the probe kernel were bare. So `-fp-mode precise` alone does not protect us on the pinned compiler.
- [V] Lavapipe (Mesa `lvp_device.c`, main) reports `shaderDenormPreserveFloat32 = false`, `shaderRoundingModeRTEFloat32 = true`, `shaderSignedZeroInfNanPreserveFloat32 = true`. https://gitlab.freedesktop.org/mesa/mesa/-/blob/main/src/gallium/frontends/lavapipe/lvp_device.c . The RTX 5090 (driver 617.14) also reports no `DenormPreserve` [calc], like the RTX 3080 Ti in `gpu-bitexact`.
- [calc] RTX 5090 and lavapipe (llvmpipe, LLVM 22.1.2, nightly), 4,096 probe points, the same on both: hashes exact; the float twin differs in 70 of 28,672 float words (gradient 31, periodic gradient 38, warp 1). 66 have a zero or denormal on one side, and 4 are results of 1e-33 to 1e-38 from tiny inputs. So every difference is denormal flushing: lavapipe flushes too, though it reports no flush-to-zero mode. No fused operation showed on either. A denormal *input* also flushes: `floor(-1.4e-45)` gave cell 0, not −1, which moved hash words until the probe stopped feeding denormal coordinates.
- [calc] Against the `double` path, worst error as a share of the tolerance (both devices): gradient 19%, periodic gradient 19%, fBm 10%, ridged 9%, warp 19%, Worley 1.8e-7 absolute.
- [V] The PCG3D repo's `pcg4d.hlsl` declares a `uint3` return, which drops the fourth word; ours returns all four. https://github.com/markjarzynski/PCG3D

**For us**
- `ShaderRequest.Floats` asks for precise floats; `SpirvFloats` then adds `NoContraction` to every float arithmetic result itself, and the audit test checks the SPIR-V. Drop the post-pass once the pin reaches 2026.18.3 and the audit passes without it.
- Ask for `DenormPreserve` only where the device reports it, which neither target does. `Exact` therefore allows twin differences under 2^-124: every flushed word measured moved by under 2^-126 (at most 1.1e-38), while a fused multiply-add moves any result above 2^-101 by more. Only results below that, from the probe's tiniest points, stay unchecked for fusion. Both devices grade `Exact`; the probe reports the flushed words apart.
- Keep the probe's points away from denormals, and never feed a Scatter hash a coordinate that could be denormal.
