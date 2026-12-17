# Nature foundation: a proposed phase between M3 and M4

Status: **proposed**, not accepted. The maintainer decides whether it runs and how it changes the [roadmap](../design/roadmap.md). Research: [visual-foundation.md](../research/visual-foundation.md) and its parts. Determinism: proposed [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md).

## Why

M3's forest works, but it looks dated and misses its budget: about 4.3 ms p95 against 2.5 ms on the RTX 5090 at 1080p. The research finds two kinds of cause:

- **Foundation:**
  - no temporal anti-aliasing (TAA), motion vectors or Render Scale;
  - no depth pre-pass, nor the thin G-buffer that modern screen-space effects read;
  - a determinism rule that makes every art change expensive;
  - a budget with no visual target.

  M4's skinned bodies and Vehicles build on the first two. The third is cheaper to change before M4's creature Generators exist.
- **Content and polish:** grass that is too sparse, generated leaves and bark without the detail real ones show, branching that reads as artificial, no far meadow colour, no clouds, and shadows that redraw too much. These need no change before M4, but they are what the maintainer sees.

The engine's focus stays on generated content: every slice improves the Generators, and imported meshes stay an option for games, not the engine's path.

## Exit criterion (proposed)

The scripted walk from the meadow into the forest, Photoreal, **High at a 67% Render Scale to 1080p output**, meets both halves of one pair ([visual-foundation-budget.md](../research/visual-foundation-budget.md)):

- **Look:** a dense meadow with flowers to 100 m and its colour continuing to the horizon; full crowns of generated leaves with venation, margins, translucency and twig structure, and branching that reads as the species; distant forest as continuous canopy; contact shadows; cumulus clouds; no visible aliasing or shimmer in motion. Three scene goldens at the walk's camera stops are approved by the maintainer.
- **Cost:** a GPU Frame of at most 2.3 ms p95 on the RTX 5090, as a tripwire. On a 3060-class GPU, the calibration run meets the World share of 11.5 ms.

## Slices, in priority order

Effort counts focused working days for one agent-assisted developer.

| # | Slice | Class | Effort | Depends on | Unblocks |
| --- | --- | --- | --- | --- | --- |
| N1 | Thin G-buffer pre-pass (depth, normal, roughness, motion) | F | 7 to 10 days | – | N2, N9; GTAO and contact shadows on this Frame's depth |
| N2 | TAA with a Render Scale (TAAU) | F | 10 to 15 days | N1 | N4, N6, N9, N10; an upscaler plug-in; M4's motion vectors |
| N3 | The determinism boundary (ADR 0029) | F | 4 to 6 days | – | Cheap art iteration in N5 to N8; M4's creature Generators |
| N4 | Budget baseline and scene goldens | F | 3 to 4 days | N2 | Honest per-pass numbers for every later slice |
| N5 | Generated leaves, twigs and bark | P | 10 to 12 days | N3 | Sharper leaves; N6's flower heads; N7's crowns |
| N6 | Grass system | P | 10 to 15 days | N2, N3, N5 | N8's far colour; M4's grass bending |
| N7 | Tree growth and species architecture | P | 10 to 15 days | N3, N5 | Trees that read as their species |
| N8 | Terrain look and far field | P | 8 to 10 days | N6 | The horizon half of the look |
| N9 | Shadow casters, cache and contact shadows | P | 6 to 8 days | N1, N2 | The tripwire; grass and leaf contact |
| N10 | Clouds | P | 8 to 10 days | N2 | The sky half of the look |
| N11 | The exit run | – | 2 to 3 days | all | M4 |

**F work** is N1 to N4: about 5 weeks. **P work** is about 12 weeks. A short variant runs only the F work before M4 and lets N5 to N10 run alongside M4, since they touch other files. The full phase is recommended, because M4's sample rides through this same landscape.

Each slice in detail: [nature-foundation-slices.md](nature-foundation-slices.md).

## What this phase absorbs

| Item | Where |
| --- | --- |
| "Sharper leaves at close range" card | N5 (generated leaves) and N2 (dither) |
| Forest review (b): TAA with wind motion vectors | N1, N2 |
| Forest review (b): sun contact shadows | N9 |
| Forest review (b): single-sample threshold | N2 |
| Forest review (b): grass root darkening, grass-coloured ground | N6, N8 |
| Forest review (b): thin grass under the canopy | N6 (the Grass Field reads the trees' crowns) |
| Forest review (b): slope-aware sinks | N8 |
| Per-Node terrain error | A follow-up after N4, measured |
| M3 plan's "later rendering": TAA | N2 |

## Proposed roadmap change (R)

For the maintainer to accept or change. Nothing in the roadmap is edited by this proposal.

1. **Close M3** on slice 23's measured numbers as an interim baseline: about 4.3 ms p95, native 1080p, MSAA off, with its known gaps. Do not cut more content to reach 2.5 ms.
2. **Add a phase "Nature foundation"** between M3 and M4. It delivers N1 to N11. Its sample slice is the same walk, meeting the High pair. Its spikes first are the N5 comparison sheet and the mid-range calibration run.
3. **Carried over table:** add the forest review's (b) items as rows for this phase, not M4. Add rows for FSR, DLSS and XeSS plug-ins, per-Node terrain error and imported surfaces for games, as later work.
4. **M7:** add probe GI for interiors and villages. **A later rendering milestone:** meshlets, a visibility buffer, geometry foliage and virtual shadow maps, each when a measured budget needs it.
5. **ADR 0029** decided before N3 and before M4's creature Generators.
6. **M4's plan** adopts N1's rule that every vertex path, skinned and Vehicle included, writes motion and normals. If M4's boat ships water, it adds water's transparency, refraction and SSR on the pre-pass.
7. **Transparency and GPU particles:** no milestone names them yet. Put them with water (M4) and with M6 or M7's effects ([visual-foundation-features.md](../research/visual-foundation-features.md#roadmap-changes-this-suggests-r)).
8. **A later lighting milestone:** optional hardware ray tracing (shadows, AO, probe GI) as a visibility tool over probes, with our own or MIT-licensed denoisers.
