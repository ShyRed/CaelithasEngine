# KTX2 test fixtures

Test inputs for `Ktx2File`, written by an outside writer so the reader is checked against more than our own reading of
the spec. They are not shipped. Also the seed corpus of the nightly `Fuzz` job's KTX2 target.

Provenance: own work, CC0. Written on 2026-12-12 by libktx through `Ahwoo.BRUTAL.Ktx` and `Ahwoo.BRUTAL.Ktx.Native`
2026.10.2 (`ktxTexture2_Create`, `ktxTexture2_SetImageFromMemory`, `ktxTexture2_DeflateZstd` at level 19,
`ktxTexture2_WriteToNamedFile`). Every image's bytes are `(byte)(level * 31 + layer * 7 + face * 3 + i)`, so a test can
rebuild what each level holds. The block bytes are not meaningful pixels.

| File | Format | Size | Levels | Layers, faces | Supercompression | SHA-256 |
| --- | --- | --- | --- | --- | --- | --- |
| `bc7-16x16-zstd.ktx2` | BC7 unorm (145) | 16 × 16 | 5 | 1, 1 | Zstandard | `270484f58039afc939faf541f7aeaa4d7cd89a5817df77612688a7cccb3ba8f9` |
| `bc1-8x4-array2.ktx2` | BC1 RGBA unorm (133) | 8 × 4 | 4 | 2 (array), 1 | none | `c04001a9e6e9ceed7de705cac0aaf582594679ffe3a5a3f6d6d3b606ccc7d8f4` |
| `bc5-4x4-cube-zstd.ktx2` | BC5 unorm (141) | 4 × 4 | 1 | 1, 6 (cubemap) | Zstandard | `569ecc07c0714a51409317e91eed1c0f7f98eb524193edc911f79efa1b544ff4` |
