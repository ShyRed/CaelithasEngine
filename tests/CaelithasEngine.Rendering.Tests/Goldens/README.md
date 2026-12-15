# Screenshot goldens

One folder per renderer, named by the driver's first word (`llvmpipe`, `nvidia`). Rules: [testing-and-ci.md](../../../docs/design/testing-and-ci.md#screenshot-goldens).

| Renderer | Made on | From |
| --- | --- | --- |
| `llvmpipe` | Mesa 26.2.4 lavapipe (LLVM 22.1.2), Ubuntu 26.04 runner, Xvfb | Nightly run 48959538920; `views-depth` from run 49013718431; `sky-dawn` from run 49100272217; `sky-night` from run 49149608244 (stars faded after extinction); `terrain-ground` and `terrain-wireframe` from run 49134214687 (ADR 0025's encoding); `dawn-night`, `dawn-moonrise` and `dawn-sunrise` from run 49160130234 (auto exposure); every golden but `clear-colour` from run 49289155690 (Photoreal's Post Effects: bloom, the sun's Glare, Night Vision), which also made `dawn-night-photopic` and `dawn-sunrise-anime`; `views-depth`, `sky-dawn` and the new `materials-spheres` from run 49341669203 (Photoreal's BRDF and materials, slice 14); the new `materials-spheres-anime` and `dawn-sunrise-anime` from run 49528305753 (Shading Presets, slice 15: Anime shading and lines, and the Anime tone curve); the new `impostor-trees-level-3` from run 49554421831 and `impostor-trees` from run 49558777107 (Impostors, slice 18); `scatter-grass` from run 49583509471 (GPU Scatter, slice 19); `views-depth`, `sky-dawn`, `materials-spheres` and `materials-spheres-anime` from run 49602902858 (sun shadows, slice 20; the spheres darken a 1-pixel line along their shadowed edge, from their own shadow) |

To add or update one: run the nightly, take the PNG from the `gpu-tests` artefact's `screenshots/<renderer>/`, check it by eye, and commit it here. A Mesa bump updates every `llvmpipe` golden in one commit.
