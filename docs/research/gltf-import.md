# glTF import (M2 slice 10)

2026-12-13. Legend: [V] = read at the source or measured this session; [S] = secondary; [M] = memory or judgement, re-verify. Not legal advice. Extends [asset-import-toolchain.md](asset-import-toolchain.md). Pins: glTF `5fee798`, glTF-Sample-Assets `e124e8d`, glTF-Validator `40a561d`, meshoptimizer `67a14bf`. Paths are relative to `https://github.com/KhronosGroup/<repo>/blob/<pin>/`. SPEC = `glTF/specification/2.0/Specification.adoc`; EXT = `glTF/extensions/2.0/`.

## 1. GLB layout

- Header, 12 bytes little-endian: `magic` `0x46546C67`, `version` 2, `length` = total file size including header and chunks. [V] SPEC, "GLB File Format Specification"
- Chunk: `uint32 chunkLength` (MUST be a multiple of 4), `uint32 chunkType`, data. JSON `0x4E4F534A`, BIN `0x004E4942`. Other types MAY appear. [V] SPEC
- Exactly one JSON chunk, first. At most one BIN chunk, second. [V] SPEC
- Padding: JSON with JSON whitespace; BIN with "any bytes". [V] SPEC
- Buffer 0 without `uri` is the BIN chunk, which MUST then exist. Another `uri`-less buffer is undefined. [V] SPEC
- BIN chunk length MUST be >= `buffers[0].byteLength`. No upper cap is stated. The validator only warns on extra padding. [V] SPEC; `glTF-Validator/ISSUES.md`
- Any buffer: the resource MUST be >= `byteLength`. Data URI mediatype is `application/gltf-buffer` or `application/octet-stream`. [V] SPEC, "Buffers", "Data URLs"
- `extensionsRequired` MUST be a subset of `extensionsUsed`, and both are unique. [V] SPEC

## 2. Views and accessors

- View: `byteOffset + byteLength <= buffer.byteLength`. `byteStride` is a multiple of 4, 4 to 252, <= view `byteLength`; only for vertex attribute views, and required when attribute accessors share a view. Index, sparse, IBM and animation views have none. `target` is optional (34962, 34963). [V] SPEC
- Element size = component size x components. Matrix columns are padded to 4 bytes: MAT2 of 1-byte is 8, MAT3 of 1-byte is 12, MAT3 of 2-byte is 24. [V] SPEC
- Element i is at `accessor.byteOffset + i * stride`; stride = view `byteStride` or element size. View `byteLength >= offset + (count - 1) * stride + size`. [V] SPEC
- Accessor offset and view offset are each multiples of the component size. A stride is >= element size and a multiple of the component size. Attribute accessors: offset a multiple of 4, and a 4-multiple component size or a stride. [V] SPEC
- No `bufferView` means zeros, and `byteOffset` MUST be absent. `normalized` is not allowed on uint32 or float. [V] SPEC
- Normalized: snorm8 `max(c,-127)/127`, unorm8 `c/255`, snorm16 `max(c,-32767)/32767`, unorm16 `c/65535`. [V] SPEC
- Sparse: `count` in `1..accessor.count`; index type unsigned; index and value views have no stride or `target`; tightly packed and aligned to their element size; indices strictly increasing and `< count`; both views must fit. [V] SPEC, "Sparse Accessors"
- Primitive indices: SCALAR uint8, uint16 or uint32, no stride, all `<` attribute `count`, never the type maximum (255, 65535, 4294967295). Vertex count is positive; triangles a multiple of 3, lines of 2. All attribute accessors share one `count`. Floats are never NaN or infinite. `POSITION` has `min` and `max`. [V] SPEC
- Nodes MUST form disjoint strict trees: no cycle, at most one parent. [V] SPEC line 827

## 3. Extensions

