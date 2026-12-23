# M3 slices: the Generator building blocks

Status: 2, 3 and 4 done · Slices 2 to 4 of the [M3 plan](m3-procedural-core.md). Other slices: 1a and 1b in [m3-slices.md](m3-slices.md), 5 and 6 in [m3-slices-materials.md](m3-slices-materials.md), 7 to 10 in [m3-slices-content.md](m3-slices-content.md), 11 to 17 in [m3-slices-rendering.md](m3-slices-rendering.md), and 18 to 23 in [m3-slices-forest.md](m3-slices-forest.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 2. GPU noise and the parity probe

- As [gpu-noise.md](../research/gpu-noise.md) recommends:
  - **Hashes:** `pcg3d` and `pcg4d` on unsigned 32-bit integers only (no `%`, no signed shifts), the same on both sides. Integer results never differ between CPU and GPU.
  - **Noise kinds,** in this order: gradient noise with derivatives (built), fBm and ridged, domain warp, Worley F1 and F2, and periodic variants for tileable textures. Simplex only once a Recipe needs it.
  - **A float twin in C#** of each GPU function, in the shader's operation order without FMA, so parity can be checked exactly; the `double` Generator path stays the reference for content.
  - **Shaders:** Slang copies in `Rendering`, compiled with `-fp-mode precise`, because reports differ on whether the `precise` keyword alone emits `NoContraction`. A test audits the SPIR-V for `NoContraction` on every float operation and for forbidden ones (division, `sqrt`, `mix`, `dot`), and `DenormPreserve` is requested where offered.
  - **Constants:** C# is the source of truth. A headless test parses a hand-written `noise-constants.slang` and compares every value bit for bit.
- **Parity probe:** a 4,096-point compute readback in the nightly on lavapipe, against the float twin exactly and the `double` path within 1e-5 for values and 1e-4 for gradients. A 64-point probe at start-up grades the player's GPU `Exact`, `Bounded` or `Failed`; on `Failed`, GPU Scatter falls back to instances uploaded from the CPU. Lavapipe never fuses multiplies and adds, so it proves less than the local GPU does: the slice runs the probe there too.
- Measured:
  - golden hashes of each noise kind on Windows and Linux;
  - the probe's worst error per kind on lavapipe and the local GPU;
  - noise cost in ns per sample on the CPU (Bench), and per million samples on the local GPU.
- [procedural.md](../design/procedural.md#building-blocks) and [terrain.md](../design/terrain.md#noise) gain the float twin, the parity grades, the tolerance and the constants file.
- Research first: whether the Slang we pin decorates `precise` values itself (Slang issue 12198), and whether `DenormPreserve` is offered on lavapipe and the local GPU.
- **Result:** built as planned, with three deviations. (1) The pinned Slang 2026.7 emits no `NoContraction` even with `-fp-mode precise` (0 of 2,164 float operations decorated; the 12198 fix ships in 2026.18.3), so `ShaderRequest.Floats` adds a SPIR-V post-pass, `SpirvFloats`, that decorates every float result; the audit test finds none bare and no forbidden operation. (2) Neither lavapipe nor the RTX 5090 offers `DenormPreserve`, and both flush denormals, lavapipe included. Both differ from the float twin in the same 70 of 28,672 float words, all flushed denormals and no fused operation, so `Exact` allows twin differences under 2^-124 (all measured were under 2^-126, at most 1.1e-38) and the report counts them apart. (3) Worley returns squared F1 and F2, as the shader avoids `sqrt`. Measured over 4,096 points, identical on lavapipe (nightly, LLVM 22.1.2) and the RTX 5090 (driver 617.14): `Exact`, hashes bit-equal; worst error against the `double` path as a share of the tolerance: gradient 19%, periodic gradient 19%, fBm 9.9%, ridged 9.0%, warp 19%, Worley 1.8%, periodic Worley 2.3%. The start-up probe grades both `Exact`. Golden hashes of each kind over the probe points pass on Windows and Linux (nightly full tests). CPU per sample (Bench, Release, two runs on a shared machine, noise 3 to 22%): gradient 58 to 60 ns, its float twin 57.5 ns, 4-octave fBm 231 to 243 ns, ridged 235 to 281 ns, warp 228 to 269 ns, Worley 90 to 134 ns, 0 B. GPU per million samples, median of 7 (RTX 5090, shared): gradient 0.029 ms, fBm and ridged 0.185 ms, warp 0.056 ms, Worley 0.045 ms; on lavapipe 234 to 506 ms over two nightly runs ([run 49288312426](https://github.com/ShyRed/CaelithasEngine/actions/runs/49288312426)). Four octaves of fBm cost 6.4 gradient samples on the GPU, not 4: the shader passes its octave array by value, which a later slice can measure and fix. Not measured: the `NoContraction` cost, and any GPU that fuses (none at hand). Eight new test methods, more than five because the slice adds five noise kinds, a twin, a probe grade and a shader audit; the rest are rows.

### 3. Generation Scheduler and Generator cache

- In `Core` (`Generation`): the **Generation Scheduler** for any Generator, beside the existing `SurfaceChunkScheduler`. Requests carry a priority from distance and screen size and a cancellation token. Duplicate requests merge. Cheap Generators may run inline.
- Results are cached in the Asset Cache under `generator.Key(recipe)`, so a cache hit skips generation. A cancelled Generator publishes nothing and leaves no partial cache entry.
- Integration on the owner thread within a per-Frame budget, default 1 ms.
- Measured:
  - a cancelled request never integrates and never writes the cache;
  - nearest-first order under load;
  - a cache hit returns the same bytes as generating;
  - scheduling and Integration allocate nothing per request in steady state.
- Research first: whether `SurfaceChunkScheduler` should become one client of the new scheduler or stay apart; how Unreal's DDC and Houdini Engine's cooks merge duplicate requests.
- **Result:** `GenerationScheduler` in Core, with one `GeneratorRequests<TRecipe, TOutput>` per Generator, an `IGenerationSink` that takes output on the owner thread and an optional `IOutputCodec` that stores it in the Asset Cache (section `Generated`, the Generator's id and version, `generator.Key(recipe)`). Requests for one Recipe merge on its key: one run at the highest priority asked, one Integration, and the last `Withdraw` cancels it. Each requester holds its own `GenerationRequest` (slot and generation), so withdrawing one twice, or after its run integrated, touches no other requester's run. A run reads the cache first on its Generation thread, and a hit skips the Generator. Otherwise the entry is written only after `Generate` returns and only if nobody withdrew the run. A Generator that throws is logged once and refused until every requester of the failed run withdraws. Inline Generators run at `Request` on the owner thread, uncached, and integrate first in request order. Each Generation thread rents one scratch and encode buffer, so encode buffers stay bounded by the thread count. Research in [generation-scheduler.md](../research/generation-scheduler.md): Godot and Unity merge by key with a reference count but never cancel at zero, and PDG trusts any file that exists. Unreal's DDC could be checked only through search summaries: priority and cancel belong to the request owner, and no in-process merge is documented. Measured by tests in `GenerationSchedulerTests`:
  - a request withdrawn while queued, generating or generated never integrates and leaves no cache entry;
  - with one thread busy, the rest run best first, including a merge and a `SetPriority` that raised two of them;
  - a requester whose run already integrated cannot withdraw a later requester's run (review regression);
  - a later run's cache hit returns the same bytes without calling the Generator;
  - `Request` (twice, merged), `SetPriority`, `Withdraw` and `Integrate` allocate 0 B on the owner thread over 20 Frames;
  - Integration stops at its budget on a fake clock; failures count against it.

  Bench `Generation.Request64` (64 Recipes, each requested twice, two threads, a trivial Generator, no cache): 2.7 µs a Recipe for the key, merge, hand-off and Integration, with 0 B allocated per operation. The noise was 52%, from spinning while waiting on the threads. Deviations:
  - `SurfaceChunkScheduler` stays apart on its own threads. The research favours one pool, but `StreamingScheduler` has one finished queue for one consumer, so sharing threads waits for the host's background-worker budget.
  - Priority is the caller's float (size over distance) with no helper.
  - "Pauses when the Authority falls behind" is not built.
  - A withdrawal that lands after the run's last check can still leave a complete, valid entry.

  Not done: no Generator or host Feature uses the scheduler yet (`game.Generation`). Real Generators' costs and the cold- and warm-cache start-up are left to the content slices.

### 4. Mesh bundles and mesh ops

- In `Procedural`: the output every mesh Generator returns, a **mesh bundle**: Detail Levels 0 to 3 in a renderer-ready vertex layout per kind, bounds, per-level cost, switch-distance hints, an `ImpostorRequest`, and colliders as a `PhysicsDescription`.
- `DetailBudgets` in the Recipe, with the defaults from [procedural.md](../design/procedural-content.md#detail-levels-and-impostors), and a `LowPoly` option.
- Pure mesh ops: weld, normals, tangents (MikkTSpace order), UVs, merge, bend and twist, and simplify through meshoptimizer in a pure wrapper with an error bound.
- The bundle's mesh levels share the Cooked Mesh's layout and Meshlets, so a generated mesh and an imported one take the same GPU path.
- Measured:
  - golden hashes of every op on Windows and Linux;
  - simplify stays within its error bound and its triangle budget (a property test);
  - ops on a 20,000-triangle mesh allocate nothing beyond the bundle.
- Research first: whether meshoptimizer's simplifier is deterministic across OSes for the same input (its README and issues); MikkTSpace's licence and a pure port.
- **Result:** `MeshDraft` (a mesh in Generator scratch memory with every op), `DetailLevel`, `MeshBundle`, `DetailBudgets` with `LowPoly`, `ImpostorRequest` with spike 1a's defaults, and a first `PhysicsDescription` in `Physics`. Research in [mesh-ops.md](../research/mesh-ops.md): the simplifier's source has nothing OS-dependent, and the pinned meshoptimizer already has a MikkTSpace-compatible tangent generator, so there is no MikkTSpace port. Measured on a 19,200-triangle noisy sphere (Release, local CPU): weld 1.0 ms, normals 0.3 ms, tangents 3.1 ms, bend and twist 0.7 ms, a Detail Level with 216 Meshlets 10 ms, simplify to 6,000 triangles 6 ms and to 300 13 ms; the ops allocate nothing, and a Detail Level allocates only its arrays. Ten golden hashes pass on Windows and Linux in PR CI. Deviations: every kind uses the Cooked Mesh's 64-byte vertex for now (foliage's wind word comes with slices 7 and 14); simplify's error is meshoptimizer's estimate, not a bound, and the farthest vertex lay up to 1.8 times as far, so the property test allows 2.5 times and the budget wins when the bound stops short; Cook keeps its own copy of the Meshlet code.
