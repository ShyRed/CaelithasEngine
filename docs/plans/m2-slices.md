# M2 slices: spikes, Generator core and Universe

Status: planned · Slices 1a to 6 of the [M2 plan](m2-a-world-to-stand-on.md). Slices 7 to 11 are in [m2-slices-assets.md](m2-slices-assets.md), and slices 12 to 20 in [m2-slices-rendering.md](m2-slices-rendering.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 1a. Spike: precision budget

- `spikes/m2-precision/`, as designed in [precision-and-rebasing.md](../research/precision-and-rebasing.md):
  - **Headless sweep.** Covers 1 m, 10 km, 6,400 km, 384,000 km and 1 AU. It compares camera-relative float transforms with an `Int128` oracle, and simulates float32 reversed-Z depth ordering.
  - **Vulkan scene.** Variants for one depth range, a split range and log depth. Runs on the local GPU and on lavapipe in a temporary workflow.
- **Pass:**
  - at most 0.01 px error;
  - no depth-order swaps at a relative separation of 1e-5;
  - at most 0.05 px jitter while the camera moves.
- Answers:
  - [rendering.md](../design/rendering.md#open-questions): is the two-layer depth split needed?
  - Which depth compare the sky uses.
  - The cost of writing `gl_FragDepth` on the local GPU.
- Research first: how Vulkan's `depthClamp` and `VK_EXT_depth_clip_control` affect an infinite far plane.

**Result:** one float32 reversed-Z depth range is enough. The two-layer split is dropped ([rendering.md](../design/rendering.md#camera-relative-rendering-and-depth)) and log depth stays out. The sky and stars draw last at clip z = 0 with `GREATER_OR_EQUAL` and depth writes off: plain `GREATER` drew none of them. Depth clamp stays off: z = 0 is inside the clip volume, and clamp only rescues geometry inside the near plane. `VK_EXT_depth_clip_control` stays off too. Writing `gl_FragDepth` loses early-Z. On the RTX 5090 (driver 617.14) at 3840 × 2160, 16 full-screen layers drawn front to back took 1.17 to 1.23 ms instead of 0.060 ms (14 to 20×). One layer cost 55 to 70 % more with a light shader and 7 % more with a heavy one. `depth_unchanged` kept early-Z. Against an `Int128` oracle at 4K, the camera-relative transform (double subtract, then float) is off by at most 2.4e-3 px from 0.1 m to 1 AU while the camera's Reference Frame origin is within 1e9 m; with that origin 1 AU away it reaches 0.46 px. Jitter over 1 mm camera steps stayed under 2.5e-3 px. Absolute float fails from 10 km. New constraint: one float instance offset fails the bar for a vertex near the camera that lies tens of metres from its origin. At 512 m from its origin and 1 m from the camera it was off by 0.05 px, with 0.07 px jitter. So instance offsets go to the GPU as hi/lo float pairs, which held 2.5e-3 px up to 4 km on the CPU and the GPU, with or without `precise`. Depth order: zero swaps and zero ties at separations 1e-5 and 1e-6, from 0.2 m to 2e11 m. A split at 1 km changed nothing, and log depth tied 18 to 67 % of pixels at 1e-6. Lavapipe (Mesa 26.2.4, llvmpipe on LLVM 22.1.2, GitHub `ubuntu-latest`) reproduced the transform, depth-order and sky results under validation with zero errors. At 1e-7 it swapped up to whole tiles where NVIDIA tied, so goldens must not rely on separations below 1e-6. The headless sweep output was identical on Windows and Linux. [universe.md](../design/universe.md)'s precision table holds unchanged. Not measured: AMD and Intel GPUs, `depth_less`, shadows and depth bias, MSAA, Hi-Z, the clustered-forward slice range and VR. Timings on lavapipe are not meaningful. The timings ran while other sessions shared the GPU, and two runs agreed within 10 %. Details: [precision-and-rebasing.md](../research/precision-and-rebasing.md#6-spike-p-results-and-depth-state-slice-1a). The spike code was never merged. Branch `spike/m2-precision` holds it and its temporary workflow until the orchestrator deletes it.

### 1b. Spike: Jolt rebasing

- `spikes/m2-jolt-rebase/` on BRUTAL's Jolt binding: 500 dynamic and 200 static bodies. It compares four options:
  - **A:** `SetPosition` on every body.
  - **B:** batch remove and re-add.
  - **C:** a new `PhysicsSystem` with the statics rebuilt.
  - **D:** a double-precision build with no shift, if BRUTAL ships one.
- Measures:
  - the shift time;
  - the first step after a shift, against the median step;
  - pose drift;
  - allocations.
- **Pass:** A or B shifts in at most 1 ms, the first step is at most 2× the median, and poses match to 1e-4 m.
- Answers ([physics.md](../design/physics.md#open-questions)):
  - Does BRUTAL's Jolt enable `JPH_DOUBLE_PRECISION` and `JPH_CROSS_PLATFORM_DETERMINISTIC`?
  - Rebasing static Surface Chunks against rebuilding them.
  - Whether the 1 km rebase in [universe.md](../design/universe.md) holds.
- Research first: Jorrit Rouwe's guidance on large worlds and the broadphase after mass moves (Jolt docs, issues, talks).

**Result:** rebase with option A plus one `OptimizeBroadPhase`, statics included; [physics.md](../design/physics.md#scenes-zones-and-rebasing) records it, with numbers in the [research](../research/jolt-rebasing.md#2-spike-j-spikesm2-jolt-rebase-run-2026-12-12-slice-1b). BRUTAL's Jolt is neither double precision nor cross-platform deterministic: `GetConfigurationString` reads "Single precision x86 64-bit with instructions: SSE2 SSE4.1 SSE4.2" with no deterministic tag, positions are `float3`, and one build ships, so D cannot run. Measured on Windows (Ryzen 7 9800X3D, 16 threads), NativeAOT and JIT, 100 shifts of about 1 km, 500 dynamic and 200 static mesh bodies, Jolt single-threaded: A shifts in 0.09 ms but fails: its first step is 2.2x the median (1.4x with a thread pool), and broadphase queries stay up to 10x slower for about 10 steps. A plus optimize takes 0.15 ms, first step 1.2x; B takes 0.17 ms, first step 1.3x. Both pass. B also allocates 160 managed bytes (BRUTAL's `BodyAddBatch` is a class) and must restore activation and velocities. A new `PhysicsSystem` (C) takes 0.6 ms with Surface Chunk shapes kept and 23 ms with them rebuilt, so statics are shifted, never rebuilt. Poses matched to 0.068 mm, the float rounding of the new coordinate; rotations, velocities and sleep never changed; A allocated nothing. At 2,200 bodies A plus optimize took 0.7 ms, so O(bodies) holds with the broadphase counted. The 1 km rebase holds: without a shift, motion 1 to 3 km out loses 0.34% at 1 m/s and 2.5% at 5 cm/s; stacks stand to 10 km and one fell at 100 km. The AOT publish gave 0 warnings (exe 1.2 MB plus 2.2 MB `jolt.dll`), using BRUTAL's table layer filters and no `Managed*` callbacks. Other sessions' builds ran at the same time, so thread-pool p99s reached 15 to 35 ms; medians agreed across four runs. A temporary workflow on the spike branch ran Linux (ubuntu-latest, Xeon 6975P-C, 4 vCPUs) and a windows-latest runner (EPYC 9V74), and they agreed. Both printed the same configuration string. A plus optimize took 0.18 and 0.23 ms, with first steps 1.18x and 1.25x; A's first step was 2.04x and 2.18x; B took 0.21 and 0.26 ms. AOT gave 0 warnings on both. The distance probe matched across OSes digit for digit, which the missing deterministic define does not guarantee. Not measured: `CharacterVirtual`, constraints and kinematic bodies through a shift, native allocations, more than 200 static bodies, and a double-precision build. The spike code was never merged; it lives on branch `spike/m2-jolt-rebase`.

### 1c. Spike: import toolchain

- **The sample's Assets**, which ship, so they live under `samples/CaelithasKingdoms/` and not in the spike:
  - CC0 ground textures from a CC0 texture library;
  - one glTF model from Khronos glTF-Sample-Assets with a CC0 licence (for example Avocado; check its licence file);
  - one CC0 Ogg Vorbis file.

  Each gets a Provenance entry naming its source, author, licence and URL.
- `spikes/m2-import/`:
  - Encodes the sample's CC0 textures to BC7 with libktx (UASTC to BC7) and with bc7enc_rdo, and compares PSNR, time and licences.
  - Publishes a NativeAOT probe that decodes an Ogg Vorbis file with NVorbis and a zstd stream with the BCL `ZstandardDecoder`, on both OSes, with zero warnings.
- Answers ([assets.md](../design/assets.md#open-questions)):
  - Which BC7 encoder `Cook` uses.
  - Whether NVorbis is AOT-safe.
  - Whether the BCL zstd works under NativeAOT.
  - If NVorbis fails, the fallback: our own binding to the `stb_vorbis` C source, built for both OSes.
- Research first: the libktx native packaging for Windows and Linux; whether BRUTAL ships libktx; CC0 sources for textures and sound, and how each states its licence.

**Result:** answered in [assets.md](../design/assets.md) and [asset-import-toolchain.md](../research/asset-import-toolchain.md).

- **BC7 encoder.** `Cook` encodes with bc7enc_rdo (MIT or Unlicense) at `-u4`, with no RDO.
  - Colour: it beat libktx's PNG to UASTC to BC7 by 1.7 dB, at 46.5 against 44.8 dB averaged over the sample's three textures, and took about 250 against 400 ms per 1k map.
  - Normal maps (BC5): its `rgbcx` reached 43.0 dB, and UASTC to BC5 only 34.8.
  - Built with `-ffp-contract=off`, its bytes are the same with GCC on Linux and MSVC on Windows. Without that flag they differed.
  - It needs our own native build. Upstream also lacks `<cstdint>` for GCC 13.
- **libktx.** BRUTAL.Ktx.Native ships it for win-x64 and linux-x64 (KTX-Software 4.4.0, Basis Universal 1.16, no etcdec). It stays only to transcode `KHR_texture_basisu` sources at import.
- **NVorbis and zstd under NativeAOT.** Both are AOT-safe. A NativeAOT probe published with 0 AOT, trim or build warnings on Windows and Linux. It decoded Ogg with NVorbis 0.10.5 and with the ShyRed.NVorbis fork, with PCM identical across OSes and within 3e-7 of ffmpeg. It round-tripped the BCL `ZstandardEncoder`, `ZstandardDecoder` and `ZstandardStream`.
  - The fork allocates nothing on a steady-state decode; upstream allocated 357 KB for 1 s of audio.
  - Both decode 448 frames past the granule length, which M6 must trim.
  - The stb_vorbis fallback was not needed.
- **Sample Assets.** They live in `samples/CaelithasKingdoms/assets/`, the folder `Cook` packs, with a `provenance.json` that `NoticeTests` now checks like the engine's:
  - three Poly Haven 1k JPEG Surface texture sets (rock, mud, grass, each colour and normal);
  - Khronos's Avocado (`.glb`);
  - Kenney's `scroll_003.ogg`.

  All are CC0 and unmodified, 13.1 MB together, of which Avocado is 8.1 MB. They are stored in Git LFS ([testing-and-ci.md](../design/testing-and-ci.md#ci-and-cd)).
- The spike code was never merged. Its branch is `spike/m2-import`.

### 2. Generator core

- In `Core`, headless, as [procedural.md](../design/procedural.md) and [ADR 0006](../adr/0006-pure-deterministic-generators.md) describe:
  - `Seed` with `Derive` and `At`;
  - `Generator<TRecipe, TOutput>` and `GenContext`;
  - Recipe hashing to a 128-bit key;
  - a Golden Test helper in `Testing`.
- `DetMath`: fdlibm-derived `Sin`, `Cos`, `Exp`, `Log`, `Pow`, `Asin`, `Atan2`, `Sinh` and `Cosh`, written fresh from fdlibm's permissive sources, with its notice. It uses no fused multiply-add. The `CE0003` code fix rewrites `Math.*` calls to it.
- Measured:
  - A golden hash over 1e6 inputs per function is equal on every CI OS.
  - Maximum error in ULP against `Math` in double.
  - Nanoseconds per call against `Math`, recorded in Bench.
- Updates [procedural.md](../design/procedural.md) (the added functions) and [api-guidelines.md](../design/api-guidelines.md) (the `CE0003` code fix ships now).
- Answers ([procedural.md](../design/procedural.md#open-questions)): how fast exact `sin` and `exp` are.
- Research first: argument reduction for large inputs (Payne–Hanek against Cody–Waite) and what .NET's JIT may fuse or reorder in Release.

- **Result:** in `Core`, headless: `Seed` (`Derive` a keyed hash, `At` SplitMix64, both pinned by a golden), `Generator<TRecipe, TOutput>` with `Key(recipe)` (128 bits of SHA-256 over Id, Version and `IRecipe.Write`'s canonical bytes, no allocation up to 256 bytes), `GenContext` (cancellation and a `GenScratch` whose size is the memory budget; the plan's "progress budget" became that) and `DetMath` in `CaelithasEngine.Core.Maths`. `GoldenTest.Check` in `Testing` runs a Generator twice, the second time on a dirtied stack, and names the fix when the hash or the Version is stale (`CE0004`'s hint). `DetMath` ports FDLIBM 5.3 from netlib (Sun's notice, SPDX `SunPro`) with Cody–Waite and Payne–Hanek reduction, so Sin and Cos are exact at every exponent; `Atan` came for free. Research in [deterministic-maths.md](../research/deterministic-maths.md): RyuJIT never contracts `a*b+c` or reassociates, and it found an fdlibm `pow` rounding worth 247 ulp for |y| > 2^31 near x = 1, fixed here. `Pow` follows C99 for `1^y` and `(-1)^±∞`. The `CE0003` code fix lives in a new `CaelithasEngine.Generators.CodeFixes`, because Workspaces must stay out of the analyzer assembly (RS1038), and ships beside the analyzers in Core's package.
- **Measured:** golden hashes over 1e6 inputs per function, equal in Debug and Release on Windows; PR CI checks Linux, and the `windows` label checks Windows. Maximum error against `Math` (Windows UCRT): 1 ulp for Sin to Atan2, asserted at 2 on each CI OS. Sinh and Cosh are checked against correctly rounded `decimal` values, because glibc and UCRT each err by an ulp near overflow: within 1 ulp, or 2 past 709.78. Bench on a Ryzen 7 9800X3D, DetMath against Math in ns: Sin 5.9/3.7, Cos 5.8/3.7, Exp 4.2/2.3, Log 4.1/2.8, Pow 23.5/8.4, Asin 3.1/3.5, Atan2 5.1/6.4, Sinh 7.2/5.4, Cosh 5.0/4.3, Sin of 1e10 to 1e300 82.8/9.0. That answers [procedural.md](../design/procedural.md)'s question: exact sin and exp are fast enough for per-sample noise on a 4k texture (4096² sines take about 0.1 s on one core), so no table variant. `Key` and a Generator writing scratch allocate nothing. Eleven new test methods: the slice adds four modules (Seed, the Generator contract, DetMath, GoldenTest) and a code fix. Not done: no C build cross-checks the bits against fdlibm (no compiler here; the ULP test against each OS's libm bounds the error instead), `Random` has no CE0003 fix, and no golden ran under NativeAOT.

### 3. Positions, time and frames

- In `Universe`, headless:
  - `UniverseTime`: `long` microseconds, owned by the Authority, with a time-warp rate.
  - `UniversePosition`: a frame id plus `double3`, with a `long3` Sector at galaxy scale.
  - The Reference Frame chain: root, Galaxy, Star System, planet inertial, moon inertial, body-fixed, then Zone. Conversions are composed from the nearer frame and cached per Tick.
  - Zones: create, rebase at 1 km drift, split, merge and retire, with no physics. A Zone is its origin and its members.
- Creates `tests/CaelithasEngine.Universe.Tests`.
- Measured:
  - a frame round trip under 1 µm;
  - frame conversion allocates nothing;
  - a Zone script test;
  - conversion cost per Tick for 1,000 entities, in Bench.
- Research first: how Kitten Space Agency and Kerbal Space Program document their frame chains; the ICRF and body-fixed rotation conventions (IAU WGCCRE).

### 4. Rails

- In `Universe`:
  - `KeplerSolver`: Danby's quartic with a start of `M + 0.85e·sign(sin M)`, `|dE| < 1e-12`, a cap of 12 iterations and a bisection fallback. A hyperbolic branch starts from `asinh`. It rejects `0.999 < e < 1.001`. Budget: under 200 ns per body, in Bench.
  - Physical or pinned orbits, per [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md). A physical orbit takes masses and semi-major axis, and Kepler's third law gives the period. A pinned orbit states its period and size directly. Both are pure functions of Universe Time.
  - Body rotation, axial tilt and tidal lock.
  - The local altitude and azimuth of the sun and moon from a surface point.
  - The moon phase angle.
  - A rise search: find a place and time where the moon rises a set time before the sun.
- Measured:
  - the Kepler residual under 1e-14 over `e` from 0 to 0.999;
  - a hash of 1e5 positions equal on every CI OS;
  - energy conserved to 1e-12 over 1,000 years;
  - an equatorial zero-tilt sunrise at a quarter day ± 2 min;
  - the rise search lands within 1e-4° of the horizon, for a physical and a pinned orbit.
- Research first: check the JPL approximate-positions terms of use before using them as golden orbits; refraction and the sun's semi-diameter in the rise condition.

### 5. Star System generation

- A stellar population module, shared with slice 6:
  - Kroupa IMF with lifetime weighting and giants;
  - Eker 2018 mass–luminosity, radius and temperature relations.
- `StarSystemGenerator` from `(star id, GenVersion, SystemBrief)`:
  - Kopparapu habitable zone.
  - Planets spaced 10 to 20 mutual Hill radii apart.
  - Moons between the Roche limit and 0.4 Hill radii.
- Pins, per [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md): `SystemBrief` can pin any derived value, such as a moon's apparent size, orbital period, inclination, a body's day length or tilt. A pinned value wins.
- Constraint checks: Roche limit, Hill stability, a moon's period against the body's sidereal day (so it rises in the east), and the habitable zone. Each result says the check held, or names the pin that broke it. A game decides which broken checks are errors.
- `SkyFeature(Home, Moon, size)`: physically the moon can reach 2°–4°. The sample's Recipe pins about 5° and our moon's sidereal period of 27.3 days, and accepts the Roche and Hill checks it breaks. Up to 16 seeded attempts per constraint, then the unmet constraint is reported.
- Measured:
  - a golden Star System hash per `GenVersion`;
  - the constraints hold for at least 95% of 10,000 seeds, for a physical Recipe and for the sample's pinned one (a `Slow` test);
  - a golden hash for each of those two Recipes;
  - generation time per system, in Bench.
- Updates [universe.md](../design/universe.md) (pins, constraint checks, the physical moon range) and [sample-game.md](../design/sample-game.md) (pre-dawn moonrise).
- Research first: check Kopparapu's coefficients and the tidal-locking timescale formula (Gladman 1996) at their sources; how other engines and tools with procedural systems (Space Engine, Universe Sandbox) let authors override physics.

### 6. Galaxy and sky query

- `GalaxyGenerator`:
  - **Sectors:** 8 ly cubes, seeded by `hash64`.
  - **Density:** an exponential disk plus a bulge, with spiral arms as a density modulation, as [universe.md](../design/universe.md) designs.
  - **Counts:** Poisson per Sector.
  - **Population:** slice 5's stellar population module.
- `GalaxySky.Query(position, magLimit, Span<SkyObject>)`:
  - applies a bolometric correction and extinction;
  - turns far Sectors into glow tiles;
  - takes Recipe parameters for star density, magnitude limit and glow strength, per [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md), so a game can ask for a richer sky than the physical one;
  - stores each star in 16 bytes: direction, log flux at the observer and colour index. [universe.md](../design/universe.md) said absolute magnitude, so this slice updates it.
- An offline 64-entry blackbody-to-linear-colour table, from CIE 1931 and Planck's law, with a test that regenerates it.
- Measured:
  - golden Sector hashes;
  - with physical parameters, the all-sky count to magnitude 6.5 is within ±20% of 9,100;
  - 5,772 K comes out near white and 3,000 K red-dominant;
  - a 1e6-sample IMF histogram is within 1% of Kroupa's segment masses;
  - a query takes under 1 ms, in Bench.
- Answers ([universe.md](../design/universe.md#open-questions)): is 8 ly the right Sector size? Measure the query cost.
- Research first: Milky Way disk and bulge scale lengths and heights from a primary survey paper; a simple dust model for extinction along the disk.