- **KHR_mesh_quantization** (ratified; list it in `extensionsRequired`): `POSITION` VEC3 byte, ubyte, short, ushort, each normalized or not; `NORMAL` VEC3 and `TANGENT` VEC4 snorm8 or snorm16; `TEXCOORD_n` VEC2 byte, snorm8, ubyte, short, snorm16, ushort. Morph targets: `POSITION` byte or short (either mode), `NORMAL` and `TANGENT` VEC3 snorm, `TEXCOORD` byte or short. A 3-byte element still needs a 4-byte stride. `min` and `max` hold quantized values. [V] `EXT/Khronos/KHR_mesh_quantization/README.md`
- **KHR_texture_transform** (ratified): on a `textureInfo`: `offset` [0,0], `rotation` 0 (radians, counter-clockwise), `scale` [1,1], optional `texCoord` that overrides the set. `matrix = translation * rotation * scale`, `rotation = [cos sin; -sin cos]` as GLSL columns, `uv' = (matrix * (uv, 1)).xy`. [V] `EXT/Khronos/KHR_texture_transform/README.md`
- **KHR_materials_emissive_strength** (ratified): `material.extensions.KHR_materials_emissive_strength.emissiveStrength`, default 1, multiplies `emissiveFactor * emissiveTexture`. [V] `EXT/Khronos/KHR_materials_emissive_strength/README.md`
- **KHR_texture_basisu**: `texture.extensions.KHR_texture_basisu.source` indexes an image with mime `image/ktx2`. With a fallback the texture keeps its own `source`; without one it omits `source` and the extension is required. UASTC uses supercompression 0 or 2, ETC1S uses 1. [V] `EXT/Khronos/KHR_texture_basisu/README.md`
- **EXT_meshopt_compression**: `bufferView.extensions.EXT_meshopt_compression` has `buffer`, `byteOffset` (0), `byteLength`, `byteStride`, `count`, `mode` (`ATTRIBUTES`, `TRIANGLES`, `INDICES`), `filter` (`NONE` default, `OCTAHEDRAL`, `QUATERNION`, `EXPONENTIAL`; no `COLOR`). Parent view `byteLength` MUST be `byteStride * count`. [V] `EXT/Vendor/EXT_meshopt_compression/README.md`
  - Limits: ATTRIBUTES stride a multiple of 4, <= 256. TRIANGLES count a multiple of 3. TRIANGLES and INDICES stride 2 or 4, filter NONE. OCTAHEDRAL stride 4 or 8, QUATERNION 8, EXPONENTIAL a multiple of 4. Header bytes `0xa0`, `0xe1`, `0xd1`. [V] same file
  - Fallback buffer: `buffers[i].extensions.EXT_meshopt_compression.fallback = true`. Only meshopt views may reference it. It may have no `uri`, and in a GLB should sit at index 1 or more. [V] same file
  - Decoders: ATTRIBUTES `meshopt_decodeVertexBuffer(dst, count, stride, src, len)`; TRIANGLES `meshopt_decodeIndexBuffer`; INDICES `meshopt_decodeIndexSequence`; filters, in place afterwards: `meshopt_decodeFilterOct`, `Quat`, `Exp`. All return 0 on success, are "safe to use for untrusted input", and may output garbage such as out-of-range indices. [V] `meshoptimizer/src/meshoptimizer.h` lines 290 to 424
- **KHR_meshopt_compression** is the successor (Release Candidate, excluded on a view or buffer that uses EXT). It adds filter `COLOR` and vertex header `0xa1`. [V] `EXT/Khronos/KHR_meshopt_compression/README.md`
- **KHR_draco_mesh_compression**: `primitive.extensions.KHR_draco_mesh_compression = { bufferView, attributes: { SEMANTIC: dracoId } }`, and `extensionsRequired` when no uncompressed copy exists. Detect either and refuse. [V] `EXT/Khronos/KHR_draco_mesh_compression/README.md`

## 4. Sample Assets

Plain git blobs, not LFS (magic bytes checked). Each model folder has `LICENSE.md` and `metadata.json`. URL: `https://raw.githubusercontent.com/KhronosGroup/glTF-Sample-Assets/e124e8d/Models/<Model>/<variant>/<file>`. [V]

