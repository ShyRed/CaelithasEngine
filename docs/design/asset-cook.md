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

### Importers today and how slices 9 and 10 plug in

`ImporterSet.CreateDefault()` holds only `CopyImporter` (`copy`, version 1). It puts a source in the Pack unchanged: stored for `.png`, `.jpg`, `.jpeg`, `.ogg` and `.ktx2`, which are compressed already, and Zstandard for `.glb`, `.gltf`, `.bin`, `.json`, `.wav`, `.ttf` and `.otf`. That cooks the sample's Assets today; the run-time loaders for them come with slices 9 to 11.

A real importer implements `IImporter` and is added to `CreateDefault`, taking its extensions out of `CopyImporter`'s lists:

- **Slice 9:** a `texture` importer takes `.png`, `.jpg` and `.jpeg` and adds `<name>.ktx2` (stored). Its settings are its encoder and colour space, such as `bc7 srgb` or `bc5 linear`, so a normal map imports differently from a colour map. An `ogg` importer takes `.ogg`, validates it and adds it unchanged with its length and channel layout.
- **Slice 10:** a `gltf` importer takes `.glb` and `.gltf` and adds the cooked mesh, materials and textures under names derived from the source's. A `.gltf` reads its `.bin` and images: their SHA-256 must enter the key as settings or extra inputs, as Bevy folds dependencies into its hash ([research](../research/cook-keys.md#3-unity-and-bevy)), or `--check` misses a changed buffer.
- **Each output change bumps the importer's version** in the same change, with its golden test, as for Generators ([ADR 0006](../adr/0006-pure-deterministic-generators.md)). `--check` then fails on every source it imports until the folder is cooked again and the new lock committed.

### CI

- `build-test` runs `Cook --check` on `samples/CaelithasKingdoms/assets/` on Linux and, with the `windows` label, on Windows, over LFS pointers. A pull request that changes only a sample's Assets still runs it.
- `lfs-assets` fetches the content and, unless the pull request changes only docs, cooks the sample's Pack with `--no-cache`, fails if the lock it writes differs from the committed one, then runs `--check --out` on the Pack. That catches output that differs between the developer's machine and Linux.

## Source formats

- **Meshes**: glTF 2.0 and `.glb` through BRUTAL's Gltf loader, with MeshOptimizer meshlet building at cook time. Extensions supported: `KHR_materials_*` (PBR set), `KHR_texture_basisu`, `EXT_meshopt_compression`, `KHR_lights_punctual`, `KHR_texture_transform`. Draco is not supported (to verify need). OBJ and FBX are a deliberate non-goal: FBX needs a proprietary SDK, so convert with an outside tool; a trivial OBJ importer may follow later.
- **Textures**: cooked KTX2 with full mip chain, BC7 (colour), BC5 (normals), BC6H (HDR), zstd supercompressed per level, read one level at a time by our own `Ktx2File`, not BRUTAL's Ktx ([asset-streaming.md](asset-streaming.md#ktx2-textures)). Import accepts PNG, JPEG, HDR via Stb; EXR is not in v1. `Cook` encodes BC7 and BC5 with bc7enc_rdo (MIT or Unlicense; our own native build with `-ffp-contract=off`, so both OSes give the same bytes; never shipped), which beat libktx on PSNR ([research](../research/asset-import-toolchain.md)). libktx (BRUTAL.Ktx.Native, both OSes) transcodes `KHR_texture_basisu` sources to BC7 at import, never at load. Generated textures use a GPU BC7/BC5 encoder (to verify).
- **Audio**: WAV (own parser), Ogg Vorbis through NVorbis (MIT, managed, AOT-safe on both OSes), Opus (Concentus-class C# decoder; to verify). `Cook` validates Ogg and keeps its bytes; the M6 run-time decoder is ShyRed.NVorbis, a fork that allocates nothing per packet. FLAC is import-only if added later.
- **Fonts**: static TTF and OTF (stb_truetype reads no variable-font axes), loaded into ImGui's dynamic atlas. The Skin's sizes are pre-warmed when it loads ([ui-kit.md](ui-kit.md#fonts-and-scale)).
- **Shaders**: `.slang` source, SPIR-V output cached; shipping builds can include precompiled SPIR-V.

## Not built

- The sample game does not load its Pack yet; that comes with the loaders (slices 9 to 11).
- Several Packs per folder, such as one per Zone, and patch Packs.
- Dependencies between sources in the key (slice 10, above).
- Running importers in parallel: the sample cooks in about 1.4 s with the copy importer, start-up included.
