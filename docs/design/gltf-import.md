# glTF import

Status: built (M2 slice 10) · Tool: `tools/CaelithasEngine.Cook` (`CaelithasEngine.Cook.Gltf`; not shipped), format: `MeshFile` in `CaelithasEngine.Core`

How `Cook` turns glTF 2.0 models into cooked meshes and textures. Split out of [asset-cook.md](asset-cook.md), which covers `Cook`, keys, the Cook Lock and the other importers. Research: [gltf-import.md](../research/gltf-import.md).

## Design

`GltfImporter` (`gltf`, version 2) claims `.glb`, `.gltf` and `.bin`. For `props/barrel.glb` it adds `props/barrel.mesh` (Zstandard), read by `MeshFile`, and each image the model embeds as the texture `props/barrel.image<i>.ktx2`, stored. A `.bin` adds nothing.

| Topic | Decision | Why |
| --- | --- | --- |
| Reader | Our own, in `Cook` (`GltfDocument`): source-generated `System.Text.Json`, depth 64, GLB chunks and every view, accessor, sparse accessor and node checked in 64-bit before any read; a failed check is an `InvalidDataException` naming the field | Model files are untrusted bytes. Only `Cook` reads glTF, so `Core` stays free of it and of native meshoptimizer |
| Extensions | Core spec, `KHR_mesh_quantization`, `KHR_texture_transform`, `KHR_materials_emissive_strength`, `KHR_texture_basisu`, and `EXT_meshopt_compression` and `KHR_meshopt_compression` decoded by BRUTAL.MeshOptimizer. Draco and any other unsupported extension are refused by name when required; optional ones are ignored, so a model with an uncompressed copy cooks from it | The slice's list; KHR meshopt adds only a codec version and a filter, and its sample is the only licensed meshopt one |
| Limits | At most 1 GiB decoded from data URIs and meshopt views, 2^26 elements per accessor, 2^20 elements in all accessors without a bufferView, 2^24 vertices and indices per scene, coordinates within ±1e8 after transforms. Explicit JSON nulls are refused | Cost stays linear in the elements a model's bytes hold, about 150 B of memory per vertex: at the 2^24 budget, about 2.5 GB and a few seconds. A few hundred bytes of JSON can ask for only 2^20 zero elements. Meshlet cones square edge cross products in float |
| One mesh per source | The default scene (or every root) flattened: node transforms baked in, a submesh per primitive, strips and fans made lists, winding flipped under a mirror, flat normals where none are given | A prop is one draw list; scenes are code, not files ([assets.md](assets.md)) |
| Optimisation | Weld, drop triangles that repeat a vertex, give a vertex a fresh copy for each further 256 corners, then meshoptimizer's vertex cache and fetch order, then meshlets of at most 64 vertices and 124 triangles (cone weight 0.25) with sphere and cone bounds; box and sphere bounds for the whole mesh | Ready for meshlet culling later ([rendering.md](rendering.md)); the cost is paid once, at cook. meshoptimizer's cache optimiser and meshlet builder are quadratic in a vertex's triangle count, so a fan around one vertex took minutes before the split |
| `MeshFile` | `CMSH` version 1, little-endian, 16-aligned sections: 64-byte vertices (position, normal, tangent, two UV sets, RGBA8 colour), `uint` indices, submeshes, meshlets, materials, textures, names. `TryRead` checks every range and allocates nothing | The loader validates in place and uploads; one fixed vertex layout until the renderer needs more |
| Materials | Metallic-roughness factors and five textures (base colour, metal-rough, normal, occlusion, emissive), emissive strength, alpha mode and cutoff, double-sided, each slot's UV set (0 or 1) and texture transform, and each texture's sampler and texture name; a `KHR_texture_basisu` image is preferred | What [rendering.md](rendering-scene.md#materials) needs first; other material extensions wait for the renderer |
| Textures | A material names the cooked texture, never the image: an embedded image's `<model>.image<i>.ktx2`, an external PNG or JPEG's `<file>.ktx2` and an external KTX2's own name, so every texture a `MeshFile` names is in the Pack. Embedded images go through `TextureImporter.Cook`, a Basis Universal KTX2 through `TranscodeBasisToBc7`; images no texture shows, such as a basisu fallback, are not cooked. WebP is refused | One encoder and one set of formats for every texture ([asset-cook.md](asset-cook.md#texture-and-ogg-import-slice-9)); a game never transcodes |
| Texture kind | The slot decides (`GltfImages`): base colour and emissive sRGB colour, normal a normal map (OpenGL style, as glTF defines it), metallic-roughness and occlusion linear data; an embedded image no material uses is colour. An external image gets the kind as its texture importer option through `IImporter.FindOptions`, so `bark_rough.png` used as base colour is colour. One PNG or JPEG used as two kinds, by one model (also through two URIs that name one file) or two, or against `cook.settings.json`, is refused, naming both uses; a KTX2 image keeps its own format, so its kind decides nothing. A missing external image a texture shows is refused (`IImporter.FindReferences`) | A file name guesses; the slot is the model's own statement. An image cooks one way, so two uses that disagree are a mistake to fix in the model |
| Goldens | Six Khronos glTF-Sample-Assets models (CC0 or CC BY, Provenance in `tests/CaelithasEngine.Cook.Tests/Assets/gltf/`, in LFS), each pinned by its cooked bytes' hash and a check of its feature; the `Lfs` trait, run by `lfs-assets` | Byte-exact output catches any change; the feature check says what broke |
| Fuzzing | Nightly targets `glb`, `gltf` and `gltf-accessors` with own-work seeds in plain git, under limits of 16 MiB and 2^16 vertices; `GltfFuzzTests` damages the seeds in process, bytes and JSON numbers. Both skip cooking images: stb_image and the encoders are not the reader under test | The JSON, the GLB chunks and the accessors are where hostile bytes enter |

Measured (slice 10):
- reading a 10 MB GLB of 280,000 vertices allocates 4,152 B beyond its output buffers;
- `MeshFile.TryRead` allocates nothing;
- the sample's `avocado.glb` (8.1 MB) cooks to a 39 KB `avocado.mesh` and three 2048 × 2048 textures, as its slots say: BC7 sRGB base colour, BC7 linear metallic-roughness and a BC5 normal map. The whole sample folder cooks with `--no-cache` in about 4.5 s in Release, start-up included, most of it encoding those textures.

Fuzzing found two bugs before merge:
- positions under a large node scale overflowed the bounds' float maths, hence the ±1e8 limit;
- damaged counts could allocate gigabytes, hence the limit parameters.

Review found three more: explicit JSON nulls crashed the cook, now refused; `MeshFile` submesh sums wrapped at 32 bits, now 64-bit, with a `mesh` fuzz target; and a 267-byte file of zero accessors took more than five minutes and 2.5 GB, now refused, with the work made linear.

A `.bin` that no `.gltf` reads adds nothing and is not reported. **A BRUTAL.MeshOptimizer version change bumps `GltfImporter.Version`**: the cooked bytes depend on the native build.

Version 2 cooks embedded images into textures and names textures, not images; version 1 shipped embedded images as they were.

## Not built

- Animations cook through the `clip` importer ([clip-import.md](clip-import.md)), not into a mesh. A `.glb` that a `.clips` file names cooks no mesh.
- Skins, morph targets, cameras, `KHR_lights_punctual`, material extensions beyond emissive strength (clearcoat, sheen, transmission and the rest), UV sets past 1, and MikkTSpace tangents (missing tangents are zero).
- `EXT_texture_webp` images, and DirectX-style normal maps in a model (glTF defines OpenGL style).
