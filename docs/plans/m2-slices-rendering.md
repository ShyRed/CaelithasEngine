# M2 slices: Views, terrain, sky and the dawn sample

Status: slice 16 done · Slices 12 to 20 of the [M2 plan](m2-a-world-to-stand-on.md). Slices 1a to 2 are in [m2-slices.md](m2-slices.md), 3 to 6 in [m2-slices-universe.md](m2-slices-universe.md), and 7 to 11 in [m2-slices-assets.md](m2-slices-assets.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 12. Views and depth

- In `Rendering`:
  - **Camera and View:** a `Camera` and a `View` (one camera into one target). The camera origin is a Universe Position.
  - **Camera-relative transforms:** model-view is built in double on the CPU and uploaded as hi/lo float offset pairs (slice 1a), with a view matrix that holds rotation only.
  - **Depth:** a reversed-Z, infinite-far, `D32_SFLOAT` depth target in the render graph, the first 3D target. The sky draws at clip z = 0 with `GREATER_OR_EQUAL`, as slice 1a picked.
  - **Meshes:** a minimal mesh draw path with vertex and index buffers, a test mesh, and one directional light.
- Measured:
  - a lavapipe golden of a test scene at 1 m, 6,400 km and 1 AU from the origin that matches within the screenshot tolerance;
  - a depth readback with no order swaps;
  - a steady-state Frame allocates nothing.
- Answers: none left; slice 1a recorded the sky's depth compare in [rendering.md](../design/rendering.md#camera-relative-rendering-and-depth).
- Research first: how Views share Frame resources in Unreal and Godot (per-View against shared passes); Slang push constants against a uniform ring for per-draw data.

**Result:** in `Rendering`, `Camera` (a Universe Position, a `doubleQuat` in glTF axes, field of view, near plane), `View` and `ViewArea` from `Renderer.AddView`, `CameraView` and `CameraRelative` (the camera path as pure functions), `Renderer.DepthTarget` (`D32_SFLOAT`, reversed-Z, infinite far), the graph's `DepthWrite` and `DepthTest` accesses with per-format barrier aspects, and the `views` pass with `Mesh`, `MeshInstance`, one `DirectionalLight` and a sky fill at clip z = 0 (`GREATER_OR_EQUAL`, writes off). Splitscreen works: Views share the pass and both targets, set their own viewport and clear depth over their own area, so they may overlap. [Research](../research/views-and-depth.md): Unreal shares shadow depths per view family and Godot renders them per viewport, so shared work keys on the Zone; per-draw data fits one push constant block (112 bytes, under Vulkan's 128-byte floor) with per-View constants in a per-frame-slot ring reached by device address; Slang's pointer in the push block compiles to `PhysicalStorageBuffer64` as the research asked. One design change from the spec's wording: the hi/lo offset stays in the camera frame's axes and the rotation-only view matrix applies last on the GPU, because rotating the offset on the CPU would rotate it and the mesh by differently rounded matrices (about 6e-8 × the distance from the mesh origin). Design: [views-and-depth.md](../design/views-and-depth.md#camera-relative-rendering), split out of rendering.md.

- **Measured:** the CPU mirror of the shader's float maths against an `Int128` oracle, 20,000 cases: under 2.5e-3 px at 4K from 0.1 m to 1 AU with the camera within 1e9 m of its frame's origin and the mesh origin up to 4 km away; dropping the low half fails at 0.17 px. Reversed-Z depth is `0.1 / d` to 1e-6 from 0.1 m to 1 AU, and 5 cm is clipped. On the RTX 5090: two Views of the test scene with the Zone 1 m, 6,400 km and 1 AU from its Star System's origin match each other within the screenshot tolerance; a steady Frame with two Views and five meshes allocates nothing; the depth readback over eight bands from 0.2 m to 1 AU keeps the nearer of two quads 1e-5 apart in either draw order, at exactly `0.1 / d` within 1e-6, with 0 where nothing drew, also under an inset View; a View that cannot draw (no frame chain, a disposed mesh, a camera in a Sector, a removed frame) throws before the Frame acquires its image, and the next Frames present; zero validation errors. Lavapipe (Mesa 26.2.4, LLVM 22.1.2, nightly run 49013718431) passed the depth readback and gave the golden, which differs from the RTX 5090's screenshot by at most 1/255 in any channel. Not done: per-View cull and Hi-Z, a View per window or eye, shadows, `DepthTest` users, a NativeAOT run. Known limits until the Extract carries frame transforms: `Renderer.Frames` must be a Reference Frame chain only the main thread touches, never the Authority's (`ReferenceFrames` is not thread-safe, and `Between` writes its cache), so a game whose frames live on the Authority keeps its meshes in the cameras' frames. Slang emits no `NoContraction` for the `precise` hi/lo sum; the 1 AU screenshot guards it.

