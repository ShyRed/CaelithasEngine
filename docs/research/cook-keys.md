# Cook keys and import invalidation (M2 slice 8b)

Research behind the `Cook` CLI's cache key and lock file. Tags: [V] checked against a primary source this session (URL given), [S] a secondary source, [M] our inference or memory, not checked. Researched on 2026-12-12. Unreal's source is private and its documentation site did not render for our fetch tool, so most Unreal claims are [M].

## 1. Unreal Engine: Derived Data Cache

- The DDC is a hierarchy: fastest cache first, then slower ones. A hit is copied into the fastest tier. A miss builds the data and writes it back asynchronously. [V] https://dev.epicgames.com/documentation/en-us/unreal-engine/using-derived-data-cache-in-unreal-engine
- "Content stored in the DDC is disposable": it can always be rebuilt from the source `.uasset`. [V] same page.
- Tiers: local, shared (network drive or a Zen server on the LAN), and Unreal Cloud DDC with server-side garbage collection. UE 5.4 and later use a Zen store as the default local DDC. [V] same page.
- Key shape: a bucket name plus a 20-byte `FIoHash` (`UE::DerivedData::FCacheKey`). [M] The page did not render.
- Legacy string keys look like `TEXTURE_<VERSION-GUID>_<settings-hash>_<source-id>`. The GUID comes from constants such as `TEXTURE_DERIVEDDATA_VER` in the texture build code. [M]
- A texture key includes the per-format version GUID, the build settings (format, mips, sRGB, compression) and the source content hash. [M]
- Bumping a version GUID changes every key built with it. Old entries are never read again and age out by cleanup or garbage collection. They are not migrated. [M]
- Zen is a content-addressed store. We could not confirm the record layout. [M]

## 2. Godot: `.import` files and `.godot/imported/`

Source: https://raw.githubusercontent.com/godotengine/godot/master/editor/file_system/editor_file_system.cpp and https://docs.godotengine.org/en/stable/tutorials/assets_pipeline/import_process.html. [V] unless noted.

**`<asset>.import` (beside the source, committed)**
- `[remap]`: `importer`, `importer_version` (only written when above 0), `type`, `uid`, optional `group_file`, `path` (or `path.<variant>`), `metadata`, `generator_parameters`. If the import failed, `valid=false` is written instead of `path`.
- `[deps]`: `source_file`, `dest_files`, and `files` for generated extras.
- `[params]`: the importer settings.

**`.godot/imported/<name>-<hash>.md5` (not committed)**
- Two fields: `source_md5` and `dest_md5` (the MD5 of all destination files together).
- The imported data sits beside it in `.godot/imported/`.

