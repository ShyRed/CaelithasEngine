# Mesh ops research (M3 slice 4)

Date: 2026-12-14. Legend: [V] read at the source this session; [A] analysis; [meas] measured by the slice.

Answers slice 4's "Research first" line: is meshoptimizer's simplifier deterministic across OSes, and what are MikkTSpace's licence and a pure port worth? Extends [rock-generators.md](rock-generators.md) section 5 and [flora-generators.md](flora-generators.md) section 3. Upstream paths are under `https://github.com/zeux/meshoptimizer/blob/<pin>/`.

## 1. Which meshoptimizer we run

- [V] BRUTAL.MeshOptimizer 2026.10.2 is built from upstream `v1.1.1-36-gc8359675`: 1.1 plus 36 commits (its `LICENSES/BRUTAL-MESHOPTIMIZER-THIRD-PARTY-NOTICES.txt`). Its header says `MESHOPTIMIZER_VERSION 1010` and has `meshopt_generateTangents`, still marked experimental. `src/meshoptimizer.h` at `c8359675`, lines 902 to 926.
- [V] Releases: v1.1 2026-04-02, v1.2 2026-06-30, v1.3 2026-09-25 (`9e1f07b`). `generateTangents` landed after v1.1 and v1.3 marks it stable (commit `ce73e457`). https://github.com/zeux/meshoptimizer/releases
- [A] A BRUTAL.MeshOptimizer bump can change any op's bytes, so it bumps every mesh Generator's Version and its goldens, as it already bumps `GltfImporter.Version`.

## 2. Is the simplifier deterministic across OSes?

- [V] `src/simplifier.cpp` (at `9e1f07b`) calls only `sqrtf` and `fabsf` from libm: no `powf`, `acosf`, `expf` or `logf`, which differ between the MSVC runtime and glibc.
- [V] Collapse order comes from a counting sort on the float bits of the errors (`sortEdgeCollapses`), ties broken by index: no `qsort` with an unstable comparison.
- [V] Its hash tables key on position bit patterns (`PositionHasher`, with −0 made +0), never on addresses. No threads, no intrinsics, no CPU-feature dispatch.
- [V] `CMakeLists.txt` adds warning flags only: no `-ffast-math`, no `-march`. Without `-march`, x86-64 has no FMA instruction, so GCC's default `-ffp-contract=fast` has nothing to fuse into.
- [V] The README promises no bit-stability across platforms or versions, and the issue tracker has no report of cross-OS differences. https://github.com/zeux/meshoptimizer
- [V] `meshopt_SimplifyErrorAbsolute` makes `target_error` and `result_error` metres instead of a share of the extent; `meshopt_SimplifyLockBorder` pins vertices on open edges. `meshoptimizer.h`, lines 446 to 458.
- [A] The remaining risk is BRUTAL's build flags, which we do not control. The Golden Tests on Windows and Linux in PR CI are the proof; M2's Cooked Mesh lock, built on Windows and checked on Linux, already covers the vertex cache, fetch and Meshlet code.
- [meas] `result_error` is a quadric estimate, not a bound. Over 12,000 random noisy spheres the farthest source vertex lay up to 1.8 times the reported error from the simplified surface, whether or not the error bound was met.

## 3. Tangents: MikkTSpace or meshoptimizer

- [V] `mikktspace.c` is 1,899 lines under a zlib-style licence ("Copyright (C) 2011 by Morten S. Mikkelsen"): commercial use allowed, altered versions must be marked, and the notice must stay in source copies. It calls `acos` (double) and `cos`, both from the C runtime. https://github.com/mmikk/MikkTSpace/blob/master/mikktspace.c
- [V] No permissive pure C# port exists. `bevy_mikktspace` (MIT or Apache-2.0, plus Zlib for the derived parts) claims byte-for-byte equality with the C code; Blender's C++ rewrite is Apache-2.0. https://github.com/bevyengine/bevy_mikktspace , https://github.com/blender/blender/blob/main/intern/mikktspace/mikktspace.hh
- [V] .NET's `Math.Acos` and `Math.Cos` call the platform's C runtime, so a port would need `DetMath` and would no longer match the reference bit for bit. https://github.com/dotnet/runtime/issues/12895
- [V] `meshopt_generateTangents` returns a unit tangent and a ±1 sign per corner. `meshopt_TangentCompatible` uses MikkTSpace's weighting and fallbacks; the default weighting handles bevels better. It uses its own polynomial `acos` and `sqrtf`, no C runtime transcendental. `src/tangentspace.cpp` at `9e1f07b`; `meshoptimizer.h` at `c8359675`, line 906.
- [V] glTF 2.0 asks clients without tangents to compute them with the default MikkTSpace algorithms. https://github.com/KhronosGroup/glTF/blob/main/specification/2.0/Specification.adoc

## Choices this drives

- **Simplify:** `meshopt_simplifyWithAttributes` with `ErrorAbsolute`, normals weighted 0.25, each level from Level 0. When the error bound stops short of the budget the budget wins, then the sloppy simplifier if topology blocks it. Each part runs alone on a compact copy of its vertices with its share of the budget: the sloppy pass keeps one vertex per grid cell across whatever it is given, so one call over all parts moved triangles onto another material's vertices. The result reports meshoptimizer's error estimate.
- **Tangents:** `meshopt_generateTangents` with `meshopt_TangentCompatible`, so maps baked for MikkTSpace read right, then a weld that splits vertices whose corners differ. No C# port of MikkTSpace and no zlib notice: none of its code is used.
- **Weld, Meshlets, vertex cache and fetch order:** meshoptimizer, as Cook's glTF importer does. Normals, UVs, merge, bend and twist are C# with `DetMath`, no fused multiply-add.
