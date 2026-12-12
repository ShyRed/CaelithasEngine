# Assets

Status: names, handles, loose and embedded sources and the Asset Cache built (M1); packs, import and streaming designed · Packages: `CaelithasEngine.Core` (names, handles, sources, Asset Cache, streaming scheduler hooks); loaders live in the owning packages (`Rendering` meshes/textures/shaders, `Audio` sounds, `UI` fonts, `Procedural` generated)

An **Asset** is content the engine loads by name, from a file or from a **Generator**. Game code asks for a typed handle and gets it at once; the handle fills in when the data arrives. Compiled shaders and generated content are stored in the **Asset Cache** so they are built once, and large meshes and textures stream in by priority.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Handles | `Handle<T>`, typed, no `async`; has `IsReady`, fallback until filled | Frame and tick never await ([architecture.md](architecture.md)) |
| Names | `AssetName` = lower-case path-like string, matched exactly on every OS; one load per name | Stable in saves and Recipes |
| Sources | Loose files (dev), packed archive (ship), Generator (`gen:` names) | One lookup path for all three |
| Engine Assets | Embedded resources in the package, overridable by a loose file ([ADR 0019](../adr/0019-engine-assets-are-embedded-resources.md)) | Nothing to copy, nothing to lose |
| Mesh format | glTF 2.0 / .glb with `KHR_materials_*`, `KHR_texture_basisu`, `EXT_meshopt_compression`, `KHR_lights_punctual` | Common, BRUTAL has a Gltf loader with meshopt and basisu |
| Texture format | KTX2 (zstd, BC7/BC5/BC6H) cooked by bc7enc_rdo; PNG/JPEG/HDR import via Stb. EXR not in v1 | Desktop GPUs all do BC ([rendering.md](rendering.md)) |
| Audio format | WAV, Ogg Vorbis (NVorbis, AOT-safe), Opus. FLAC not in v1 | Small managed decoders, permissive licences |
| Fonts | Static TTF/OTF, rasterised by Dear ImGui's stb_truetype | No natives to ship; FreeType's hinting is not needed at 18 px and up ([ui-kit.md](ui-kit.md#fonts-and-scale)) |
| Shaders | Slang source, compiled to SPIR-V and cached | Slang is the engine's shading language |
| Import vs cook | Dev imports on demand into the Asset Cache; shipping packs cooked output | Fast iteration, fast load |
| Cache key | `hash(producer id, producer version, input hashes, options)` | Same inputs mean same bytes |
| Cache safety | Header-validated, tmp+rename, never fails a start, LRU budget, `--no-cache` | A cache is disposable |
| Streaming | Priority by screen size, distance and Interest; per-frame decode and upload budgets | Hitch-free |
| Provenance | Manifest entry per shipped file, test-enforced, credits generated | Licence-clean ([overview.md](overview.md)) |

## Goals and non-goals

- Load common formats without a conversion step by hand; ship compact, fast-loading packs.
- Never block a frame on I/O, decode or compile.
- Not a scene format: scenes are code. Not a DCC-tool pipeline: we read glTF and KTX2/PNG and leave authoring to other tools.
- Not an online content service.

## Design

### Names and handles
`game.Assets.Load<Mesh>("props/barrel.glb")` returns a `Handle<Mesh>` immediately. Until ready, the handle yields the type's **fallback** (below) and `IsReady` is false; a version counter changes when data arrives or is replaced (hot reload, finer Detail Level). A handle is a small struct over the Asset's slot, safe to copy across threads; the data it names is immutable. Loads run on the `Streaming` workers ([threading.md](threading.md)); finished loads reach their handles only in `AssetLibrary.Apply`, which the Frame calls once at its start, so data never changes in the middle of a Frame. The package that owns a type adds its `IAssetLoader<T>`, which decodes bytes on a worker and gives the fallback. Generated Assets use `gen:` names built from a Recipe (`game.Assets.Generate(recipe)`), keyed by the Recipe hash ([procedural.md](procedural.md)). Names are lower-case ASCII, `/`-separated, no `.` or `..` segments (`AssetName`); a missing Asset, bad bytes or an invalid name log one warning and keep the fallback.

### Sources
An `IAssetSource` lists and reads bytes; sources are layered in order, first match wins: override folder, loose `assets/` directory beside the executable (`LooseFileSource`), packs (`*.cpack`, shipped, M2), Generators, and last the engine's embedded Assets (`EmbeddedAssetSource`). A pack is one file with a table of contents (name, offset, size, hash, compression), zstd per entry, memory-mapped, read-only. The loose source watches files in dev only.

### Engine-shipped Assets
The default font and the BRUTAL logo are embedded resources named `assets/engine/…` in the package that owns them, read by `EmbeddedAssetSource`, which that package's Feature adds. They survive build, publish, single file and NativeAOT, and a loose file of the same name overrides them. `contentFiles` and `buildTransitive` copying were rejected ([ADR 0019](../adr/0019-engine-assets-are-embedded-resources.md), [research](../research/asset-cache.md)).

### Formats
- **Meshes**: glTF 2.0 and `.glb` through BRUTAL's Gltf loader, with MeshOptimizer meshlet building at cook time. Extensions supported: `KHR_materials_*` (PBR set), `KHR_texture_basisu`, `EXT_meshopt_compression`, `KHR_lights_punctual`, `KHR_texture_transform`. Draco is not supported (to verify need). OBJ and FBX are a deliberate non-goal: FBX needs a proprietary SDK, so convert with an outside tool; a trivial OBJ importer may follow later.
- **Textures**: cooked KTX2 with full mip chain, BC7 (colour), BC5 (normals), BC6H (HDR), zstd supercompressed, read by our own KTX2 reader. Import accepts PNG, JPEG, HDR via Stb; EXR is not in v1. `Cook` encodes BC7 and BC5 with bc7enc_rdo (MIT or Unlicense; our own native build with `-ffp-contract=off`, so both OSes give the same bytes; never shipped), which beat libktx on PSNR ([research](../research/asset-import-toolchain.md)). libktx (BRUTAL.Ktx.Native, both OSes) transcodes `KHR_texture_basisu` sources to BC7 at import, never at load. Generated textures use a GPU BC7/BC5 encoder (to verify).
- **Audio**: WAV (own parser), Ogg Vorbis through NVorbis (MIT, managed, AOT-safe on both OSes), Opus (Concentus-class C# decoder; to verify). `Cook` validates Ogg and keeps its bytes; the M6 run-time decoder is ShyRed.NVorbis, a fork that allocates nothing per packet. FLAC is import-only if added later.
- **Fonts**: static TTF and OTF (stb_truetype reads no variable-font axes), loaded into ImGui's dynamic atlas. The Skin's sizes are pre-warmed when it loads ([ui-kit.md](ui-kit.md#fonts-and-scale)).
- **Shaders**: `.slang` source, SPIR-V output cached; shipping builds can include precompiled SPIR-V.

### Import and cook
In dev, `Load` of a source file imports it on demand: decode, validate, convert to the renderer's layout (meshlets, mip chain, BC compression), and store the result in the Asset Cache keyed by (importer id, importer version, source file hash, options). Second launch loads the cooked result. `tools/CaelithasEngine.Cook` (a CLI over the same importers) cooks a whole folder into packs for shipping and has a `--check` staleness mode that tests run. Shipping builds contain cooked data only and no importers (trimmed), so import code never runs on players' machines.

### Asset Cache
- **Key** (`AssetCacheKeyBuilder`): SHA-256 (128 bits kept) of a key format version, section, producer id, producer version, then every input, each tagged with its kind and length so no two input lists collide. Never pointers, absolute paths or timestamps. Layout `<section>/<hash[0:2]>/<hash>`, immutable once written. A golden test pins the format.
- **Location** (`AssetCache.DefaultDirectory`): Windows `%LOCALAPPDATA%\<Game>\cache`; Linux `$XDG_CACHE_HOME/<game>` if absolute, else `~/.cache/<game>`, created with mode 0700. Our own code, because .NET's `LocalApplicationData` on Linux is the data folder. A game can override the path (`AssetOptions`).
- **Entry**: own header (magic, format version, key, producer id and version, length, content hash) validated before use; any mismatch deletes the entry silently and the producer rebuilds it.
- **Writes**: to `<entry>.<pid>.<random>.tmp` in the same folder, flushed to disk, then `File.Move` over the entry (`MoveFileEx` replace on Windows, `rename(2)` on Linux). Readers open with `FileShare.Delete`. Concurrent writers of the same key are safe (identical bytes); on Windows a reader holding the entry can make a replace fail, and then the other writer's copy stays. A crash leaves at worst an orphan temp file, swept after an hour.
- **Never fails a start**: a folder that can't be created or written means "no cache", one warning; later failures cost a miss. `--no-cache` ignores reads and writes; `--rebuild-cache` ignores reads.
- **Budget**: default 2 GiB (`AssetCacheSettings.BudgetBytes`), least-recently-used eviction by the entry's write time, which the cache stamps itself when a run first writes or reads an entry (access times are off on most NTFS volumes and lazy under Linux `relatime`). Swept on a Streaming worker at start and every 10 minutes, never evicting an entry this run used.
- **Shader keys**: two entries per permutation, an include list keyed on the Slang package version, options, module, entry points and defines, then SPIR-V and layout keyed on those plus every file Slang read or looked for and missed; line endings are normalised ([shader-pipeline.md](shader-pipeline.md)). The include list and the permutation table are the only entries that can change under one key; a stale one just misses.
- **Sections**: compiled shaders, generated content (bundles, impostor atlases, meshlet data), imported files. A separate **per-GPU section** (`AssetCacheSection.Gpu`) holds pipeline-cache blobs keyed on the GPU's identity (vendor, device, driver version, pipeline-cache UUID, pointer size) and wrapped in our header, validated before the driver sees them, since a foreign blob can crash a driver ([shader-pipeline.md](shader-pipeline.md#pipeline-cache)). `GpuIdentity.CacheKey` builds that key; the blob is last-writer-wins.
- **When to cache generated content**: only when generation takes more than about 1 ms per output kilobyte or needs a GPU step (impostors). Cheap noise lookups and Surface Chunks are recomputed.

### Streaming
Streaming is demand-driven. Each streamable (mesh Detail Level, texture mip, audio stream) has a priority computed per frame: projected screen size, distance, and for networked content the player's Interest; a request nobody wants is cancelled.

- The tail mips and the lowest mesh Detail Level stay resident, so a missing page never drops geometry or leaves a black texture ([rendering.md](rendering.md) section 5).
- Reads, decompression and Basis transcoding run on the `Streaming` scheduler (below normal, I/O-bound). Uploads go through staging on the transfer queue, bounded per frame (default 8 MiB and 2 ms of render-thread time).
- A residency budget (from `VK_EXT_memory_budget`, leaving headroom) drives eviction: farthest and least recently needed first. An old Detail Level stays until its replacement has fully uploaded.
- Streamed audio decodes into small buffers on workers ahead of playback ([audio.md](audio.md)).
- Terrain and Surface streaming use the same scheduler but their own node cache ([universe.md](universe.md)).

### Hot reload
In dev builds, a watcher on loose files re-runs the importer on a worker, then swaps the data under the same handle and bumps its version. Failed imports keep the old data and show the error in the Editor. Shaders recompile in the background and the old pipelines keep drawing until the new set is ready. Disabled in shipping builds.

### Provenance and licences
Every shipped file has an entry in the `provenance.json` of its folder: `src/<package>/assets/` for an engine package (not embedded), `samples/<sample>/assets/` for a sample's source Assets, which its `Cook` packs. Entries hold path, source, author, copyright, licence, version, SHA-256, `modified`, and optionally a `licenceUrl`. Allowed licences: own work, CC0, CC BY 3.0/4.0, MIT/BSD/zlib-style permissive, and SIL OFL 1.1 for fonts only ([ADR 0021](../adr/0021-ofl-fonts-allowed.md)); no NC, other SA, or GPL. A test fails the build if a shipped file has no entry, a disallowed licence, or an entry points to a missing file. Code notices: the build copies these manifests, licence files and `NOTICE.txt` beside the game for `Credits` ([ADR 0022](../adr/0022-notices-ship-as-files-beside-the-game.md)). AI-generated output is not shipped by the engine ([overview.md](overview.md)).

### Missing-asset fallbacks
Each type has a visible fallback built in code, not a file: a magenta and black checker texture, a unit cube with a question mark texture, a short 440 Hz tone in development builds (silence in shipping builds), the default font. A missing or failed asset logs once with its name and source in either build, is counted for tests, and the game keeps running. Tests can set "fail on fallback" to catch missing content.

## API sketch

```csharp
var assets = game.Assets;
Handle<Mesh>     barrel = assets.Load<Mesh>("props/barrel.glb");
Handle<Texture>  bark   = assets.Load<Texture>("materials/bark.ktx2");
Handle<Material> moss   = assets.Generate(new MaterialRecipe(Seed: 4, Kind: MaterialKind.Moss));

entity.Add(new MeshRenderer(barrel, moss));       // draws the fallback until ready

if (barrel.IsReady) { var bounds = barrel.Value.Bounds; }

assets.Cache.Stats;          // hits, misses, writes, discarded, evicted
// CLI: --no-cache, --rebuild-cache, cook assets/ --out packs/ --check
```

## Gotchas we design around

- Corrupt, foreign, torn or stale cache entries, driver blobs and cache growth: handled in Asset Cache above.
- Hitches from decode and upload: workers plus per-frame budgets, no work on the frame thread beyond the budget.
- Case-sensitive Linux paths: names are lower-case, and the loose source refuses a file that matches only by ignoring case, so Windows fails like Linux.
- Transfer queue image alignment and ownership transfers ([rendering.md](rendering.md)).

## Debug Views and tests

- Editor: streaming residency view (per-mip and per-Detail Level colouring), cache hit/miss and size, in-flight loads with priorities, fallbacks used, hot-reload log.
- Tests: key stability (golden), cache corruption (truncated, flipped bit, foreign header all rebuild), concurrent writers, unwritable cache folder still starts, LRU eviction, provenance completeness, `cook --check`, a scripted run that flies a scene and asserts no frame over the upload budget and zero fallbacks.

## Open questions

- Concentus (Opus): AOT status? (check in M6)
- NVorbis decodes 448 silent frames past the granule length of the sample's `scroll_003.ogg`, and 901 too few after a seek to 0: trim, and recheck seeks (M6).
- BC6H encoder for HDR textures: bc7enc_rdo has none (slice 9).
- Is a pack format of our own justified, or is a plain zip enough for v1? (measure load time)
- Sparse texture residency: is mip streaming enough for terrain textures? (profile)
- How large should the default Asset Cache budget be for forests of impostor atlases? (measure)
- Does NativeAOT keep an embedded resource that no code names by a literal? Verify with the first embedded engine Asset in the nightly AOT publish ([ADR 0019](../adr/0019-engine-assets-are-embedded-resources.md)).

## Sources

- [rendering.md](../research/rendering.md) section 5 (streaming) and 6 (caching); [asset-import.md](../research/asset-import.md) and [asset-import-toolchain.md](../research/asset-import-toolchain.md) (encoders, decoders, sample Assets); [asset-cache.md](../research/asset-cache.md) (file replace, flush, access times, cache folders, shipping engine Assets); [shader-cache.md](../research/shader-cache.md)
- [procedural.md](procedural.md), [rendering.md](rendering.md), [audio.md](audio.md)
- [ADR 0001](../adr/0001-build-on-brutal.md), [ADR 0009](../adr/0009-aot-and-trimming-first.md)
- Khronos KTX 2.0 spec; glTF 2.0 spec and extension registry; Vulkan pipeline cache chapter
