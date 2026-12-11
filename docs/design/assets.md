# Assets

Status: designed, nothing built yet · Packages: `CaelithasEngine.Core` (names, handles, sources, Asset Cache, streaming scheduler hooks); loaders live in the owning packages (`Rendering` meshes/textures/shaders, `Audio` sounds, `UI` fonts, `Procedural` generated)

An **Asset** is content the engine loads by name, from a file or from a **Generator**. Game code asks for a typed handle and gets it at once; the handle fills in when the data arrives. Compiled shaders and generated content are stored in the **Asset Cache** so they are built once, and large meshes and textures stream in by priority.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Handles | `Handle<T>`, typed, no `async`; has `IsReady`, fallback until filled | Frame and tick never await ([architecture.md](architecture.md)) |
| Names | `AssetName` = lower-case path-like string, interned to a 32-bit id at load | Stable in saves and Recipes |
| Sources | Loose files (dev), packed archive (ship), Generator (`gen:` names) | One lookup path for all three |
| Mesh format | glTF 2.0 / .glb with `KHR_materials_*`, `KHR_texture_basisu`, `EXT_meshopt_compression`, `KHR_lights_punctual` | Common, BRUTAL has a Gltf loader with meshopt and basisu |
| Texture format | KTX2 (zstd, pre-transcoded BC7/BC5/BC6H) for cooked; PNG/JPEG/HDR import via Stb. EXR not in v1 | Desktop GPUs all do BC ([rendering.md](rendering.md)) |
| Audio format | WAV, Ogg Vorbis, Opus. FLAC not in v1 | Small decoders, permissive licences |
| Fonts | TTF/OTF via FreeType (BRUTAL) | Already bound |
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
`game.Assets.Load<Mesh>("props/barrel.glb")` returns a `Handle<Mesh>` immediately. Until ready, the handle yields the type's **fallback** (below) and `IsReady` is false; a version counter changes when data arrives or is replaced (hot reload, finer Detail Level). A handle is a small struct (id plus generation), safe to copy across threads; the data it names is immutable. Generated Assets use `gen:` names built from a Recipe (`game.Assets.Generate(recipe)`), keyed by the Recipe hash ([procedural.md](procedural.md)). Names are lower-case, `/`-separated, no `..`; an unknown name logs once and returns the fallback.

### Sources
An `IAssetSource` lists and reads bytes; sources are layered in order: override folder, loose `assets/` directory (dev), packs (`*.cpack`, shipped), Generators. A pack is one file with a table of contents (name, offset, size, hash, compression), zstd per entry, memory-mapped, read-only. The loose source watches files in dev only.