| Model / variant | Licence | Holder (metadata) | Bytes | Tests |
| --- | --- | --- | ---: | --- |
| EmissiveStrengthTest `glTF-Binary`, `glTF` | CC-BY-4.0 | Ed Mackey, owner AGI, 2022 | 10,668 GLB | GLB, texture, emissive strength |
| SimpleSparseAccessor `glTF`, `glTF-Embedded` | CC-BY-4.0 | Marco Hutter, owner Public, 2017 | 2,040; 1,683 | sparse, `.bin`, base64 |
| TextureTransformTest `glTF` | CC0-1.0 | Microsoft, 2018 | 9,315 + 5 PNG | texture transform |
| AnimatedMorphCube `glTF-Quantized` | CC0-1.0 | Microsoft, 2017 | 5,772 | required quantization, morphs |
| MeshoptCubeTest `glTF-Meshopt` | CC0-1.0 | Arseny Kapoulkine, 2025 | 78,562 + 10 PNG | `KHR_meshopt_compression` (supported, see Consequences) |
| AnisotropyBarnLamp `glTF-KTX-BasisU` | CC-BY-4.0 | Eric Chadwick, owner Wayfair, LLC, 2023 | 416,559 + 4.8 MB KTX2 | required BasisU, no fallback |
| Box `glTF-Draco` | CC-BY-4.0 | Cesium, 2017 | 2,547 | Draco, reject |

- CC-BY needs attribution: carry artist, owner and licence into the Provenance record. [V] each `LICENSE.md`
- **Avocado**: CC0-1.0, Microsoft, 2017. Variants `glTF`, `glTF-Binary` (8,110,040 B), `glTF-Quantized`, `glTF-Draco`; no meshopt or BasisU one. All share 8 MB of PNG. [V]
- Rejected for licence: Duck (SCEA), BrainStem (Poser EULA), DragonAttenuation (Stanford). They are the only models with a `glTF-Meshopt-EXT` variant, so **no licensed sample uses `EXT_meshopt_compression`**. MeshoptCubeTest uses the KHR successor: its views start with `0xa0`, `0xa1`, `0xe1` and `0xd1`, and it has `COLOR` filters. BoxTextured is CC-BY but ships a Cesium logo mark. [V] metadata; measured headers

## 5. glTF-Validator codes

About 170 codes. Severity from `glTF-Validator/ISSUES.md`: E error, W warning, I information, H hint. [V]

