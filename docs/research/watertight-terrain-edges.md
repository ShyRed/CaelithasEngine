# Watertight terrain edges (M2)

Date: 2026-12-13. Legend: [V] = fetched and checked this session at a primary source (URL given); [S] = secondary source (named); [M] = from memory, re-verify; [calc] = our arithmetic, [A] = analysis.

Scope: can neighbouring Nodes' shared Surface Chunk edge points reconstruct to bit-identical camera-relative positions, without losing camera-relative precision on a 6,371 km body with the camera 1.7 m above ground? Context: [terrain-rendering.md](terrain-rendering.md) section 3, [precision-and-rebasing.md](precision-and-rebasing.md) section 6, [design/terrain-rendering.md](../design/terrain-rendering.md) "Morph and edges".

## Short answer

1. **Per-Node float offsets crack by construction.** One shared point is rounded once per Node, against that Node's Origin. Nothing short of a Node-independent encoding removes it.
2. **A hi/lo encoding that depends only on the point works** (GPU RTE, Cesium and Cozzi and Ring). Identity needs identical inputs to identical instructions, not exact arithmetic. The leaning is sound.
3. **Snapping Origins to a power-of-two grid does not work** for a hierarchy: one quantum must serve all levels, and a level-0 Node needs 0.5 m (section 3).
4. **A detail to get right:** the split into `hi` and `lo` must not round the fraction up to a whole unit. Done in double from the exact point, as the floor and the remainder are exact, it cannot (section 7). Slang `precise` is no longer clearly broken (section 6).
5. T-junctions between levels stay, so Skirts stay. No engine or paper was found that does canonical edge storage.

## 1. Why per-Node RTC floats crack

