# Research index: M2

Part of the [research index](README.md). Claims tagged [M] still need checking against their source. Add a new write-up as one row, in alphabetical order, so parallel changes do not collide.

| Write-up | Covers |
| --- | --- |
| [asset-import-streaming.md](asset-import-streaming.md) | Streaming, testability, consequences for M2, the toolchain spike |
| [asset-import-toolchain.md](asset-import-toolchain.md) | BC7 and BC5 encoders measured, NVorbis and zstd under NativeAOT, CC0 sources |
| [asset-import.md](asset-import.md) | GlTF, KTX2, PNG and Ogg import, licences |
| [atmosphere.md](atmosphere.md) | Hillaire tables, absolute units, exposure, the moon and stars |
| [auto-exposure.md](auto-exposure.md) | Unreal's histogram eye adaptation, MiniEngine's histogram, FidelityFX SPD, Filament's EV100, dark and light adaptation of the eye, EV100 for day, twilight and night |
| [cook-keys.md](cook-keys.md) | How Unreal's DDC, Godot's `.import` files, Unity and Bevy key and invalidate imports; content hashes and Git LFS oids |
| [cube-sphere-lod.md](cube-sphere-lod.md) | CDLOD's ranges, morph and safe condition at the source; S2's faces, projection, cell numbering and neighbours |
| [cube-sphere-terrain.md](cube-sphere-terrain.md) | Cube-sphere mappings, CDLOD, chunk budgets |
| [dawn-sample.md](dawn-sample.md) | Day length and time warp in shipped games, where a morning should start, walking speed, turning, head bob and field of view for motion comfort |
| [deterministic-maths.md](deterministic-maths.md) | Fdlibm's Cody–Waite and Payne–Hanek reduction, what the .NET JIT may fuse or reorder, DetMath's accuracy |
| [galaxy-and-sky.md](galaxy-and-sky.md) | Milky Way discs, bulge and arms, local star density, dust, bolometric corrections, magnitude to lux, CIE colour data licences, bright-star counts |
| [gltf-import.md](gltf-import.md) | GLB layout, accessor and alignment rules, the extensions, CC0 and CC BY sample models, glTF-Validator checks worth porting |
| [gpu-upload.md](gpu-upload.md) | `minImageTransferGranularity`, queue family ownership transfers, mip choice in Unreal and id Tech, `VK_EXT_memory_budget` on lavapipe, the Asset Cache budget |
| [jolt-rebasing.md](jolt-rebasing.md) | Rebasing a single-precision Jolt scene: options, broadphase, BRUTAL's build |
| [orbits-and-star-systems.md](orbits-and-star-systems.md) | Kepler solving, exact maths, Star System and Galaxy generation, star colours |
| [packs-and-ktx2.md](packs-and-ktx2.md) | Memory-mapped files under NativeAOT, KTX2 level layout, zip against `.cpack` measured, SharpFuzz under .NET 11 |
| [precision-and-rebasing.md](precision-and-rebasing.md) | Float, double and fixed-point error to 100 kly, reversed-Z |
| [rails.md](rails.md) | Danby's solver and starters, refraction and semi-diameter at the horizon, JPL's approximate elements as golden data |
| [reference-frames.md](reference-frames.md) | How Kerbal Space Program and Kitten Space Agency chain frames, ICRF, the IAU pole and prime meridian convention |
| [sky-objects.md](sky-objects.md) | The Moon's albedo, phase law and earthshine, twinkling and reduced motion, solar limb darkening, star splats and the eye's contrast threshold |
| [sky-rendering.md](sky-rendering.md) | Froxel depths for ground views, pre-exposure and FP16 overflow, storage images on lavapipe |
| [star-systems.md](star-systems.md) | Kopparapu's erratum coefficients, Gladman's despin time, Eker, Kroupa, moon stability, planet spacing, and how SpaceEngine and Universe Sandbox let authors set derived values |
| [terrain-noise.md](terrain-noise.md) | OpenSimplex2 against gradient noise with derivatives, the simplex patent's expiry, `pcg3d` and counter-based hashing |
| [terrain-rendering.md](terrain-rendering.md) | The Tile Pool as a storage buffer against an array texture or bindless, hiding CDLOD's far morph, float precision of Node-relative vertices on a planet |
| [texture-import.md](texture-import.md) | SRGB-correct mips, box against Kaiser, normal-map mips that keep length, BC6H encoders and licences, building a native encoder for CI |
| [views-and-depth.md](views-and-depth.md) | What Views share in Unreal and Godot, push constants against a ring for per-draw data, the reversed-Z infinite projection |
| [watertight-terrain-edges.md](watertight-terrain-edges.md) | Why per-Node float offsets crack, GPU RTE's hi/lo encoding in Cesium and Unreal, snapped origins, SPIR-V contraction and identical results |
