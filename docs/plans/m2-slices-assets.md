# M2 slices: Asset import and streaming

Status: slices 7, 8a and 8b done · Slices 7 to 11 (with 8a and 8b) of the [M2 plan](m2-a-world-to-stand-on.md). Slices 1a to 2 are in [m2-slices.md](m2-slices.md), 3 to 6 in [m2-slices-universe.md](m2-slices-universe.md), and 12 to 20 in [m2-slices-rendering.md](m2-slices-rendering.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

Slices 7, 8a and 8b, all done, are in [m2-slices-streaming.md](m2-slices-streaming.md).

### 9. Texture and Ogg import

- Texture importer (in `Cook`):
  - PNG, JPEG and Radiance HDR through BRUTAL.Stb;
  - deterministic mips, sRGB-aware;
  - BC7 for colour, BC5 for normals and BC6H for HDR, with the encoder slice 1c picked;
  - output as KTX2 with zstd.
- `KHR_texture_basisu` sources are transcoded to BC7 here, never at load.
- Ogg Vorbis is imported unchanged. The importer validates the stream with the decoder slice 1c picked, inside `Cook` only, and writes its length and channel layout to the metadata. The run-time decoder waits for M6.
- A SharpFuzz target for the Ogg page and header parser.
- Measured:
  - importer golden hashes;
  - PSNR floors per format;
  - import time per megapixel.
- Research first: sRGB-correct mip filtering (box against Kaiser); normal-map mips that keep length; BC6H encoders and their licences.

### 10. glTF import

- Our own glTF 2.0 and GLB reader, with source-generated `System.Text.Json` and no reflection. It handles:
  - the core spec;
  - `KHR_mesh_quantization`, `KHR_texture_transform`, `KHR_materials_emissive_strength` and `KHR_texture_basisu`;
  - `EXT_meshopt_compression`, decoded with BRUTAL.MeshOptimizer.
  - It rejects Draco with a clear error.
- Mesh cooking:
  - vertex cache and fetch optimisation;
  - meshlets for later;
  - a cooked mesh format with bounds;
  - glTF materials mapped onto the engine's material description.
- Fuzz targets for the JSON, the GLB chunks and the accessors join the nightly `Fuzz` job.
- Measured:
  - goldens on a set of Khronos glTF-Sample-Assets, each with its licence recorded (DamagedHelmet is avoided);
  - reading a 10 MB GLB allocates only its output buffers.
- Research first: the GLB byte layout and alignment rules at the spec; which glTF-Sample-Assets models are CC0 or CC BY; the glTF-Validator's checks worth porting.
- **Result:** the `gltf` Importer in `Cook` reads glTF and GLB with our own reader and cooks each model into one **Cooked Mesh**, `<name>.mesh`, read by the new `MeshFile` in `Core`; **Cooked Mesh**, **Submesh** and **Meshlet** are glossary terms. Decisions are in [asset-cook.md](../design/asset-cook.md#gltf-importer); research in [gltf-import.md](../research/gltf-import.md).
  - **Reader:** source-generated JSON (depth 64); GLB chunks, buffers, views, accessors, sparse accessors, nodes and scenes all checked in 64-bit before any read, ported from the glTF-Validator's checks. Extensions: the four KHR ones the slice names, plus `EXT_meshopt_compression` and `KHR_meshopt_compression` through BRUTAL.MeshOptimizer's decoders and filters. `KHR_meshopt_compression` was added because MeshoptCubeTest, the only licensed meshopt sample, uses it. A required Draco extension is refused with a message that names gltfpack.
  - **Cooking:** the default scene flattened into one mesh with transforms baked in, then welded, put in vertex-cache and fetch order, and cut into meshlets (64 vertices, 124 triangles) with sphere and cone bounds. Materials keep the metallic-roughness set, emissive strength, alpha, double-sided and per-slot texture transforms. Embedded images are added as they are; with `KHR_texture_basisu` the material names the KTX2 image.
  - **Cook:** `IImporter.FindDependencies` lets a `.gltf` name its `.bin` files, whose SHA-256s enter its key and the lock's `dependencies`, so a changed `.bin` makes it stale. `.glb`, `.gltf` and `.bin` left `CopyImporter`. The sample's `avocado.glb` (8.1 MB) now cooks into a 39 KB `avocado.mesh` and its three PNGs, and the lock is committed.
  - **Measured:**
    - reading a 10 MB GLB of 280,000 vertices allocates 4,152 B beyond its output buffers;
    - `MeshFile.TryRead` allocates nothing;
    - the sample cooks with `--no-cache` in about 0.6 s in Release, start-up included, and a rerun writes the same bytes.
  - **Goldens:** six Khronos glTF-Sample-Assets models (EmissiveStrengthTest, both SimpleSparseAccessor variants, TextureTransformTest, quantized AnimatedMorphCube, MeshoptCubeTest; CC0 or CC BY), plus the Draco Box, which must be refused. They are in LFS with Provenance, and `NoticeTests` now checks third-party test Assets too. Each golden pins its cooked bytes' hash and checks its feature. They carry the new `Lfs` trait, which `lfs-assets` runs and the other jobs skip.
  - **Fuzzing:**
    - the nightly targets `glb`, `gltf` and `gltf-accessors` run on own-work seeds in plain git, with Cook instrumented as well as Core;
    - `GltfFuzzTests` damages the seeds in process, and also swaps JSON numbers for edge values.
    - It found two bugs, both fixed: finite positions under a large node scale overflowed the bounds' float maths, so cooked positions are now limited to ±1e8; and the decode and vertex budgets are now parameters, so damaged counts can't allocate gigabytes.
  - **Tests:** 13 new methods. The change adds four seams (a reader, a file format in `Core`, a dependency in the Cook key, and fuzzing), each tested on its own:
    - 52 rows of damaged or unsupported models;
    - 6 node and primitive kinds;
    - meshopt EXT and KHR against uncompressed;
    - basisu;
    - the allocation test;
    - the goldens;
    - 18 rows of damaged `MeshFile`s;
    - a stale `.gltf` after its `.bin` changed.
  - **Not built:**
    - skins, morph targets, animations, cameras and lights;
    - material extensions beyond emissive strength;
    - MikkTSpace tangents (missing tangents are zero);
    - UV sets past 1.
    - Embedded images wait for slice 9's texture importer, which also transcodes `KHR_texture_basisu`. Until then, the KTX2 dependency is recorded only by the material naming the image.
    - Cross-OS determinism of the meshopt output is checked only by `lfs-assets`, which cooks on Linux and compares the lock with the Windows-made one.

### 11. GPU upload and residency

- In `Rendering`:
  - **Uploads:** a staging ring with an upload budget of 8 MiB and 2 ms per Frame. The transfer queue is used if the device has one; otherwise the graphics queue. Ownership transfers follow the Vulkan rules.
  - **Loaders:** mesh and texture loaders for Handles. The tail mips and lowest detail stay resident.
  - **Eviction:** by `VK_EXT_memory_budget`, with the split [rendering.md](../design/rendering.md) budgets (60% textures, 15% meshes, 25% targets).
- Measured:
  - a lavapipe test streams a pack of textures and meshes in and out with zero validation errors;
  - uploads stay within budget per Frame;
  - a steady-state Frame allocates nothing while streaming is idle.
- Answers ([assets.md](../design/assets.md#open-questions)): the default Asset Cache budget.
- Research first: the transfer queue's `minImageTransferGranularity` and queue-family ownership transfers; how Unreal and id Tech pick mips by screen size.