- Cozzi and Ring, ch. 5 "Vertex Transform Precision", set RTC (positions relative to a per-object centre, the translation applied in double on the CPU) against GPU RTE (each double split into two floats). RTC works while the object is small; they report it gives as much precision as GPU RTE at half the position memory [S: chapter summary via search; book https://virtualglobebook.com, slides https://virtualglobebook.com/Under_the_Hood_of_Virtual_Globes.pdf].
- Cozzi's blog: RTC holds while geometry stays within about 131,070 m of its centre, and "fails for long geometry" with no single centre [V: https://help.agi.com/AGIComponents/html/BlogPrecisionsPrecisions.htm].
- [A] The crack is a separate effect. RTC is accurate per Node, but two Nodes round the same double against different centres, so the stored floats differ by up to 0.5 ULP of |v| each (|v|·2^-24; 0.5 mm measured at level 8, [design/terrain-rendering.md](../design/terrain-rendering.md)). Neither paper treats shared edges. Cozzi's RTC is about jitter, not seams.

## 2. GPU RTE with hi/lo absolute positions

- `EncodedCartesian3.encode` [V: https://github.com/CesiumGS/cesium/blob/master/Source/Core/EncodedCartesian3.js; the file has since moved under `packages/engine`]: for value >= 0, `high = floor(value / 65536) * 65536`, `low = value - high`; negatives mirror it. The result depends only on the value, so every tile encodes a shared absolute point identically. Confirmed from source.
- Precision [V: Cozzi's blog above]: high holds multiples of 65,536 m up to 549,755,748,352 m; low holds 0..65,535 m with 7 fraction bits (7.8 mm steps); maximum error about 1.35 cm; vertex 32 B to 44 B (+37.5%).
- Shader [V: https://github.com/CesiumGS/cesium/blob/main/packages/engine/Source/Shaders/Builtin/Functions/translateRelativeToEye.glsl]: `czm_translateRelativeToEye(high, low)` returns `(high - eyeHigh) + (low - eyeLow)`. Its doc comment names the technique "GPU RTE". It guards a NaN in `highDifference` seen on iOS.
- Unreal 5 [V: https://dev.epicgames.com/documentation/en-us/unreal-engine/large-world-coordinates-rendering-in-unreal-engine-5]: tile plus offset types use a fixed 256k tile (precision waste near tile edges, visible jitter before 5.4); DoubleFloat uses `High = (float)Input`, `Low = (float)(Input - High)` and "drops the fixed tile size". Both are functions of the value alone.

## 3. Snapping Origins to a power-of-two grid

- Idea: put each Node Origin and every point on a grid of quantum q, so `point - Origin` is an exact float when |offset| < 2^24 q. Both Nodes then hold the same exact value. Not found as a seam technique in Unreal LWC (tile offsets, section 2), Outerra (only depth and local-space posts, [precision-and-rebasing.md](precision-and-rebasing.md) section 2) or Proland (CPU double corner deformation, section 4) [S/M].
- [A] **The quantum must be global.** A point on a level-0 Node edge is also a vertex of the level-20 Nodes along it. Its stored position is one number, so it lies on one grid, and every Node holding it must reach it exactly. The coarse Node needs q >= reach / 2^24; the finest Node's grid must contain that point.
- [calc] Level 0: reach about 7e6 m, so q >= 0.42 m, a 0.5 m (2^-1) grid. Level 8 (35 km reach): q >= 2.1 mm (2^-9). A 2^-16 m (15 µm) quantum needs reach <= 256 m: level 16 and finer only (35 km / 2^8 = 137 m). Letting each level use its own quantum snaps ground at coarse lattice points by up to 0.25 m, which the finer Nodes then inherit as bumps.
- Verdict: reject.

## 4. Canonical edges and other engines

- Chunked LOD (Ulrich 2002, SIGGRAPH course notes, http://tulrich.com/geekstuff/sig-notes.pdf): cracks come from different LODs and T-vertices; the fix is skirts sized from the error metric [S: secondary summaries, paper not read].
- CDLOD (Strugar 2009, https://aggrobird.com/files/cdlod_latest.pdf): morphing makes odd vertices meet the coarser grid, so matching-LOD seams are position-only; a PDF this session could not be text-extracted. See [terrain-rendering.md](terrain-rendering.md) section 2 [V there].
- Proland (Bruneton and Neyret 2008): corners are deformed in double on the CPU and moved into the camera frame so the GPU interpolates small coordinates [S: https://github.com/csbrandt/proland-4.0/blob/master/doc/core/html/index.html]. Tile borders: not found.
- No source found for "edge vertices relative to a shared edge origin". [A] It would need per-edge origins in the vertex shader, a branch on edge vertices, and morph across mixed origins, and still leaves T-junctions. It stores less than the leaning (an extra 4 doubles per Node) but touches every shader path.

## 5. Fixed point on the GPU

- [S] `shaderInt64` is optional; per gpuinfo.org (https://vulkan.gpuinfo.org/listfeaturescore10.php, figures relayed by a third party): Windows 96%, Linux 95%, Android 51%, macOS 99%. Do not require it.
- [A] Not needed: with `hi`, `lo` split in 32-bit, all intermediate values are floats holding integers below 2^24, which convert exactly. The Vulkan spec lists the conversions without a rounding rule, but integers below 2^24 never round [V: https://docs.vulkan.org/spec/latest/appendices/spirvenv.html, "Precision of Individual Operations"].

## 6. GPU float determinism

- Spec [V, same page]: `OpFAdd`, `OpFSub`, `OpFMul` are "correctly rounded" (single precision, Table "Precision of Core SPIR-V Instructions"). Rounding mode is implementation-defined unless `RoundingModeRTE` is set. Without `NoContraction`, the flags `AllowContract`, `AllowReassoc` and others are assumed, so a driver may fuse or rearrange (it may implement `a + b - a` as `b`).
- [A] Identical instructions on identical inputs give identical results in one pipeline: the spec gives no run-to-run nondeterminism for these ops. Different pipelines (depth pre-pass, shadow, main) can compile the same source with different fusions, so share the position function and test the passes against each other. `(hi - eyeHi) + (lo - eyeLo) * 2^-16` is safe to fuse: the multiply by a power of two is exact.
- Slang `precise` [S: https://github.com/shader-slang/slang/issues/12198 (closed 2026-09), https://github.com/shader-slang/slang/issues/13324 (open), https://github.com/shader-slang/slang/pull/13290]: older releases emitted no `NoContraction`; later ones do for arithmetic feeding outputs, with gaps remaining. **Our design doc's "Slang emits no NoContraction" may be stale for the pinned version: re-check it, do not rely on it.** PR #14389 notes `precise` does not give a cross-pipeline guarantee.
- Identity needs identical inputs. It does not need exact arithmetic, and it needs no `precise` while one function computes the position.

## 7. Critique of the leaning

Sound: the reconstruction uses only per-point and per-View inputs, so shared points match bit for bit. Cesium's 1.35 cm error is far coarser than our 15 µm. Precision is better than per-Node offsets: error is about 6e-8 of the distance to the camera, with no |v| term. Corrections and costs:

- **Split without rounding.** A float split ("floor, then unorm16 fraction" worked in float) can round the fraction up to 65536 and make `hi` and `lo` disagree. Two splits avoid it: a fixed-point integer `Q = floor(X · 65536)` with `hi = Q >> 16`, `lo = Q & 0xFFFF`; or the same in double, where `floor(X)` is exact and `X − floor(X)` is too, except for X just below a whole unit: in (−2^-54, 0) the remainder rounds up to 1, so the fraction must be clamped to 2^16 − 1 (one step short), which `TerrainPosition` does. Either way the 15 µm quantum (0.15 px at 0.1 m, no concern at 1.7 m) belongs to the GPU encoding. If the Surface Chunk keeps the exact double point, the Generator's output changes only by dropping the per-Node offsets; a quantised Chunk would make the quantum part of the Generator version too (ADR 0006).
- **Memory.** 1,024 slots x 67 x 67 x 24 B = 110.3 MB (105.2 MiB), against 73.5 MB: +36.8 MB, +50% [calc]. Packing `hi` as 3 x 24-bit and `lo` as 3 x 16-bit gives 15 B plus a 4 B normal, 19 B; 24 B keeps two aligned 128-bit loads.
- **Range.** `hi` in whole metres is exact below 2^24 m (16.7 Mm): fine for a 6,371 km body plus terrain. A larger body needs a larger power-of-two unit for `hi` (and so for the fraction's step), chosen per body. Far cameras (beyond 2^24 m from the body centre): `hi - eyeHi` rounds, but only to about 6e-8 of the distance, and the residual is computed in double on the CPU [A]. Orbital Nodes will be tiny on screen anyway.
- **Morph.** It runs on camera-relative values and shared odd vertices get the same factor (distance of the unmorphed vertex and the Node's range), so same-level seams stay identical. Cross-level T-junctions stay: Skirts stay.
- **Rasterisation.** The spec's guarantee that shared edges with identical positions leave no gaps is [M], not checked this session; the lavapipe golden for edges tests it.
- **Cheaper alternative:** keep 16 B and accept Skirts (the status quo): 0.5 mm seam, far below a pixel. The change buys robustness (no cracks when a Skirt is occluded or at grazing angles), not visible fidelity at the measured error, so decide on rendering evidence, not on principle.

## Recommendation

Go ahead with the canonical hi/lo form, with an exact split, a Generator version bump for the changed Chunk format, and the 24 B sample. Share one Slang position function across all passes. Keep Skirts for cross-level T-junctions. Add a test where two Nodes of the same level reconstruct a shared edge to equal bits on CPU (the mirror of the shader) and one lavapipe golden at a level-20 seam. Re-verify the Slang `precise` claim before editing the design doc.

## Sources

- Cozzi and Ring, 3D Engine Design for Virtual Globes (2011), ch. 5: https://virtualglobebook.com ; slides https://virtualglobebook.com/Under_the_Hood_of_Virtual_Globes.pdf [S]
- Cozzi, Precisions, Precisions: https://help.agi.com/AGIComponents/html/BlogPrecisionsPrecisions.htm [V]
- Cesium `EncodedCartesian3`: https://github.com/CesiumGS/cesium/blob/master/Source/Core/EncodedCartesian3.js [V]; `czm_translateRelativeToEye`: https://github.com/CesiumGS/cesium/blob/main/packages/engine/Source/Shaders/Builtin/Functions/translateRelativeToEye.glsl [V]
- Unreal LWC rendering: https://dev.epicgames.com/documentation/en-us/unreal-engine/large-world-coordinates-rendering-in-unreal-engine-5 [V]
- Vulkan, SPIR-V environment: https://docs.vulkan.org/spec/latest/appendices/spirvenv.html [V]
- Slang issues 12198, 13324, PR 13290, 14389: https://github.com/shader-slang/slang/issues/12198 [S]
- Ulrich, Chunked LOD: http://tulrich.com/geekstuff/sig-notes.pdf [S]; Strugar, CDLOD: https://aggrobird.com/files/cdlod_latest.pdf
- Proland docs: https://github.com/csbrandt/proland-4.0/blob/master/doc/core/html/index.html [S]; gpuinfo: https://vulkan.gpuinfo.org/listfeaturescore10.php [S]
