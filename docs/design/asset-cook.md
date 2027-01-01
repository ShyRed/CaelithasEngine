# Asset cook

Status: `Cook`, the importer seam, the copy importer and `--check` built (M2 slice 8b); the texture, Ogg and glTF importers designed (slices 9 and 10) · Tool: `tools/CaelithasEngine.Cook` (not shipped; uses `CaelithasEngine.Core`)

How a folder of source Assets becomes the Pack a game ships, how CI knows the cooked output is current, and which source formats are imported. Split out of [assets.md](assets.md), which covers names, handles, sources and the Asset Cache; Packs and KTX2 are in [asset-streaming.md](asset-streaming.md). Research: [cook-keys.md](../research/cook-keys.md).

## Design

`Cook <source folder> --out <pack.cpack>` cooks every source in the folder into one Pack and writes `cook.lock.json` beside the sources. `Cook <source folder> --check [--out <pack>]` writes nothing and fails on a stale lock or Pack or a source without Provenance. `CookCommand` and `IImporter` carry the mechanics in their XML docs. `Cook --human-base` is apart from all this: it packs an Asset of the engine's own ([humans.md](humans.md#data)).

| Topic | Decision | Why |
| --- | --- | --- |
| Sources | Every file in the folder except `provenance*` and `cook.lock.json` files at any depth, as `NoticeTests` skips them, and the licence texts the root `provenance.json` lists; the Pack must be written outside the folder | Licence texts ship as notices beside the game ([ADR 0022](../adr/0022-notices-ship-as-files-beside-the-game.md)), not in a Pack; a Pack inside would become a source |
| Provenance | A source with no Provenance entry, or one that names no licence, fails both cooking and `--check` | Nothing reaches a Pack without a recorded licence ([assets.md](assets.md#provenance-and-licences)) |
| Importers | An **Importer** registers in an `ImporterSet` by id and version and claims extensions; one importer per extension | One place decides what a source becomes; a second claim is a mistake, not a choice |
| Key | Asset Cache key (section `Imported`, producer = importer id and version) of Cook's entry layout version, the source's Asset name, the importer's settings for it, and the SHA-256 of its content | Same inputs, same bytes. Content hashes survive checkouts and copies where timestamps don't; the version in the key invalidates by itself, as Unreal's DDC does ([research](../research/cook-keys.md#5-how-importer-versions-enter-the-key)) |
| Name in the key | Yes | An output may name other Assets by path (a glTF's textures), so it may depend on its own name; a rename costs one import |
| Cache | Imports are stored in the Asset Cache (`--cache`, default the user's cache folder for `CaelithasEngine.Cook`), with its budget and sweep; `--no-cache` and `--rebuild-cache` as everywhere | An unchanged source is never imported twice, and old entries age out with no prune step of our own |
| Cook Lock | `cook.lock.json`, committed beside the sources: per source its SHA-256, importer, version, settings, key, and each output's name, compression, length and Pack hash | Like Godot's committed `.import` files: the record is in git, the cooked bytes are not |
| `--check` | Recomputes every key from the sources and the importers and compares it with the lock; with `--out`, also compares each Pack entry's hash, length and compression, and the entry count, with the lock | A forgotten cook, an importer bump without a cook, or a hand-edited Pack fails CI |
| Git LFS | `--check` takes a pointer's oid as its content's SHA-256; cooking refuses pointers and names `git lfs pull` | The oid is that SHA-256, so jobs without LFS can check; only cooking needs the bytes |
| Output | Entries in ordinal name order; the Pack written to a temporary file and renamed over the old one; the Pack and the lock written only when their bytes change | Deterministic: the same sources give the same bytes, and an unchanged run touches no file ([ADR 0024](../adr/0024-packs-are-our-own-format.md)) |
| Errors | Every problem is listed once with its source's path, then one line says what to do; exit 1. A damaged LFS pointer, lock or Provenance file is a problem, never a crash. Bad usage, such as an option without its value, exits 2 | A cook fails once with the whole list, not one fix at a time |

### Importers today

`ImporterSet.CreateDefault()` holds five importers. Each change in an importer's output bumps its version in the same change, with its golden test, as for Generators ([ADR 0006](../adr/0006-pure-deterministic-generators.md)); `--check` then fails on every source it imports until the folder is cooked again and the new lock committed.

- **`texture`** (`TextureImporter`, version 2) takes `.png`, `.jpg`, `.jpeg`, `.hdr` and `.ktx2`, below.
- **`ogg`** (`OggImporter`, version 1) takes `.ogg`, below.
- **`gltf`** (`GltfImporter`, version 2) takes `.glb`, `.gltf` and `.bin`: [gltf-import.md](gltf-import.md).
- **`clip`** (`ClipImporter`, version 1) takes `.clips` and `.bvh`: [clip-import.md](clip-import.md).
- **`copy`** (`CopyImporter`, version 1) puts everything else (`.json`, `.wav`, `.ttf`, `.otf`) in the Pack unchanged, compressed with Zstandard.
- An importer may give each output a one-line **info** that goes into the Cook Lock (`"info"`), such as a texture's format, size and levels or a sound's channel layout and length; Cook's cache entries carry it (entry layout version 2).
- **Dependencies:** an importer whose source reads other sources names them in `IImporter.FindDependencies` (a `.gltf` its `.bin` files). `Cook` adds each one's name and SHA-256 to the key, hands their bytes to `Import`, and records them in the lock's `dependencies`, from which `--check` takes them for LFS pointers. A changed `.bin` makes its `.gltf` stale ("a source it reads changed"), as Bevy folds dependencies into its hash ([research](../research/cook-keys.md#3-unity-and-bevy)).
- **Options from other sources:** `IImporter.FindOptions` gives other sources an option as `cook.settings.json` would: a model gives each external PNG or JPEG image the kind its material slot needs. `Cook` applies it before keying, records it in the lock's `options` for `--check`, and fails when the image is missing, its importer refuses the option, or `cook.settings.json` or another model asks another kind. The slot, not a file name, says what an image holds.
- **References:** `IImporter.FindReferences` names the sources whose cooked Assets an output names, such as every external image a model's textures show, KTX2 and kindless ones included. `Cook` fails when one is not a source, so the Pack never lacks what a mesh names. Their content stays out of the key: their own import cooks them.

### Texture and Ogg import (slice 9)

Research: [texture-import.md](../research/texture-import.md) and [asset-import-toolchain.md](../research/asset-import-toolchain.md).

| Topic | Decision | Why |
| --- | --- | --- |
| Output | `<source name>.ktx2`, such as `rock_diff.jpg.ktx2`, stored: one 2D texture, full mip chain to 1 × 1, each level a Zstandard frame (level 19), smallest level first, a data format descriptor as libktx writes it, read by Core's `Ktx2File` | A PNG and a JPEG of one stem never collide; the tail mips stream first ([asset-streaming.md](asset-streaming.md#ktx2-textures)) |
| Kind | From the name (`TextureImporter.KindOf`): `.hdr` is HDR; a stem token `nor`, `nrm`, `normal` or `normalgl` is a normal map (OpenGL, +Y), and `normaldx` or a normal token with `dx` a DirectX one (+Y down), whose green is flipped; `rough`, `ao`, `ambientocclusion`, `arm`, `metal`, `disp`, `bump`, `opacity`, `gloss`, `mask` and the like are linear data; the rest is sRGB colour. The root `cook.settings.json` overrides it per source (`{"options": {"terrain/cliff.png": "normal"}}`: `colour`, `data`, `normal`, `normal-dx`), through `IImporter.Settings(name, choice)`, and so does the material slot of a glTF model that uses the image. The kind is the importer's settings, so it enters the key | Poly Haven's and ambientCG's suffixes (`_nor_gl`, `_NormalGL`, `_NormalDX`, `_AmbientOcclusion`, `_Opacity`) say it for their maps; one file of options covers other names without a sidecar per texture |
| Even copy | `colour+even` or `normal+even` in `cook.settings.json` cooks the source twice: as ever, and as `<source name>.even.ktx2` without what is bright, dark or tilted over more than a sixteenth of the tile (`TextureMips.Even`), or over more than another width, as in `colour+even:0.15`. Off unless a source asks | Ground drawn without hex tiling shows its broad places as a grid ([texture-repeat.md](texture-repeat.md#even-copies)). Done once here, it costs nothing to draw |
| Formats | Colour BC7 sRGB, data BC7 unorm, normals BC5 (X, Y), HDR BC6H unsigned float | As [assets.md](assets.md) decided |
| Decoding | stb_image through BRUTAL.Stb, 8 bits per channel (16-bit PNGs are rounded), Radiance HDR as float; a side over 32768 texels (`Ktx2File.MaxDimension`) is refused | One decoder for all three formats, the same bytes on both OSes |
| Mips | Box filter, deterministic: even sides average pairs; an odd side of 2n + 1 takes three texels with weights (n − x, n, x + 1) / (2n + 1). Colour is filtered premultiplied in linear light, through constant sRGB tables rather than `MathF.Pow`; where every texel averaged is transparent, their plain average is kept, and level 0 is the image's own texels, so cut-outs never bleed black; normals are averaged as vectors and renormalised; data as stored | The GPU filters sRGB in linear light; a box has no ringing; the C runtime's `pow` differs between OSes |
| Encoders | `caelithas_texenc`, our native library over vendored bc7enc_rdo (BC7 at uber level 4, all 64 partitions, linear weights, no RDO; BC5 with rgbcx's high-quality BC4) and DirectXTex (BC6H), built without fused multiply-adds or SIMD maths | Slice 1c's measurements; DirectXTex because Compressonator builds another code path on Linux and picks SIMD at run time |
| Native build | Built by `.github/workflows/texenc.yml` on both OSes from `src/CaelithasEngine.Procedural/native`, reproducibly (MSVC `/Brepro`), committed in `src/CaelithasEngine.Procedural/runtimes` with Provenance | Contributors need no C++ toolchain; CI fails unless the fresh build is the committed binary and passes the goldens |
| Shipping | `CaelithasEngine.Procedural` owns the encoders, the mips and `BlockEncoder`, and Cook uses them from there. The material Generators compress on the Generation worker, so every game ships `caelithas_texenc` as a shared library beside the executable (`runtimes/<rid>/native/` in the package), with its three MIT notices in the Credits. It is not linked into NativeAOT binaries (M3 slice 5) | One encoder for cooked and generated maps. A static build would need the dynamic CRT on Windows, libstdc++ in every Linux link and a second build for JIT runs ([material-generators.md](../research/material-generators.md#9-shipping-the-encoder-and-the-leaf-atlas-slice-5)) |
| Basis Universal | A `.ktx2` source in ETC1S or UASTC is transcoded to BC7 by libktx (BRUTAL.Ktx) in Cook, keeping its levels and transfer; another `.ktx2` is checked by `Ktx2File` and kept | A game never transcodes at load |
| Ogg | Core's `OggVorbisFile` checks every page (capture pattern, version, flags, serial, sequence, CRC) and the identification header, and refuses chained or multiplexed streams, packets left open and header pages with audio granules; NVorbis then decodes it to the end in Cook, and any exception it throws refuses the file. The file is stored unchanged; its info is `Vorbis, <layout>, <rate> Hz, <frames> frames` | A damaged packet fails the cook, not the game; the run-time decoder waits for M6 |

Measured (Windows, 16 threads, Release; start-up of about 0.4 s excluded):

- **Goldens:** five fixtures, one per kind plus a 37 × 23 JPEG, hash the same on Windows and Linux in CI (`TextureImporterTests`).
- **PSNR of level 0 against the source**, with floors in the tests about 1 dB under what each synthetic fixture measured: colour 36.2 and 33.6 dB (hashed noise, a hard disc and an alpha fade, on purpose), data 52.0, normals 45.9, HDR 46.2, a UASTC source transcoded 34.0. Measured once and not tested: the sample's Poly Haven colour maps 41.2 to 49.7 dB (mean 46.6, as slice 1c measured) and normal maps 38.6 to 41.8 dB on X and Y (slice 1c had 43.0 dB without renormalising; what each difference costs was not measured).
- **Time:** about 0.3 s per megapixel for BC7 colour and 0.4 s for BC5 normals, mips and Zstandard included; BC6H about 20 s per megapixel. The sample's six 1k maps and two other sources cook in 2.7 s.

### glTF import (slice 10)

The `gltf` importer cooks a model into a `MeshFile` and its embedded images into textures: [gltf-import.md](gltf-import.md).

### CI

- `build-test` runs `Cook --check` on `samples/CaelithasKingdoms/assets/` on Linux and, with the `windows` label, on Windows, over LFS pointers. A pull request that changes only a sample's Assets still runs it.
- `lfs-assets` fetches the content and, unless the pull request changes only docs, cooks the sample's Pack with `--no-cache`, fails if the lock it writes differs from the committed one, then runs `--check --out` on the Pack. That catches output that differs between the developer's machine and Linux.

## Source formats

- **Meshes**: glTF 2.0 and `.glb` through our own reader, cooked to a `MeshFile` with meshlets ([gltf-import.md](gltf-import.md)). Draco is refused. OBJ and FBX are a deliberate non-goal: FBX needs a proprietary SDK, so convert with an outside tool; a trivial OBJ importer may follow later.
- **Textures**: PNG, JPEG and Radiance HDR, and KTX2 in Basis Universal, cooked as above; EXR is not in v1. Generated textures use a GPU BC7/BC5 encoder (to verify).
- **Audio**: WAV (own parser), Ogg Vorbis through NVorbis (MIT, managed, AOT-safe on both OSes), Opus (Concentus-class C# decoder; to verify). `Cook` validates Ogg and keeps its bytes (above); the M6 run-time decoder is ShyRed.NVorbis, a fork that allocates nothing per packet. FLAC is import-only if added later.
- **Fonts**: static TTF and OTF (stb_truetype reads no variable-font axes), loaded into ImGui's dynamic atlas. The Skin's sizes are pre-warmed when it loads ([ui-kit.md](ui-kit.md#fonts-and-scale)).
- **Shaders**: `.slang` source, SPIR-V output cached; shipping builds can include precompiled SPIR-V.

## Not built

- The sample game does not load its Pack yet; that comes with the loaders (slices 10 and 11).
- A normal map's lost length turned into roughness (Toksvig), alpha-coverage-preserving mips for cutouts, a Kaiser filter, 16-bit sources at full precision, and a faster BC6H encoder ([research](../research/texture-import.md)).
- Several Packs per folder, such as one per Zone, and patch Packs.
- glTF: skins, morph targets, animations and the rest in [gltf-import.md](gltf-import.md#not-built).
- Running importers in parallel: block encoding is parallel inside an import, and the sample cooks in about 4.5 s.
