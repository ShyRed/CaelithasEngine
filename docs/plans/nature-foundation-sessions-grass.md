# Nature foundation sessions: grass

Status: **accepted**, N6a, N6b and N6d done ([results](nature-results-grass.md)) · Session briefs N6a to N6d of the [nature foundation](nature-foundation.md): the meadow. What each N builds, in full: [nature-foundation-slices.md](nature-foundation-slices.md). Rules every session follows: [nature-foundation-sessions.md](nature-foundation-sessions.md). **GPU:** M measures on the local GPU and never overlaps another M slice; C takes it briefly for captures; – needs none.

## N6. Grass system

All grass is Visual Output under [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md), the Grass Field included: a Look Revision, property tests and Contact Sheets, no exact hashes. It reads Gameplay Output (terrain, the CPU Scatter, and the replicated contacts of characters and Vehicles) and nothing reads it back. If gameplay ever needs grass state, such as cover or tracks, that coarse state is a separate Gameplay Output; the drawn blades stay visual.

### N6a. Grass Field

- **Goal:** a Grass Field per Surface Chunk: density, height, species weights and flower drifts from the terrain layers, the CPU Scatter's trees and clearances, and the crowns' shade. It is built only from Gameplay Output, never from a View, so it is stable on one machine and build and the same wherever it is generated there.
- **Scope:** `Procedural` (a new `Grass/GrassField.cs`, `Scatter/ScatterChunk.cs`). Docs: `procedural-content.md`, `GLOSSARY.md` (Grass Field).
- **Research first:** Deussen et al. 1998 (self-thinning, wet and dry ground); flowers in drifts; Ghost of Tsushima's field inputs.
- **Done when:** the field thins under crowns and is zero under trunks and rocks; its cost per Surface Chunk on a Generation thread is recorded.
- **Tests:** properties across Seeds: density falls with shade, is zero inside every trunk's and rock's footprint, and is continuous across Surface Chunk edges.
- **Goldens:** Contact Sheets of the field.
- **Depends on:** N3a · **GPU:** – · **Effort:** 3 days.

### N6b. Blades

- **Goal:** per-tile compute generation from the Grass Field into a counted indirect draw: Bézier blades of 15 or 7 vertices; Voronoi Clumps owning colour and facing; per-species width profile, tip curl and twist; N5a's venation and translucency maps; half the count at twice the width per distance doubling; travelling gusts from a scrolling texture; motion vectors from the first day. The vertex shader takes a bend and flattening input that N6d fills.
- **Scope:** `Views/GpuScatter.cs`, `scatter.slang`, a new `grass.slang`, `wind.slang`, `Procedural/Grass/GrassGenerator.cs`. Docs: `foliage.md`, `procedural-content.md`.
- **Research first:** Ghost of Tsushima's blades (shape, normals, specular anti-aliasing from the Clump normal); [grass-rendering.md](../research/grass-rendering.md) and [visual-foundation-content.md](../research/visual-foundation-content.md#1-grass).
- **Done when:** near density is several hundred blades/m², measured; grass fits its N4a share at High 67%; the walk stays allocation-free.
- **Tests:** blade placement for one tile against a CPU twin on lavapipe (a diagnostic, not a gate); the forest walk's counts on the local GPU (`LocalGpu`).
- **Goldens:** `scatter-grass` (fixture).
- **Approval:** Meadow sheet and capture.
- **Depends on:** N6a, N5a, N2b, N4a · **GPU:** M · **Effort:** 4 days.

### N6c. Flowers, debris and the hand-over

- **Goal:** flower kinds whose heads come from N5a (petals are leaves with another contour), grouped in drifts; debris kinds; root darkening; grass-coloured ground under and past the blades, so the hand-over is invisible.
- **Scope:** `Procedural/Grass`, `terrain.slang`, the sample's forest Recipe. Docs: `terrain-materials.md`, `foliage.md`.
- **Done when:** the hand-over is invisible from the Meadow and Edge stops; the grass total stays within its share.
- **Goldens:** `terrain-*` if the ground colour term reaches them.
- **Approval:** Meadow and Edge sheets and a capture of the walk.
- **Depends on:** N6b · **GPU:** M · **Effort:** 3 days.

### N6d. Grass that bends and is trampled

- **Goal:** blades bend away from and are pushed down under characters and Vehicles, and recover over seconds. An interaction field around the camera that scrolls with it (texel-snapped) holds bend direction and flattening: two GPU buffers read by address, not the texture first planned, as they need no descriptors or format features and a half float would stick or drift at a Frame's small rise. Each Frame writes it from a list of contacts (position, radius, velocity, weight) taken from replicated state, so every client bends grass from the same inputs; the shapes need not match between machines. The previous field feeds the blades' motion vectors.
- **The hook for M4:** a public, allocation-free contact list on the renderer that gameplay code fills each Frame. M4's characters, Mounts and Vehicles write into it; until then the sample's walking camera writes one contact, so the walk shows it.
- **Scope:** `Rendering` (a new interaction pass and field, `grass.slang`), the sample. Docs: `foliage.md`, `procedural-content.md`, `GLOSSARY.md` for the field's name.
- **Research first:** Ghost of Tsushima's and Horizon's grass interaction; trample recovery and how far around the camera the field must reach; how Unreal and Unity games feed it.
- **Done when:** a contact bends and flattens grass around it and the grass recovers on a fake clock; the field's cost is recorded; the Meadow capture shows a trail behind the walking camera.
- **Tests:** a Gpu readback around a scripted moving contact (outward bend, flattening under it, recovery over time on a fake clock); 100 contacts a Frame allocate nothing.
- **Goldens:** one `grass-contact` renderer golden on fixture content.
- **Approval:** a Meadow capture walking through the grass.
- **Depends on:** N6b · **GPU:** C, plus one measuring run · **Effort:** 3 days. Shares `grass.slang` with N6c, one at a time.