### Formats
- **Meshes**: glTF 2.0 and `.glb` through BRUTAL's Gltf loader, with MeshOptimizer meshlet building at cook time. Extensions supported: `KHR_materials_*` (PBR set), `KHR_texture_basisu`, `EXT_meshopt_compression`, `KHR_lights_punctual`, `KHR_texture_transform`. Draco is not supported (to verify need). OBJ and FBX are a deliberate non-goal: FBX needs a proprietary SDK, so convert with an outside tool; a trivial OBJ importer may follow later.
- **Textures**: cooked KTX2 with full mip chain, BC7 (colour), BC5 (normals), BC6H (HDR), zstd supercompressed, read via BRUTAL's Ktx/Gli. Import accepts PNG, JPEG, HDR via Stb; EXR is not in v1. Textures generated at run time are block-compressed by a GPU compute BC7/BC5 encoder (to verify) and cached; Basis Universal (UASTC) is read when a KTX2 contains it, transcoded on a worker; it is the portable path for later.
- **Audio**: WAV (own parser), Ogg Vorbis (via the Stb binding if it includes stb_vorbis, otherwise a small decoder; to verify), Opus (Concentus-class pure C# decoder; permissive, to verify). FLAC is import-only if added later.
- **Fonts**: TTF and OTF through FreeType. Sizes are pre-baked ([ui-and-input.md](ui-and-input.md)).
- **Shaders**: `.slang` source, SPIR-V output cached; shipping builds can include precompiled SPIR-V.

### Import and cook
In dev, `Load` of a source file imports it on demand: decode, validate, convert to the renderer's layout (meshlets, mip chain, BC compression), and store the result in the Asset Cache keyed by (importer id, importer version, source file hash, options). Second launch loads the cooked result. `tools/CaelithasEngine.Cook` (a CLI over the same importers) cooks a whole folder into packs for shipping and has a `--check` staleness mode that tests run. Shipping builds contain cooked data only and no importers (trimmed), so import code never runs on players' machines.

### Asset Cache
- **Key**: SHA-256 (128 bits kept) of producer id, producer version, input hashes and options. Never pointers or timestamps. Layout `cache/<hash[0:2]>/<hash>`, immutable once written.
- **Location**: Windows `%LOCALAPPDATA%\<Game>\cache`; Linux `$XDG_CACHE_HOME/<game>` (default `~/.cache/<game>`). A game can override the path.
- **Entry**: own header (magic, format version, producer id and version, key, length, content hash) validated before use; any mismatch discards the entry silently and rebuilds.
- **Writes**: to a temporary file in the same directory, then rename. A crash leaves at worst an orphan temp file, cleaned at start. Concurrent writers of the same key are safe (identical bytes).
- **Never fails a start**: unwritable, full or corrupt cache means "no cache", logged once. `--no-cache` ignores reads and writes; `--rebuild-cache` ignores reads.
- **Budget**: default 2 GiB (setting), least-recently-used eviction by last-access file time, swept on a worker at start and every 10 minutes, never evicting entries used in this session.
- **Sections**: compiled shaders (SPIR-V, keyed by compiler version, options version, name, defines, full source), generated content (bundles, impostor atlases, meshlet data), imported files. A separate **per-GPU section** holds pipeline-cache blobs wrapped in our header (vendor, device, driver version, pipeline-cache UUID, length, hash), validated before the driver sees them, since a foreign blob can crash a driver ([rendering.md](rendering.md) section 6).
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
Every shipped file has an entry in `assets/provenance.json`: source, author, licence, URL, and whether it is modified. Allowed licences: own work, CC0, CC BY 3.0/4.0, MIT/BSD/zlib-style permissive; no NC, SA or GPL. A test fails the build if a shipped file has no entry, a disallowed licence, or an entry points to a missing file. Credits are generated from the manifest and shown in the credits screen, together with BRUTAL's required notices ([ADR 0001](../adr/0001-build-on-brutal.md)). AI-generated output is not shipped by the engine ([overview.md](overview.md)).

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

assets.Cache.Stats();        // hits, misses, bytes, evictions
// CLI: --no-cache, --rebuild-cache, cook assets/ --out packs/ --check
```

## Gotchas we design around

- Corrupt or foreign cache data: header and content hash validation, discard silently.
- Driver pipeline caches differ by GPU and driver: separate per-GPU section, validated first.
- Cache growth: LRU budget, never evicting live entries.
- Torn writes: temporary file plus rename.
- Importer change leaves stale cooked data: importer version is in the key.
- Hitches from decode and upload: workers plus per-frame budgets, no work on the frame thread beyond the budget.
- Case-sensitive Linux paths: names are lower-case; a test checks the loose folder.
- Transfer queue image alignment and ownership transfers ([rendering.md](rendering.md)).

## Debug Views and tests

- Editor: streaming residency view (per-mip and per-Detail Level colouring), cache hit/miss and size, in-flight loads with priorities, fallbacks used, hot-reload log.
- Tests: key stability (golden), cache corruption (truncated, flipped bit, foreign header all rebuild), concurrent writers, unwritable cache folder still starts, LRU eviction, provenance completeness, `cook --check`, a scripted run that flies a scene and asserts no frame over the upload budget and zero fallbacks.

## Open questions

- Ogg Vorbis and Opus decoders: does BRUTAL's Stb binding expose stb_vorbis? Concentus licence and AOT status? (check)
- Is zstd available as a BCL-friendly dependency, or do we bind libzstd (and ship its licence)?
- Is a pack format of our own justified, or is a plain zip enough for v1? (measure load time)
- Sparse texture residency: is mip streaming enough for terrain textures? (profile)
- How large should the default Asset Cache budget be for forests of impostor atlases? (measure)

## Sources

- [rendering.md](../research/rendering.md) section 5 (streaming) and 6 (caching)
- [procedural.md](procedural.md), [rendering.md](rendering.md), [audio.md](audio.md)
- [ADR 0001](../adr/0001-build-on-brutal.md), [ADR 0009](../adr/0009-aot-and-trimming-first.md)
- Khronos KTX 2.0 spec; glTF 2.0 spec and extension registry; Vulkan pipeline cache chapter