- **GLB, port (E)**: `GLB_INVALID_MAGIC`, `_INVALID_VERSION`, `_LENGTH_TOO_SMALL`, `_LENGTH_MISMATCH`, `_CHUNK_TOO_BIG`, `_CHUNK_LENGTH_UNALIGNED`, `_EMPTY_CHUNK`, `_DUPLICATE_CHUNK`, `_UNEXPECTED_*`, `BUFFER_MISSING_GLB_DATA`. Accept: `GLB_UNKNOWN_CHUNK_TYPE` (W), `GLB_EXTRA_DATA` (W), `BUFFER_GLB_CHUNK_TOO_BIG` (W), `GLB_EMPTY_BIN_CHUNK` (I).
- **Bounds, port (E)**: `BUFFER_BYTE_LENGTH_MISMATCH`, `BUFFER_VIEW_TOO_LONG`, `BUFFER_VIEW_TOO_BIG_BYTE_STRIDE`, `BUFFER_VIEW_INVALID_BYTE_STRIDE`, `ACCESSOR_TOO_LONG`, `ACCESSOR_SMALL_BYTESTRIDE`, `ACCESSOR_OFFSET_ALIGNMENT`, `ACCESSOR_*_ALIGNMENT`, `ACCESSOR_NORMALIZED_INVALID`, `MESH_PRIMITIVE_ACCESSOR_UNALIGNED`, `..._WITHOUT_BYTESTRIDE`, `BUFFER_DATA_URI_MIME_TYPE_INVALID`, `UNRESOLVED_REFERENCE`, `INVALID_INDEX`.
- **Sparse, port (E)**: `ACCESSOR_SPARSE_COUNT_OUT_OF_RANGE`, `ACCESSOR_SPARSE_INDEX_OOB`, `ACCESSOR_SPARSE_INDICES_NON_INCREASING`.
- **Mesh, port (E)**: `ACCESSOR_INDEX_OOB`, `ACCESSOR_INDEX_PRIMITIVE_RESTART`, `MESH_PRIMITIVE_INDICES_ACCESSOR_INVALID_FORMAT`, `..._WITH_BYTESTRIDE`, `MESH_PRIMITIVE_ATTRIBUTES_ACCESSOR_INVALID_FORMAT`, `..._UNSIGNED_INT`, `MESH_PRIMITIVE_UNEQUAL_ACCESSOR_COUNT`, `MESH_PRIMITIVE_INVALID_ATTRIBUTE`, `MESH_PRIMITIVE_MORPH_TARGET_*`, `MESH_*_WEIGHTS_COUNT`, `ACCESSOR_INVALID_FLOAT`.
- **Graph, port (E)**: `NODE_LOOP`, `NODE_PARENT_OVERRIDE`, `SCENE_NON_ROOT_NODE`, `NODE_MATRIX_TRS`, `NODE_MATRIX_NON_TRS`, `SKIN_*`, `ACCESSOR_JOINTS_INDEX_OOB`.
- **Extensions**: `UNDECLARED_EXTENSION` (E), `UNUSED_EXTENSION_REQUIRED` (E), `NON_REQUIRED_EXTENSION` (E), `UNSUPPORTED_EXTENSION` (I). Our rule [M]: refuse a required extension we lack, by name; ignore one only in `extensionsUsed`.
- **Skip**: `ACCESSOR_VECTOR3_NON_UNIT`, `ROTATION_NON_UNIT` (E, but normalize instead), `ACCESSOR_MIN/MAX_MISMATCH` and `ACCESSOR_ELEMENT_OUT_OF_*_BOUND` (recompute bounds), `UNUSED_OBJECT`, `NODE_EMPTY`, `UNEXPECTED_PROPERTY` (W), `VALUE_NOT_IN_LIST` (W), `BUFFER_VIEW_TARGET_MISSING` (H), camera and light checks. They are warnings or data quality. [M]

## Consequences

- Parse GLB with checked arithmetic. Check magic, version, `length == file length`, every chunk inside `length`, JSON first, 4-aligned lengths. Accept a longer BIN chunk and unknown chunks; refuse a second JSON or BIN chunk.
- Check in order, in 64-bit: view in buffer, accessor in view (`offset + (count - 1) * stride + size`), alignment, stride, sparse. Refuse with a stable code on the first failure, before any read.
- Allocate from `count` only after the bounds check, under a total vertex and index budget. Check indices against vertex count and the restart value in one pass, also after meshopt decoding.
- Dequantization is the node, skin or UV transform, so the importer must apply it.
- Support: core, `KHR_mesh_quantization`, `KHR_texture_transform`, `KHR_materials_emissive_strength`, `KHR_texture_basisu` (libktx), `EXT_meshopt_compression` (meshoptimizer decoders). Refuse `KHR_draco_mesh_compression` and any other required extension by name. `KHR_meshopt_compression` needs only the v1 vertex codec and the `COLOR` filter beyond EXT, both in the pinned meshoptimizer, and is the only meshopt sample with a licence we can use, so the importer supports it too (decided in slice 10).
- Tests: the seven samples as goldens, plus hand-built hostile buffers (zero stride, offset overflow, a `children` loop, a repeated sparse index, a restart index, a 3-byte `VEC3` stride). With no licensed EXT sample, build a fixture with the pinned meshoptimizer encoder and check it in with its source.
- Put each CC-BY sample's artist, owner, licence and URL (at `e124e8d`) in its Provenance record.
