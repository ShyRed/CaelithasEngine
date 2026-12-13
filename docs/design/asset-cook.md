# Asset cook

Status: `Cook`, the importer seam, the copy importer and `--check` built (M2 slice 8b); the texture, Ogg and glTF importers designed (slices 9 and 10) · Tool: `tools/CaelithasEngine.Cook` (not shipped; uses `CaelithasEngine.Core`)

How a folder of source Assets becomes the Pack a game ships, how CI knows the cooked output is current, and which source formats are imported. Split out of [assets.md](assets.md), which covers names, handles, sources and the Asset Cache; Packs and KTX2 are in [asset-streaming.md](asset-streaming.md). Research: [cook-keys.md](../research/cook-keys.md).

## Design

`Cook <source folder> --out <pack.cpack>` cooks every source in the folder into one Pack and writes `cook.lock.json` beside the sources. `Cook <source folder> --check [--out <pack>]` writes nothing and fails on a stale lock or Pack or a source without Provenance. `CookCommand` and `IImporter` carry the mechanics in their XML docs.

| Topic | Decision | Why |
| --- | --- | --- |
| Sources | Every file in the folder except `provenance*` and `cook.lock.json` files at any depth, as `NoticeTests` skips them, and the licence texts the root `provenance.json` lists; the Pack must be written outside the folder | Licence texts ship as notices beside the game ([ADR 0022](../adr/0022-notices-ship-as-files-beside-the-game.md)), not in a Pack; a Pack inside would become a source |
| Provenance | A source with no Provenance entry fails both cooking and `--check` | Nothing reaches a Pack without a recorded licence ([assets.md](assets.md#provenance-and-licences)) |
| Importers | An **Importer** registers in an `ImporterSet` by id and version and claims extensions; one importer per extension | One place decides what a source becomes; a second claim is a mistake, not a choice |
| Key | Asset Cache key (section `Imported`, producer = importer id and version) of Cook's entry layout version, the source's Asset name, the importer's settings for it, and the SHA-256 of its content | Same inputs, same bytes. Content hashes survive checkouts and copies where timestamps don't; the version in the key invalidates by itself, as Unreal's DDC does ([research](../research/cook-keys.md#5-how-importer-versions-enter-the-key)) |
| Name in the key | Yes | An output may name other Assets by path (a glTF's textures), so it may depend on its own name; a rename costs one import |
| Cache | Imports are stored in the Asset Cache (`--cache`, default the user's cache folder for `CaelithasEngine.Cook`), with its budget and sweep; `--no-cache` and `--rebuild-cache` as everywhere | An unchanged source is never imported twice, and old entries age out with no prune step of our own |
| Cook Lock | `cook.lock.json`, committed beside the sources: per source its SHA-256, importer, version, settings, key, and each output's name, compression, length and Pack hash | Like Godot's committed `.import` files: the record is in git, the cooked bytes are not |
| `--check` | Recomputes every key from the sources and the importers and compares it with the lock; with `--out`, also compares each Pack entry's hash, length and compression, and the entry count, with the lock | A forgotten cook, an importer bump without a cook, or a hand-edited Pack fails CI |
| Git LFS | `--check` takes a pointer's oid as its content's SHA-256; cooking refuses pointers and names `git lfs pull` | The oid is that SHA-256, so jobs without LFS can check; only cooking needs the bytes |
| Output | Entries in ordinal name order; the Pack written to a temporary file and renamed over the old one; the Pack and the lock written only when their bytes change | Deterministic: the same sources give the same bytes, and an unchanged run touches no file ([ADR 0024](../adr/0024-packs-are-our-own-format.md)) |
| Errors | Every problem is listed once with its source's path, then one line says what to do; exit 1. A damaged LFS pointer, lock or Provenance file is a problem, never a crash. Bad usage, such as an option without its value, exits 2 | A cook fails once with the whole list, not one fix at a time |

### Importers today and how slice 9 plugs in

`ImporterSet.CreateDefault()` holds the `gltf` importer (below) and `CopyImporter` (`copy`, version 1). `copy` puts a source in the Pack unchanged: stored for `.png`, `.jpg`, `.jpeg`, `.ogg` and `.ktx2`, which are compressed already, and Zstandard for `.json`, `.wav`, `.ttf` and `.otf`. The run-time loaders come with slice 11.

A real importer implements `IImporter` and is added to `CreateDefault`, taking its extensions out of `CopyImporter`'s lists:

- **Slice 9:** a `texture` importer takes `.png`, `.jpg` and `.jpeg` and adds `<name>.ktx2` (stored). Its settings are its encoder and colour space, such as `bc7 srgb` or `bc5 linear`, so a normal map imports differently from a colour map. An `ogg` importer takes `.ogg`, validates it and adds it unchanged with its length and channel layout.
- **Dependencies:** an importer whose source reads other sources names them in `IImporter.FindDependencies` (a `.gltf` its `.bin` files). `Cook` adds each one's name and SHA-256 to the key, hands their bytes to `Import`, and records them in the lock's `dependencies`, from which `--check` takes them for LFS pointers. A changed `.bin` makes its `.gltf` stale ("a source it reads changed"), as Bevy folds dependencies into its hash ([research](../research/cook-keys.md#3-unity-and-bevy)). Images are not dependencies: a cooked mesh names them, and their own importer cooks them.
- **Each output change bumps the importer's version** in the same change, with its golden test, as for Generators ([ADR 0006](../adr/0006-pure-deterministic-generators.md)). `--check` then fails on every source it imports until the folder is cooked again and the new lock committed.

### glTF importer

`GltfImporter` (`gltf`, version 1) claims `.glb`, `.gltf` and `.bin`. For `props/barrel.glb` it adds `props/barrel.mesh` (Zstandard), read by `MeshFile` in `Core`, and each image the model embeds as `props/barrel.image<i>.<png|jpg|ktx2|webp>`, stored. A `.bin` adds nothing. Research: [gltf-import.md](../research/gltf-import.md).

| Topic | Decision | Why |
| --- | --- | --- |
| Reader | Our own, in `Cook` (`GltfDocument`): source-generated `System.Text.Json`, depth 64, GLB chunks and every view, accessor, sparse accessor and node checked in 64-bit before any read; a failed check is an `InvalidDataException` naming the field | Model files are untrusted bytes. Only `Cook` reads glTF, so `Core` stays free of it and of native meshoptimizer |
| Extensions | Core spec, `KHR_mesh_quantization`, `KHR_texture_transform`, `KHR_materials_emissive_strength`, `KHR_texture_basisu`, and `EXT_meshopt_compression` and `KHR_meshopt_compression` decoded by BRUTAL.MeshOptimizer. Draco and any other unsupported extension are refused by name when required; optional ones are ignored, so a model with an uncompressed copy cooks from it | The slice's list; KHR meshopt adds only a codec version and a filter, and its sample is the only licensed meshopt one |
| Limits | At most 1 GiB decoded from data URIs and meshopt views, 2^26 elements per accessor, 2^20 elements in all accessors without a bufferView, 2^24 vertices and indices per scene, coordinates within ±1e8 after transforms. Explicit JSON nulls are refused | Cost stays linear in the elements a model's bytes hold, about 150 B of memory per vertex: at the 2^24 budget, about 2.5 GB and a few seconds. A few hundred bytes of JSON can ask for only 2^20 zero elements. Meshlet cones square edge cross products in float |
| One mesh per source | The default scene (or every root) flattened: node transforms baked in, a submesh per primitive, strips and fans made lists, winding flipped under a mirror, flat normals where none are given | A prop is one draw list; scenes are code, not files ([assets.md](assets.md)) |
| Optimisation | Weld, drop triangles that repeat a vertex, give a vertex a fresh copy for each further 256 corners, then meshoptimizer's vertex cache and fetch order, then meshlets of at most 64 vertices and 124 triangles (cone weight 0.25) with sphere and cone bounds; box and sphere bounds for the whole mesh | Ready for meshlet culling later ([rendering.md](rendering.md)); the cost is paid once, at cook. meshoptimizer's cache optimiser and meshlet builder are quadratic in a vertex's triangle count, so a fan around one vertex took minutes before the split |
| `MeshFile` | `CMSH` version 1, little-endian, 16-aligned sections: 64-byte vertices (position, normal, tangent, two UV sets, RGBA8 colour), `uint` indices, submeshes, meshlets, materials, textures, names. `TryRead` checks every range and allocates nothing | The loader validates in place and uploads; one fixed vertex layout until the renderer needs more |
| Materials | Metallic-roughness factors and five textures (base colour, metal-rough, normal, occlusion, emissive), emissive strength, alpha mode and cutoff, double-sided, each slot's UV set (0 or 1) and texture transform, and each texture's sampler and image name; a `KHR_texture_basisu` image is preferred | What [rendering.md](rendering.md#materials) needs first; other material extensions wait for the renderer |
| Goldens | Six Khronos glTF-Sample-Assets models (CC0 or CC BY, Provenance in `tests/CaelithasEngine.Cook.Tests/Assets/gltf/`, in LFS), each pinned by its cooked bytes' hash and a check of its feature; the `Lfs` trait, run by `lfs-assets` | Byte-exact output catches any change; the feature check says what broke |
| Fuzzing | Nightly targets `glb`, `gltf` and `gltf-accessors` with own-work seeds in plain git, under limits of 16 MiB and 2^16 vertices; `GltfFuzzTests` damages the seeds in process, bytes and JSON numbers | The JSON, the GLB chunks and the accessors are where hostile bytes enter |

Measured (slice 10):
- reading a 10 MB GLB of 280,000 vertices allocates 4,152 B beyond its output buffers;
- `MeshFile.TryRead` allocates nothing;
- the sample's `avocado.glb` (8.1 MB) cooks to a 39 KB `avocado.mesh` plus its three PNGs, and the folder cooks with `--no-cache` in about 0.6 s in Release, start-up included.

Fuzzing found two bugs before merge:
- positions under a large node scale overflowed the bounds' float maths, hence the ±1e8 limit;
- damaged counts could allocate gigabytes, hence the limit parameters.

Review found three more: explicit JSON nulls crashed the cook, now refused; `MeshFile` submesh sums wrapped at 32 bits, now 64-bit, with a `mesh` fuzz target; and a 267-byte file of zero accessors took more than five minutes and 2.5 GB, now refused, with the work made linear.

A `.bin` that no `.gltf` reads adds nothing and is not reported. **A BRUTAL.MeshOptimizer version change bumps `GltfImporter.Version`**: the cooked bytes depend on the native build.

### CI

- `build-test` runs `Cook --check` on `samples/CaelithasKingdoms/assets/` on Linux and, with the `windows` label, on Windows, over LFS pointers. A pull request that changes only a sample's Assets still runs it.
- `lfs-assets` fetches the content and, unless the pull request changes only docs, cooks the sample's Pack with `--no-cache`, fails if the lock it writes differs from the committed one, then runs `--check --out` on the Pack. That catches output that differs between the developer's machine and Linux.

## Source formats

- **Meshes**: glTF 2.0 and `.glb` through our own reader, cooked to a `MeshFile` with meshlets ([glTF importer](#gltf-importer)). Draco is refused. OBJ and FBX are a deliberate non-goal: FBX needs a proprietary SDK, so convert with an outside tool; a trivial OBJ importer may follow later.
- **Textures**: cooked KTX2 with full mip chain, BC7 (colour), BC5 (normals), BC6H (HDR), zstd supercompressed per level, read one level at a time by our own `Ktx2File`, not BRUTAL's Ktx ([asset-streaming.md](asset-streaming.md#ktx2-textures)). Import accepts PNG, JPEG, HDR via Stb; EXR is not in v1. `Cook` encodes BC7 and BC5 with bc7enc_rdo (MIT or Unlicense; our own native build with `-ffp-contract=off`, so both OSes give the same bytes; never shipped), which beat libktx on PSNR ([research](../research/asset-import-toolchain.md)). libktx (BRUTAL.Ktx.Native, both OSes) transcodes `KHR_texture_basisu` sources to BC7 at import, never at load. Generated textures use a GPU BC7/BC5 encoder (to verify).
- **Audio**: WAV (own parser), Ogg Vorbis through NVorbis (MIT, managed, AOT-safe on both OSes), Opus (Concentus-class C# decoder; to verify). `Cook` validates Ogg and keeps its bytes; the M6 run-time decoder is ShyRed.NVorbis, a fork that allocates nothing per packet. FLAC is import-only if added later.
- **Fonts**: static TTF and OTF (stb_truetype reads no variable-font axes), loaded into ImGui's dynamic atlas. The Skin's sizes are pre-warmed when it loads ([ui-kit.md](ui-kit.md#fonts-and-scale)).
- **Shaders**: `.slang` source, SPIR-V output cached; shipping builds can include precompiled SPIR-V.

## Not built

- The sample game does not load its Pack yet; that comes with the loaders (slices 9 to 11).
- Several Packs per folder, such as one per Zone, and patch Packs.
- glTF: skins, morph targets, animations, cameras, `KHR_lights_punctual`, material extensions beyond emissive strength (clearcoat, sheen, transmission and the rest), UV sets past 1, and MikkTSpace tangents (missing tangents are zero). Embedded images ship as they are until the texture importer (slice 9) can be handed them, which also transcodes `KHR_texture_basisu`.
- Running importers in parallel: the sample cooks in about 1.4 s with the copy importer, start-up included.
