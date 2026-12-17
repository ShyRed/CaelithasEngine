# Visual foundation: what to strengthen before M4

Date: 2026-12-17. M3's forest sample (slice 23) works, but it looks like a 2000s game: sparse grass, artificial trees, blurry leaves up close, and aliasing. It also misses its budget: 5.1 to 5.2 ms p95 in its final 60 s walks (4.3 ms in 30 s ones) against 2.5 ms on the RTX 5090 at 1080p. The maintainer asked whether, and how, to strengthen the visual foundation before M4 (physics, animation, Vehicles). The yardstick is a reference screenshot of a photoreal meadow and forest, from a solo developer's custom-engine video (https://www.youtube.com/watch?v=VC_NUxbeA0E).

Tags, as in every part: [V] read this session, [S] secondary, [M] memory, [calc] our arithmetic, [A] analysis.

## Parts

| Part | Question |
| --- | --- |
| [visual-foundation-look.md](visual-foundation-look.md) | 1. What produces that look, and how much is technology against assets |
| [visual-foundation-rendering.md](visual-foundation-rendering.md) | 2. Gaps: TAA and upscaling, the frame's structure, shadows, lighting and sky, architecture |
| [visual-foundation-pipeline.md](visual-foundation-pipeline.md) | Which frame architecture modern engines use and which fits us: clustered forward with a thin G-buffer pre-pass |
| [visual-foundation-features.md](visual-foundation-features.md) | Modern rendering features, what each needs first, what we have, and when to build it |
| [visual-foundation-content.md](visual-foundation-content.md) | 2. Gaps: grass, tree assets, terrain; 5. the asset pipeline and iteration |
| [visual-foundation-generators.md](visual-foundation-generators.md) | How to push the tree, leaf, bark and grass Generators toward realism |
| [visual-foundation-realism.md](visual-foundation-realism.md) | What production tools reach, where generation plateaus against scans, and tuning against measurements |
| [visual-foundation-assets.md](visual-foundation-assets.md) | Licences for vegetation assets; golden images for art |
| [visual-foundation-budget.md](visual-foundation-budget.md) | 3. A visual target and a budget per preset |
| [visual-foundation-determinism.md](visual-foundation-determinism.md) | 4. Where exact determinism should apply |

Outputs:

- the proposed plan, [nature-foundation.md](../plans/nature-foundation.md) and its [slices](../plans/nature-foundation-slices.md);
- the proposed [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md).

## Answer in short

[A] The architecture is sound. Forward shading, GPU culling with two-pass Hi-Z and Impostors are what shipped 60 fps forest games use, and our measured costs are not in culling or vertices. Four things are missing, and they are foundation, not polish:

1. **There is no temporal anti-aliasing, motion vectors or Render Scale.** Every shipped foliage renderer averages its cut-outs, dithers and fades over time, and renders below output resolution on a 3060-class card. M4's skinned bodies and Vehicles must write motion from their first day.
2. **There is no depth pre-pass, though `rendering.md` says there is, and no thin G-buffer.** The foliage draw is fragment-bound. A pre-pass that writes depth, normal, roughness and motion, then `EQUAL` shading, removes shading overdraw. It is also the contract that every modern screen-space effect, TAA and any later denoiser reads. Modern forward engines (Doom, Godot, Bevy, Unity HDRP) all have one ([visual-foundation-pipeline.md](visual-foundation-pipeline.md)).
3. **ADR 0006 is applied to draw-only output.** Every art tweak pays for exact cross-OS hashes that protect nothing a second machine must reproduce. M4's creature Generators would inherit the same cost.
4. **The budget has no visual target.** It assumes native 1080p and leaves nothing for M4 to M7, so the cheapest way to pass it is to show less.

The look gap is mostly content, not technology:

- every shipped example takes its leaf, bark and grass detail from photographs or scans;
- they all carry the far meadow and forest in the ground's colour;
- they all use a dedicated grass system rather than scattered meshes.

The engine's focus is generated content, and imported meshes stay an option for games. So the route is Generators that model what photographs capture: twig structure, leaf venation and margins, growth-driven bark, species architecture and colour variance. That narrows much of the gap. [visual-foundation-realism.md](visual-foundation-realism.md) says where it plateaus. Our Generators already do the structural part (skeletons, levels, placement) that SpeedTree and Houdini automate elsewhere.

## Top recommendations, in priority order

1. **Complete clustered forward with a thin G-buffer pre-pass** (N1): depth, normal, roughness and motion. Motion covers the camera, previous instance transforms, wind at the previous clock time and terrain morph. Every vertex path, M4's included, writes motion and normals. A full visibility buffer or deferred shading is not needed now.
2. **Build TAA with a Render Scale (TAAU)** and an upscaler seam with FSR's inputs (N2). Make the dither temporal, accumulate GTAO, and set mip bias.
3. **Accept a narrower determinism rule** (ADR 0029, N3). Exact hashes stay for Gameplay Output; Visual Output gets a Look Revision with invariants and FLIP drift checks; renderer goldens move to fixture content.
4. **Re-baseline the budget as a target-and-budget pair** (N4). Calibrate on a real 3060-class GPU, and keep 5090 tripwires per pass.
5. **Generated leaves, twigs and bark** (N5):
   - a leaf Generator with contour, serration, venation and translucency maps;
   - procedural twigs baked by the engine into Leaf Cluster cards;
   - bark furrows driven by growth.

   It starts with a one-day comparison sheet against a reference photograph that is not committed.
6. **A grass system** (N6): a Grass Field, blades generated per tile, clumps, generated flowers, travelling gusts, and a hand-over to ground colour.
7. **Tree growth and species architecture** (N7): self-organising growth with light competition, tropisms, and architecture per species.
8. **Terrain look and far field** (N8): macro colour, stochastic tiling, distant canopy, slope-aware sinks.
9. **Shadow casters, cache and contact shadows** (N9).
10. **Clouds** with temporal update and cloud shadows (N10).

## Classification

| Finding | Class | Plan |
| --- | --- | --- |
| No TAA, no motion vectors | F | N1, N2 |
| No Render Scale or upscaler seam | F | N2 |
| No depth pre-pass or thin G-buffer, and `rendering.md` drift | F | N1 |
| Instance pool keeps no previous transform | F | N1 |
| ADR 0006 applied to Visual Output | F | ADR 0029, N3 |
| Budget without a visual target; no mid-range calibration | F, R | N4, the roadmap change |
| Generated leaves, bark and blades lack the detail real ones show | P | N5, N6 |
| Branching reads as an algorithm, not a species | P | N7 |
| Imported surfaces and meshes for games that want them | P | Later, an option |
| Sparse scattered grass, no grass system | P | N6 (interim: 0.2 m spacing) |
| No far meadow colour, tiling repetition | P | N8 |
| Distant forest canopy past 1 to 2 km | P | N8, if measured |
| Slope-aware sinks, root darkening, grass under canopy | P | N6, N8 |
| Shadow redraw cost; contact shadows | P | N9 |
| No clouds or cloud shadows | P | N10 |
| FSR, DLSS and XeSS plug-ins | P | After N2 |
| Per-Node terrain error | P | After N4, measured |
| Leaf specular occlusion; Impostor that tells leaf from bark | P | Later rendering |
| Visibility buffer, meshlets, geometry foliage, virtual shadow maps | P | A later rendering milestone, when measured |
| Probe GI for interiors; clustered local lights and decals | R, P | With M7's villages |
| No transparency pass or GPU particles in any milestone | R | With water (M4's boat), and M6 or M7 |
| Hardware ray tracing (shadows, AO, probe GI), with our own or MIT denoisers (NVIDIA's RTX SDK licence cannot ship here) | R | A later lighting milestone |
| Async compute, target aliasing, VRS, low-latency present | P | When a measured budget or M4 and M5's latency calls for it |
| Close M3 on an interim baseline; add the nature phase | R | [nature-foundation.md](../plans/nature-foundation.md#proposed-roadmap-change-r) |

## Proposed visual target and budget

The reference GPU is an RTX 3060-class card at 1080p output and 60 fps. Details are in [visual-foundation-budget.md](visual-foundation-budget.md).

| Preset | Render Scale | Look | World share on the reference GPU | 5090 tripwire |
| --- | --- | --- | --- | --- |
| Low | 50% | Grass to 40 m, early Impostors, 2 cascades | 5 ms (60 fps on a GTX 1650 class card) | 1.0 ms |
| Medium | 67% | Dense meadow to 60 m, 3 cascades, half-resolution GTAO | 8.5 ms | 1.7 ms |
| **High** | 67% | The reference look: flowers to 100 m, ground colour to the horizon, full crowns, contact shadows, clouds, no shimmer | 11.5 ms of 16.7 | 2.3 ms |
| Ultra | 100% | High at native resolution | 60 fps on an RTX 4070 class card | 3.5 ms |

[S] For comparison, Ghost of Tsushima and Horizon Forbidden West run at 50 to 70 fps at native 1080p on a 3060, and at 60 to 85 with Quality upscaling. Epic's own 60 fps console target renders at about 1080p internal and upsamples.

## The determinism boundary

- **Gameplay Output:** the simulation reads it, it is saved or sent, or it feeds other Gameplay Output. It stays exact: `DetMath`, golden hashes on both OSes, and `Version` in the Session handshake. Examples: ground points, CPU Scatter, Tree Skeletons and colliders, rock hulls, atmosphere values, Star Systems, body plans.
- **Visual Output** is only drawn: mesh levels, leaf cards, material maps, grass, GPU Scatter, wind, Impostors, and sky and glare tables.
  - It stays a pure function on one machine, so it can still be cached.
  - It may use ordinary maths and the GPU.
  - It carries a Look Revision and is tested by invariants plus perceptual drift.
- **Crack-free terrain edges** are a rendering requirement, already met by exact ground points. They are not a purity rule.
