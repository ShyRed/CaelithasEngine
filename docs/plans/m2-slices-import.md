# M2 slices: texture, Ogg, glTF and GPU import

Status: all done (slices 9, 10 and 11) · Slices 9 to 11 of the [M2 plan](m2-a-world-to-stand-on.md). Other slices: 1a to 2 in [m2-slices.md](m2-slices.md), 3 to 6 in [m2-slices-universe.md](m2-slices-universe.md), 7 to 8b in [m2-slices-assets.md](m2-slices-assets.md), 12 to 16 in [m2-slices-rendering.md](m2-slices-rendering.md), and 17 to 20 in [m2-slices-sky.md](m2-slices-sky.md). "Research first" names what the slice session researches with the `research` skill before coding, beyond the write-ups in `docs/research/`.

### 9. Texture and Ogg import

- Texture importer in `Cook`: PNG, JPEG and Radiance HDR through BRUTAL.Stb; deterministic, sRGB-aware mips; BC7 colour, BC5 normals, BC6H HDR with slice 1c's encoder; KTX2 with zstd. `KHR_texture_basisu` sources become BC7 here, never at load.
- Ogg Vorbis imported unchanged, validated by slice 1c's decoder in `Cook` only, its length and channel layout in the metadata. A SharpFuzz target for the Ogg page and header parser.
- Measured: importer golden hashes; PSNR floors per format; import time per megapixel. Research first: sRGB mip filtering (box against Kaiser); normal mips that keep length; BC6H encoders and licences.
- **Result:** `texture` and `ogg` importers, Core's `OggVorbisFile`, the `ogg` fuzz target and the Cook Lock's `info`. Decisions, PSNR and times: [asset-cook.md](../design/asset-cook.md#texture-and-ogg-import-slice-9); research: [texture-import.md](../research/texture-import.md).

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
- **Result:** the `gltf` Importer reads glTF and GLB with our own fuzzed reader, including EXT and KHR meshopt, and cooks each model into one **Cooked Mesh** (`MeshFile` in `Core`) with meshlets, and its embedded images into textures of the kind each material slot needs. `.gltf` buffers enter the key, and a model gives its external images their kind. Six Khronos samples are LFS goldens. Design, measurements and what is not built: [gltf-import.md](../design/gltf-import.md).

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
- **Result:** `game.Rendering.Streaming` streams cooked textures (the Tail at load, then levels by on-screen size) and meshes through the Staging Ring, on the transfer queue with ownership transfers or the graphics queue, and evicts the least recently wanted within the 60/15/25 split. Loaders read through `AssetReader`, in place from a mapped Pack. A Gpu test streams a Pack in and out with zero validation errors on both queue paths, at most 8 MiB per Frame, and an idle Frame allocates nothing; the nightly NativeAOT Game loads the sample's Pack on lavapipe. The Asset Cache budget stays 2 GiB. Design, measurements and what is not built: [gpu-upload.md](../design/gpu-upload.md); research: [gpu-upload.md](../research/gpu-upload.md).