**`_test_for_reimport` returns "reimport" when any of these holds, in order**
1. The `.import` file's own MD5 differs from the one the editor cached, or the file cannot be opened.
2. No `uid` is found (old format).
3. Any `path*` or `files` destination is missing on disk.
4. The named importer does not exist.
5. `importer->get_format_version()` is greater than the stored `importer_version`. A missing field counts as 0. The default `get_format_version()` is 0. [V] https://raw.githubusercontent.com/godotengine/godot/master/core/io/resource_importer.h
6. `are_import_settings_valid(path, metadata)` is false (the importer's own hook).
7. The `.md5` file is missing, `source_file` differs from the path (file moved), or the source's MD5 differs from `source_md5`.
8. The combined MD5 of the destination files differs from `dest_md5`. This catches a damaged cache.

- Params are not compared one by one. Editing `[params]` changes the `.import` file, and step 1 catches that.
- A parse error or `valid=false` returns "no reimport", to avoid an endless loop.
- Old imported files are not deleted by a version bump. They are overwritten on reimport. [M]
- Version control: commit `.import` files. Do not commit `.godot/`: it "requires considerably more space and bandwidth". Deleting `.godot/imported/` makes everything reimport.
- MD5 is for change detection only. It is not a security hash. [M]

## 3. Unity and Bevy

**Unity**
- A `ScriptedImporter` takes a `version` number, "used by the import layer to detect a new version of the importer". [V] https://docs.unity.com/en-us/engine/current/script-reference/unityeditor/assetimporters/scriptedimporterattribute
- Asset Database v2 stores artifacts in `Library/` and shares them through a cache server. The key is the source hash, importer version, import settings and dependency hashes. [M] Unity's reference pages did not state it. Our fetch of the AssetDatabase pages found only an overview. [V] https://docs.unity.com/en-us/engine/6000.0/manual/assets-and-media/asset-database

**Bevy**
- A `.meta` file sits beside each source. Its `ProcessedInfo` has `hash`, `full_hash` and `process_dependencies`. `AssetAction::Process` stores the processor's name and its settings. [V] https://raw.githubusercontent.com/bevyengine/bevy/main/crates/bevy_asset/src/meta.rs
- `hash` covers the asset bytes and the `.meta` bytes, using BLAKE3 (32 bytes). `full_hash` also folds in each dependency's `full_hash`. [V] same file.
- `process_asset` skips work when the stored `hash` matches and every dependency's live `full_hash` matches. [V] https://raw.githubusercontent.com/bevyengine/bevy/main/crates/bevy_asset/src/processor/mod.rs
- A transaction log marks the start and end of each processing. After a crash, the unfinished asset's output is removed and rebuilt. A missing or unparseable processed meta also removes the output. [V] same file.
- `meta_format_version` ("1.0") versions the meta file layout. We saw no per-processor version in the key. [V] meta.rs and processor/mod.rs, as far as read.

## 4. Content hash, not timestamps

- A content hash is stable across a git checkout, copy or clock skew. An mtime is not. Git sets mtime to checkout time, and copies and archives may reset it. [M]
- Godot (MD5) and Bevy (BLAKE3) decide on content hashes, not mtimes alone. [V] sources above. Unity and Unreal: not checked. [M]
- SHA-256 is slower than xxHash or BLAKE3, but still fast next to texture compression. It is in the .NET base library, so it needs no dependency and works under NativeAOT. A non-cryptographic hash is a risk for a shared cache, where an attacker could plant a colliding file. [M]
- A Git LFS pointer is three lines: `version`, `oid sha256:<64 hex>` and `size`. `sha256` is the only hash method defined. The spec calls `oid` the "unique object id for the file". [V] https://github.com/git-lfs/git-lfs/blob/main/docs/spec.md
- That the oid is the SHA-256 of the file content is how LFS stores objects. The spec page does not say it in those words. [S]
- So a key built from SHA-256 of the source can be filled in from a pointer file, without downloading the content. [M]

## 5. How importer versions enter the key

| Engine | Version input | Old entries |
| --- | --- | --- |
| Unreal | per-format version GUID in the key [M] | stay unread until cleanup or GC [M] |
| Godot | `importer_version` in `.import`, compared with `get_format_version()` [V] | overwritten on reimport [M] |
| Unity | `ScriptedImporter` `version` [V] | not checked |
| Bevy | no processor version seen; the meta holds the processor name and settings [V] | rebuilt when hash changes [V] |

- Godot and Unity use "stored version is older than the code's version". Unreal puts the version in the key. Putting it in the key is simpler to reason about. A downgrade then hits the old entries again, which is correct.
- Bevy's lack of a processor version means a processor code change needs a manual cache wipe. We should not copy that. [M]

## What this means for Cook

All [M].

- **Key** = Asset Cache key of: importer id, importer version, source Asset name, importer settings (canonical form), and SHA-256 of the source content. Build the key from these alone.
- **Never** use mtimes or absolute paths in the key. Use the Asset name as a path relative to the source folder, with `/` separators.
- **Importer version** is a constant bumped in the same change as any output change, with its golden test (ADR 0006). It enters the key, as in Unreal, not as a "greater than" check as in Godot.
- **Dependencies:** if an output reads another source, fold that source's key in, as Bevy's `full_hash` does.
- **Lock file:** one committed lock file per source folder. Per source it records the source SHA-256, importer id and version, the key, and the SHA-256 of each output. This mirrors Godot's committed `.import`. The imported data stays out of git, like `.godot/`.
- **Output hashes** let Cook spot a damaged or edited output, as Godot's `dest_md5` does.
- **`--check`** recomputes every key and compares it with the lock file. It exits non-zero on a mismatch, a missing output or a stale version, and writes nothing. CI runs it.
- **LFS:** if a source file is an LFS pointer, take the SHA-256 from `oid` and skip reading content. Cooking itself needs the content.
- **Writes:** write each output to a temporary name and rename it. Write the lock file last. A crash then leaves no half-built entry that looks valid (compare Bevy's transaction log).
- **Old entries:** never read again, and never migrated. The Asset Cache's budget sweep removes them, so Cook needs no prune pass of its own.