### 13. Cube-sphere and Detail Levels

- In `Universe`:
  - **`ISurface`:** the seam, with `Bounds`, `Estimate`, `Build` and `Sample`, as [universe.md](../design/universe.md) designs it.
  - **Mapping:** S2's quadratic cube-to-sphere mapping, in direction space. Edge and corner vertices come from one canonical route, so they match bit for bit across faces.
  - **Nodes:** `NodeId(face, level, x, y)` with neighbour lookup across faces.
  - **CDLOD selection:** by screen-space error, computed in double.
  - **Balancing:** a pass that keeps neighbouring levels within 1.
- The mapping, nodes, selection and balancing are pure functions.
- Measured:
  - property tests: shared edge vertices are identical, every selection is balanced, and no T-junction is left;
  - selection over 20 levels takes under 0.2 ms and allocates nothing.
- Research first: read Strugar's CDLOD paper for the morph-range rules on a sphere; S2's face and cell numbering.

**Result:** in `Universe`, headless, in the new [universe-surfaces.md](../design/universe-surfaces.md): `ISurface` (`Radius`, `Bounds` as a `HeightRange`, `Estimate`, `Build` into a caller-owned `SurfaceChunk`, `Sample`), `CubeSphere` (S2's faces and quadratic projection), `NodeId` with exact neighbours across faces, and `DetailSelector`. Shared edge and corner vertices are bit-identical by one canonical route, with no owner table: exact binary lattice fractions, a projection odd to the bit, axis-order normalisation, and no negative zeros. Selection splits by screen-space error in double. Balancing is one rule inside it: a Node splits only if its four same-level neighbours exist. That costs a few operations per Node with no search. Each `SelectedNode` flags edges facing coarser and finer Nodes, so the renderer can close every crack. [Research](../research/cube-sphere-lod.md): CDLOD's data uses a range ratio of 2 and morphs over the last 15 to 30 %. Its selection never enforces the one-level rule, only a debug check that the farthest point stays inside the coarser level's morph start. The paper says nothing about spheres. S2 is Apache-2.0; its formulas are restated, no code copied. With honest bounds, selection by error alone is balanced only up to about 8 px. So the property test covers 3 to 64 px and adds a 50 km spike to the bounds, and it fails if the rule is removed. Measured: CsCheck properties for bit-identical edges across faces and the 8 corners, round trips through face coordinates, and selections from 1 m to 30,000 km up that cover the sphere once, stay balanced, leave no T-junction and meet the error target. At up to 4 px, every Node also stays inside the coarser level's morph start (worst 0.94). `Surface.Select20Levels` in Bench takes 195 µs and 0 B for 3,675 Nodes: 2 m above a 6,000 km body, 1080p, 60°, 4 px, the whole sphere. That meets the 0.2 ms budget with little margin, and only because the Bench Surface's `Bounds` costs almost nothing. A terrain `Bounds` at about 20 ns over the about 4,900 calls would add about 100 µs and break the budget, so slice 14 should measure it. Bench does not run in CI, so nothing enforces the budget. Selection culls nothing; frustum or horizon demotion would cut the Nodes about threefold and is left as an open question.

### 14. Terrain Surface

- In `Procedural`:
  - **Noise:** deterministic CPU gradient noise and fBm, counter-based and in `DetMath` arithmetic. The Slang copy and its parity probe wait for M3.
  - **`TerrainSurface`:** heights and normals as pure functions of direction. Continents come from low-frequency noise only; plates, erosion, rivers and biomes come later.
  - **Surface Chunks:** 65 × 65 height samples plus a border, a normal tile, and a double origin with float vertices.
  - `TerrainSurface` implements slice 13's `ISurface`.
- The generation scheduler, built on slice 7's priority queue: nearest first, below normal priority, with cancellation. Integration costs about 1 ms per Frame.
- Measured:
  - golden Surface Chunk hashes on both OSes;
  - building a Surface Chunk allocates nothing;
  - build time per Surface Chunk, in Bench;
  - cancelled Surface Chunks never integrate.
- Research first: OpenSimplex2's licence and design against gradient noise with derivatives (Quilez); the 2D simplex patent status (expired, check).

### 15. Terrain rendering

- In `Rendering`:
  - **Mesh:** one shared grid mesh, with heights from a tile pool of 1,024 slots, about 70 MB.
  - **Morph:** a 3D per-vertex morph over the last 20 to 25% of each range.
  - **Streaming:** Surface Chunk streaming by screen-space error, at most 8 Surface Chunks integrated per Frame, with LRU eviction by node.
  - **Ground camera:** a camera that walks the ground by `ISurface.Sample`, with no physics.
- Measured:
  - a lavapipe Scripted Run flies from orbit height to the ground and walks, with zero validation errors and a golden at the ground;
  - no cracks in a wireframe golden;
  - the terrain Surface's GPU time on the local GPU.
- Research first: the tile pool layout (array texture against bindless); how CDLOD implementations hide morph popping at the far range.

### 16. Atmosphere model

- In `Universe`: `IAtmosphere` and `AtmosphereDesc`. `AtmosphereDesc` gains Mie absorption, the phase g, the ozone layer shape and the ground albedo.
- In `Procedural`:
  - **Recipe derivation:** an Atmosphere Generator derives an `AtmosphereDesc` from a Recipe, with clamps.
  - **CPU reference:** a C# double-precision version of Hillaire's transmittance, multi-scatter and sky-view tables.
  - **Units:** lux and cd/m² on the CPU.
- Creates `tests/CaelithasEngine.Procedural.Tests`.
- Measured:
  - Earth parameters reproduce the paper's values;
  - golden table hashes;
  - the clamps keep every Recipe in range, checked by a property test.
- Research first: get the Hillaire 2020 paper's own PDF for LUT parametrisations; the original Bruneton 2008 paper.

**Result:** in `Universe`, `IAtmosphere` and `AtmosphereDesc` (with Mie absorption, phase g, an `AbsorberLayer` tent and ground albedo; `AtmosphereDesc.Earth` is Hillaire's Table 1). In `Procedural`, headless: `AtmosphereGenerator`, anchored at Earth (ideal-gas ratios, Pins win, clamps reported per value as `AtmosphereClamps`, Pins apart); `AtmosphereReference`, the double-precision oracle with `DetMath` exponentials; and `AtmosphereTablesGenerator`, so the tables get Golden Tests. [Research](../research/atmosphere.md#6-primary-sources-slice-16) at the primary sources: Table 1 misprints Mie absorption (4.40e-6 for the code's 0.444e-6); Hillaire's code skips Bruneton's half-texel rule on transmittance, and its fixed steps cover (N − 0.7)/N of a ray. So the reference applies the rule on every table and marches segments ending at `t_max (s/n)²`, sampled at their middles. [atmosphere-and-sky.md](../design/atmosphere-and-sky.md), split out of rendering.md, says which tables are per body and which per View. Epic's MIT and Bruneton's BSD-3 notices ship with `Procedural`.

- **Measured:** Earth's Recipe gives Table 1 bit for bit. Zenith transmittance is within 2.3e-4 of the closed form (uniform steps: 9.8e-4), and every texel within 1.2e-3 of 20 times the steps (uniform: 3.1e-3). Earth with the sun 60° up: 112 klux on the ground from 128 klux, zenith 1.23 kcd/m², blue sunrise transmittance 5.2e-5, multi-scattering +77 % at the horizon; the sunset glow's red/blue is 38 against 0.51 overhead. The paper's RMSE numbers need its exposure and path tracer, so they stay loose bounds. The clamps hold for any doubles, NaN, infinities and Pins included, and flag every value that differs from the Recipe (CsCheck). Golden hashes for two Recipes and two table sets (noon, dawn) match in Debug and Release on Linux and Windows; the table goldens are `Slow`, so nightly. Bench (Ryzen 7 9800X3D, one thread, 0 B): transmittance 17.6 ms, multi-scattering 101.7 ms, sky-view 55.5 ms; a table Golden Test row takes 0.35 s in Release, 3 s in Debug. Not done: `Wind`, the aerial-perspective table (slice 17), a NativeAOT golden run.

### 17. Sky rendering

- In `Rendering`:
  - **Pre-exposure:** the FP16 Scene Target is pre-exposed with a fixed `Exposure.Ev100`, and exposure is applied there. [hdr-output.md](../design/hdr-output.md) gets updated to say so.
  - **Shared tables:** GPU transmittance and multi-scatter tables per body.
  - **3D targets:** 3D and storage targets in the render graph. [render-graph.md](../design/render-graph.md) gets updated.
  - **Per-View:** the sky-view table and aerial perspective froxels, 32³ at 4 km a slice.
  - **Composite:** sky composite and aerial perspective on slice 12's test scene.
- Measured:
  - GPU tables match the CPU reference by a PSNR floor on lavapipe;
  - Atmosphere GPU time on the local GPU (target 0.3 ms);
  - a dawn golden on lavapipe.
- Research first: froxel depth distribution for ground views; how Unreal handles the Scene Target's pre-exposure with FP16 overflow at the sun.

### 18. Sky Objects

- In `Rendering`:
  - **Sun disc:** with limb darkening, clamped below FP16's range.
  - **Moon:** a disc with phase, Lommel–Seeliger shading and earthshine, from `E = E_sun · p · (R/d)² · Φ`.
  - **Stars:** from `GalaxySky.Query`, as energy-conserving Gaussian splats in HDR. Transmittance gives extinction, plus a contrast fade at dawn.
  - **Galaxy glow:** the band from far Sectors.
  - **Brightness multipliers** for moonlight, starlight and the galaxy glow, per [ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md). Values stay in lux and cd/m², so exposure and HDR keep working. A 5° moon reflects about 100 times the light of ours, and the multiplier makes that a choice.
- Measured:
  - full-moon illuminance within 10% of 0.31 lux for a physical moon of lunar size, with multiplier 1;
  - star splats conserve energy under sub-pixel motion, checked by a property test on the CPU splat;
  - a night golden on lavapipe.
- Research first: the moon's opposition surge and albedo for a generated moon; star twinkling (and whether reduced motion turns it off).

### 19. Exposure and dawn

- **Aerial perspective** on the terrain Surface, from slice 17's froxels.
- **Exposure:** histogram auto exposure with adaptation speeds for dark and light, clamped to a range per scene, and a setting for a fixed EV.
- **Dawn tuning:** tune the scene from dusk to dawn: stars visible at night, the moonrise readable, and the sun not clipping at sunrise.
- **HDR checklist:** gains a dawn scene with paper white for the UI, sun highlights below peak, and the SDR fallback.
- Measured:
  - exposure converges within a set number of Frames on a scripted light step;
  - the auto exposure histogram allocates nothing;
  - goldens at night, at moonrise and at sunrise.
- Research first: the luminance histogram in compute (Unreal, AMD's FidelityFX luminance pyramid); eye adaptation curves for night vision.

### 20. Dawn sample

- `CaelithasKingdoms.Game`:
  - **Play:** generates the Universe from the sample's Recipe and puts the player on the home body before dawn, at the place and time from the rise search.
  - **The moon:** the Recipe pins its apparent size (about 5°) and our moon's period, and sets the moonlight multiplier. Both are tuned by eye on the local GPU, and the slice note records the values.
  - **Controls:** the ground camera walks by Actions, and a time-warp Action exists.
  - **Assets:** the cooked `.cpack` gives the ground textures and one glTF model on the ground.
  - **Back to the menu:** Escape or Start opens a pause Screen with Resume, Settings and Main menu.
- The exit criterion's Scripted Run in the nightly `gpu-tests` job. The Game stays in `aot-publish`. The HDR checklist's dawn scene is run on the local GPU.
- Measured on the local GPU at 2560 × 1440: a dawn Frame within 4 ms GPU and 4 ms CPU, the terrain Surface within 1 ms GPU, and the Atmosphere within 0.3 ms GPU.
- Answers ([testing-and-ci.md](../design/testing-and-ci.md#open-questions)): how long the dawn Scripted Run takes on lavapipe.
- Research first: how other games present a time-of-day start (skip, fast-forward, a calm first minute); motion comfort for walking cameras on curved ground.
