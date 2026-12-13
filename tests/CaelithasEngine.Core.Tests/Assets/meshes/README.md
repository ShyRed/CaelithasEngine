# Cooked mesh fuzz seeds

Seeds of the nightly Fuzz job's `mesh` target, which `ParserFuzzTests` also damages in process. Own work, CC0-1.0.

- `quad.mesh`: `MeshFileTests.Fixture()`, two submeshes, two meshlets, one textured material.
- `features.mesh`: the Cook's `gltf` importer's output for `tests/CaelithasEngine.Cook.Tests/Assets/gltf-seeds/gltf/features.gltf`.

Write them again when `MeshFile.Version` changes.
