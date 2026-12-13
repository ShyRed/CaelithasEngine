# glTF fuzz seeds

Seeds of the nightly Fuzz job's glTF targets (`tools/CaelithasEngine.Fuzz`), which `GltfFuzzTests` also damages in process. They are in plain git, not LFS, because the Fuzz job's checkout fetches no LFS objects.

| Folder or file | Target | What it holds |
| --- | --- | --- |
| `glb/` | `glb` | The textured triangle of `GltfModels.Triangle`, and the same with its views compressed under `EXT_meshopt_compression` and `KHR_meshopt_compression`. |
| `gltf/` | `gltf` | `features.gltf`: the triangle under a node tree with a matrix, a mirror and strips and fans, with every supported material extension. `sparse.gltf`: the accessor model with its buffer in a data URI. |
| `gltf-accessors.gltf` | `gltf-accessors` | The fixed model whose buffer, `accessors.bin`, is the input. The harness embeds it. |
| `gltf-accessors/` | `gltf-accessors` | `accessors.bin`: the triangle's buffer plus a sparse substitution of one position. |

Provenance: own work, made for this repository by building the models with `GltfModels` (tests/CaelithasEngine.Cook.Tests) and writing them out. Licence CC0-1.0. No content comes from another model or game.
