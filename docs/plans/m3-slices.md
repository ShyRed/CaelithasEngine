# M3 slices: spikes and the Generator building blocks

Status: 1a, 1b, 2, 3 and 4 done; 5 and 6 planned · Slices 1a to 6 of the [M3 plan](m3-procedural-core.md). Other slices: 7 to 10 in [m3-slices-content.md](m3-slices-content.md), 11 to 16 in [m3-slices-rendering.md](m3-slices-rendering.md), and 17 to 23 in [m3-slices-forest.md](m3-slices-forest.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 1a. Spike: Octahedral Impostor quality versus cost

Done in `spikes/m3-impostors/` (branch `spike/m3-impostors`), with its research write-up [impostors.md](../research/impostors.md) and a result paragraph in [procedural.md](../design/procedural-content.md#detail-levels-and-impostors). This plan sets only the pass bars that later slices rely on:

- **Quality.** At the switch distance from Level 3, an Impostor of a broadleaf and of a tall conifer differs from the mesh by no more than the Level 2 to Level 3 switch does, measured as a pixel error over a turntable. Parallax between the three blended views stays under 1 px at the switch distance.
- **Cost.** Baking one tree's atlas takes at most 50 ms on the local GPU. Drawing 100,000 Impostors at 1440p costs at most 0.5 ms on the local GPU.
- **Answers:** hemi-octahedral 12 × 12 against a billboard cloud for tall conifers; the atlas size and channels; whether depth-based parallax is worth its cost.

**Result:** keep hemi-octahedral 12 × 12 views at 2048 px in two BC7 textures (sRGB albedo with coverage; object-space normal with depth; 10.67 MiB per species with mips; AO dropped until measured). The bake dilates empty texels and keeps leaf coverage in the mips (Castaño). The renderer blends the 3 nearest views, each with one parallax step from its depth, and writes no `gl_FragDepth` (it tripled the cost). Level 3 hands over at about 100 px of tree height at 1080p, with a 0.25 s dithered fade. Measured on the RTX 5090 (driver 617.14), with an 8 m broadleaf and an 18 m conifer as procedural meshes; Levels 2 and 3 were stand-ins that drop and enlarge leaf cards.

- **Quality: passes.** At 100 px the Impostor's median SSIM against Level 0 was 0.81 (broadleaf) and 0.94 (conifer), above the Level 2 stand-ins' 0.68 and 0.90. The Level 3 to Impostor swap (0.61, 0.73) was no larger than the Level 2 to 3 swap (0.62, 0.75). The Impostor stayed closer to Level 0 than Level 2 did up to 200 px.
- **Parallax: passes, and is worth its cost.** The three blended views lay 0.66 and 0.30 px apart (median; 95th percentile 0.79 and 0.56). Without parallax they were 0.95 and 0.93 px apart (95th percentile 1.18 and 2.33), and the 5th-percentile SSIM fell from 0.76 to 0.60 and from 0.91 to 0.78. One view scores as well when still but, when orbiting, snaps by 3.5 to 4 times the mesh's own frame-to-frame change.
- **Draw cost: passes.** 100k Impostors at 1440p took 0.305 to 0.310 ms over three runs, against 3.6 to 4.0 ms for Level 3 meshes.
- **Bake cost: half passes.** The GPU drew 144 views at 2x supersampling in 2.7 to 3.3 ms, but the spike's CPU resolve, dilation and mips took 0.3 to 0.6 s. Slice 18 moves them to compute and measures the 50 ms bar there.
- **Transition.** The 0.25 s fade's largest frame-to-frame step was a twelfth of an instant swap's.
- **Answers.** Hemi-octahedral 12 × 12 holds for the tall conifer: a 5th-percentile SSIM of 0.91 at 100 px, where even the mesh at 1 sample per pixel scores 0.76 against its supersampled reference. So no billboard cloud is needed; mesh Levels draw it above about 200 px. 2048 px is the knee: 1024 lost 0.07 SSIM and 4096 gained 0.01 at 100 px.
- **Lavapipe** (Mesa 26.2.4) ran the quick modes under validation with zero errors and agreed within 0.01 SSIM.
- **Not measured:** BC7 error on the normal and depth texture, AO, shadow proxies, wind, TAA and alpha to coverage, real Generator Levels, a billboard cloud, the compute bake, and AMD or Intel GPUs. Other sessions shared the GPU; at 1080p and 4K the draw times varied up to 2x between runs, while at 1440p they agreed within 2 %.

The spike code was never merged; it lives on branch `spike/m3-impostors`. Slice 18 builds the result.

### 1b. Spike: GPU Scatter of 1M+ instances

Done in `spikes/m3-scatter/` (branch `spike/m3-scatter`), with its research write-up [gpu-scatter.md](../research/gpu-scatter.md) and a result paragraph in [procedural.md](../design/procedural-content.md#scatter). Pass bars that later slices rely on:

- **Cost.** Placing 1,000,000 visual-only instances per Frame, or once per Surface Chunk and kept, then culling and drawing them, costs at most 1 ms GPU at 1440p on the local GPU, culling alone under 0.5 ms (the [rendering.md](../design/rendering.md#gpu-driven-pipeline) budget).
- **Parity.** The GPU places the same instances as a CPU mirror of the same integer hash: identical integer cells and priorities, positions within float rounding.
- **Answers:** place per Frame against once per Surface Chunk; how instance memory grows with density; what lavapipe can run.

Slice 19 builds the result.

**Result:** GPU Scatter fits the forest budget, and placement can match the CPU bit for bit. Placement per Surface Chunk in compute, with the engine's `Seed.At` in 64-bit integers (`shaderInt64`) and only `precise` float adds and multiplies, gave its C# twin's bits on the RTX 5090 and on lavapipe: 0 mismatches over 1M to 2M candidates per run, which beats the parity bar's "within float rounding". `pcg3d` placed 23 % faster on the GPU but ran 1.4 to 1.9x slower on the CPU. On the 5090, placement took 0.05 ms per 1M candidates; the chunk and instance cull into indirect draws per species and Detail Level, drawn by one `vkCmdDrawIndexedIndirectCount`, stayed under 0.03 ms at 10M, and record plus submit took 14 to 60 us at any count. At 1440p, 1M grass instances (4.4M candidates) cost 0.30 to 0.33 ms in all even when placed every Frame (place 0.22, cull 0.019, draw 0.06 to 0.09 ms), under the 1 ms bar, and the cull is far under 0.5 ms. Place once per Surface Chunk and keep the result anyway: per Frame it would cost about 1.5 ms on a mid-range card. Instance memory is 16 B per survivor (15 to 23 % of candidates), relative to the chunk under a hi/lo chunk offset (at most 2e-4 px); the spike sized buffers per candidate. Lavapipe (Mesa 26.2.4) runs everything with zero validation errors. Drawing dominates: the forest walk (0.82M instances, trees to 2.3 km, grass to 100 m) drew 11.3M proxy triangles in 0.78 ms at 1080p and 0.76 ms at 1440p, an estimated 5.5 ms on an RTX 4060 (4.7 ms with Hi-Z). Details: [gpu-scatter.md](../research/gpu-scatter.md#5-spike-results-run-2026-12-14). Not measured: a real mid-range, AMD or Intel GPU; mesh shaders; occlusion with a moving camera; shadows, leaf cards and wind. The spike code lives on branch `spike/m3-scatter`.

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

### 5. Texture graph and material Generators

As [material-generators.md](../research/material-generators.md) recommends:

- In `Procedural`: the **texture graph**, an immutable C# value of 12 tileable, pure ops over float tiles: Noise, Worley, Gradient, Splat (scattered stamps), Blend, Warp, Blur, Levels and curves, Map, Height-to-Normal, Curvature and Height-to-AO, plus channel packing. Its nodes write into the Recipe's canonical bytes in topological order.
- **Tiling:** every op tiles by an integer period in lattice cells, wrapped before hashing; octaves use whole-number lacunarity; neighbourhood ops wrap their reads. `Procedural.Noise` gains a `period` argument (with slice 2).
- `MaterialGenerator` from a `MaterialRecipe`, with templates for bark, leaf (with alpha), rock, moss, soil and grass. A `MaterialBundle` holds four maps: albedo, normal (two channels), roughness, AO and metallic packed, and height; at resolution Detail Levels 1024, 512, 256 and 64.
- **Alpha:** leaf maps keep their coverage down the mips by Castaño's per-mip alpha scale, with colour dilation and atlas padding.
- **The CPU is authoritative:** golden hashes and cache keys cover the float maps only. A GPU graph, if ever built, is for the Editor's preview.
- **Compression:** BC7 and BC5 on the Generation worker with our pinned bc7enc_rdo encoder (`caelithas_texenc`), then the BC bytes go into the Asset Cache. No licence-clean GPU BC7 encoder is ready. This moves `caelithas_texenc` from Cook into a package the game ships, with its notice; the slice decides which package and records it in [asset-cook.md](../design/asset-cook.md).
- [procedural.md](../design/procedural-content.md#materials-and-textures) changes: compression on the worker replaces "a GPU compute BC7/BC5 encoder (to verify)"; the texture graph adds Splat and Map; the open question on GPU texture graphs is answered as preview only.
- Measured:
  - golden hashes per map on Windows and Linux;
  - every map tiles exactly (its opposite edges continue);
  - alpha coverage per mip within 1% of the top level's;
  - CPU time for a 1024² material set including compression (Bench; about 1 to 2.5 s estimated, so it runs in the background).
- Research first: whether the run-time encoder can ship as NativeAOT-linked or must stay a native library beside the game; the leaf atlas layout.
- **Result:** `TextureGraph` (built with `TextureGraphBuilder`), `MaterialRecipe` with six templates, `MaterialGenerator` returning a `MaterialBundle`, and `MaterialTextureGenerator` returning BC7 and BC5 levels with an output codec for the Asset Cache. Research in [material-generators.md](../research/material-generators.md#9-shipping-the-encoder-and-the-leaf-atlas-slice-5): `caelithas_texenc` stays a shared library, now in `CaelithasEngine.Procedural`'s `runtimes/<rid>/native/` with its notices, because NativeAOT links the dynamic UCRT and no libstdc++ and JIT runs need the shared build anyway; a leaf map is a 2 × 2 atlas of aligned cells with a 1/64-cell gutter. 24 golden hashes (four maps of six templates) pin the float maps, and one pins every block of a 16² leaf, so the encoder's bytes are checked across OSes; the compressed Generator's Version is built from its own, the maps' and the encoder's, so a bump in either gives new cache keys; a property test shows every map of every template tiles exactly, by generating with a moved origin and comparing with the rolled tile. Leaf coverage holds in every mip within 1% of level 0 down to 16², where a cell is 8 texels wide; smaller mips mix cells. Measured at 1024² (Bench, Release, one thread, local CPU): the float maps take 0.52 to 0.91 s per material, and with mips and compression 1.70 to 3.16 s (bark the slowest), so compression costs about 0.3 to 0.6 s per map. The sample's NativeAOT publish for win-x64 has no warnings, with only that RID's library beside the executable. Deviations: height is BC5 with an empty green channel, since `caelithas_texenc` has no BC4 yet; the packed map is occlusion, roughness, metallic in glTF order; the graph has a 13th op, Constant; noise runs its own octaves with a period per axis instead of `Fbm`; tiles come from the shared array pool, not Generator scratch, because a 1024² material needs about 40 MB; `TextureMips`, `BlockEncoder` and `Srgb` are now public in `Procedural`.

### 6. Preview tool

- `tools/CaelithasEngine.Preview`, headless and NativeAOT-safe, as [preview-tool.md](../research/preview-tool.md) recommends:
  - `preview <generator> --recipe <file> --seed <n> --out <file>`, the output kind taken from the extension: PNG (maps, and a turntable from a small integer CPU rasteriser, bit-exact on both OSes so its pixels can be hashed), GLB (one mesh per Detail Level, textures embedded as PNG), and WAV once sound Generators exist (M6);
  - `--seeds 0..999 --stats` reports per-metric minimum, median, 95th percentile, maximum and outlier Seeds (triangles per Detail Level, bytes, budget and audit failures, output hashes) as JSON with a `schema` field like Bench's; timings are informational;
  - `--sheet 6x6` writes a contact sheet of 256 px cells with the Seed burnt in and outliers boxed, small enough for people and agents to review;
  - `--check` compares a `preview.lock.json` of content hashes (pixels, GLB bytes, PCM), not file hashes, because zlib output may vary;
  - exit codes 0 done, 1 stale or over budget, 2 bad usage, 3 failure (as Bench), 4 a Recipe that does not parse.
- The internal `Png` writer moves from `Rendering` to `Core`, because Preview is headless and may not reference `Rendering`.
- Starts with the Generators that exist (terrain heights, the Atmosphere tables, noise) and slice 5's materials; later Generator slices register theirs.
- [generator-contract.md](../design/generator-contract.md#preview-tool) and [editor-and-tools.md](../design/editor-and-tools.md) gain the exit codes, the lock file and sheets.
- Measured:
  - a golden turntable pixel hash for a fixed Recipe on both OSes;
  - an exported GLB passes our own glTF reader (round trip), and Khronos `gltf_validator` in the nightly (Apache-2.0, CI only);
  - the same report whatever the Seed order and thread count;
  - the exit codes.
- Depends on 4 and 5 for its first meshes and maps; its CLI and rasteriser can start at once.
- Research first: the label font for contact sheets (the UI kit's fonts are OFL, [ADR 0021](../adr/0021-ofl-fonts-allowed.md)), or digits drawn from a built-in bitmap.
- **Result:** `tools/CaelithasEngine.Preview` with `material`, `terrain` and a `stand-in-rock` mesh Generator, each one adapter file and one line in `PreviewCatalog`; slices 7 to 9 add theirs the same way and delete the stand-in. Research in [preview-tool.md](../research/preview-tool.md#7-contact-sheet-label-font-slice-6): sheet labels are our own 5 x 7 digits, since an OFL font needs a float rasteriser whose pixels would not hash alike on two OSes. The rasteriser is integer after one quantisation, orthographic (so nothing is clipped at a near plane), with inclusive edges and 2x supersampling; a mesh's PNG is Level 0 from four sides above Levels 0 to 3. `Png` is now public in Core (`PngFormat`, `PngOptions`, `PngCompression`): previews deflate smallest, GLB textures are stored so a GLB's bytes are its content. `preview.lock.json` records each preview's Generator, Version, Recipe key and content hash; `--check` regenerates, compares with the lock and with the file's decoded pixels, and `--update` rewrites. Measured: a pinned turntable hash (Windows, checked on Linux by PR CI); a GLB of four levels with an embedded material reads back through Cook's `GltfDocument` to the same positions and indices and cooks through `GltfImporter`; the report is the same over 20 shuffled Seed orders on 1 to 4 threads; a nine-row theory covers the exit codes. The sample's ten previews (six material sheets, the stand-in's sheet, turntable and GLB, a terrain map; 1.25 MB in plain git) pass `--check` in 4.5 s (Debug, JIT) in PR CI; the tool publishes as NativeAOT for win-x64 without warnings and its native binary passes the same check in 0.9 s, which the nightly `aot-publish` job now repeats on both OSes. A nightly `gltf-validator` job runs Khronos glTF-Validator 2.0.0-dev.3.10 on the preview GLBs; it has not run yet, and its download is not pinned by hash. Deviations: noise is shown through the terrain map, not as its own command (it is not a Generator), and the Atmosphere tables are not registered yet; a sheet is one PNG, showing outliers and failures first when the Seeds do not fit, instead of several sheets; MAD is unscaled and timings are their own report field; a Detail Level over budget, reported by `MeshBundle.Create`, counts as exit code 1; `--update` is new.
