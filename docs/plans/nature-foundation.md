# Nature foundation: the phase between M3 and M4

Status: **accepted**, runs in full before M4; no session started; [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md) accepted (D1) · The executable plan of the phase in the [roadmap](../design/roadmap.md). Research: [visual-foundation.md](../research/visual-foundation.md) and its parts ([index](../research/index-nature-foundation.md)).

## Why

M3's forest works, but it looks dated and misses its budget: 5.1 to 5.2 ms p95 in M3's final 60 s walks (4.3 ms in 30 s ones) against 2.5 ms on the RTX 5090 at 1080p. Two kinds of cause:

- **Foundation:** no TAA, motion vectors or Render Scale; no depth pre-pass, nor the thin G-buffer that screen-space effects read; a determinism rule that makes every art change expensive; a budget with no visual target. M4's skinned bodies and Vehicles build on the first two, and the third is cheaper to change before M4's creature Generators exist.
- **Content and polish:** sparse grass, generated leaves and bark without the detail real ones show, branching that reads as artificial, no far meadow colour, no clouds, shadows that redraw too much.

The engine's focus stays on generated content: every look slice improves the Generators toward realism. Imported meshes stay an option for games, not the engine's path.

## Exit criterion

The scripted walk from the meadow into the forest, Photoreal, **High at a 67% Render Scale to 1080p output**, meets both halves of one pair ([visual-foundation-budget.md](../research/visual-foundation-budget.md)):

- **Look:** a dense meadow with flowers to 100 m and its colour continuing to the horizon; full crowns of generated leaves with venation, margins, translucency and twig structure, and branching that reads as the species; distant forest as continuous canopy; contact shadows; cumulus clouds; no visible aliasing or shimmer in motion. The look at the walk's camera stops is approved by the maintainer, on real-GPU sheets.
- **Cost:** a GPU Frame of at most 2.3 ms p95 on the RTX 5090, as a tripwire. On a 3060-class GPU, measured on a laptop RTX 3070 (115 W), the walk meets the World share of 11.5 ms.

A second pair holds the low end, on **an AMD integrated GPU (RDNA)**, a real measurement and a second vendor:

- **Look:** Low's target from the budget research: grass to 40 m then ground colour, early Impostors, 2 cascades, no GTAO, a flat cloud layer. It reads as a meadow and a forest, not a photo.
- **Cost:** the Low preset, 50% Render Scale, holds 30 fps (33.3 ms p95) at 720p output. N0b checks this against the iGPU's measured class; the maintainer kept 30 fps at N4a (2026-12-18), against 96.4 ms p95 measured there ([nature-results-baseline.md](nature-results-baseline.md#lows-target)). Its numbers carry the iGPU's caveats: shared memory, CPU and power limits.

## Sessions

One session is one slice and one pull request, run as M3 was: research first, an Opus review, merge on green CI, and the maintainer's approval for anything a player sees. How: [nature-foundation-sessions.md](nature-foundation-sessions.md). Briefs: [rendering core](nature-foundation-sessions-core.md), [determinism, leaves and progressive content](nature-foundation-sessions-content.md), [grass](nature-foundation-sessions-grass.md), [trees, terrain, light, sky and exit](nature-foundation-sessions-world.md). What each N builds: [nature-foundation-slices.md](nature-foundation-slices.md). Risks: [nature-foundation-risks.md](nature-foundation-risks.md).

**GPU:** M measures on the desktop queue (the 5090 or the integrated GPU), and no two M sessions run there at once; L runs on the laptop queue (a laptop RTX 3070 (115 W)), which is independent; C takes the desktop GPU briefly for captures, between M runs; – needs none. Effort is in nominal working days.

| # | Session | Lane | Days | Depends on | GPU |
| --- | --- | --- | --- | --- | --- |
| N0a | Spike: leaf and bark comparison sheet. Done: content, not renderer ([nature-leaf-reference.md](../research/nature-leaf-reference.md)) | Spike | 1 | – | C |
| N0b | Spike: laptop and integrated GPU calibration. Done: the 3060 class costs 5.3 times the 5090, not under 5.0; the iGPU is blocked (#144), Low provisional ([nature-calibration.md](../research/nature-calibration.md)) | Spike | 1–2 | – | M, L |
| N1a | Depth pre-pass with `EQUAL` shading. Done: foliage draw 1.88 to 1.24 ms p50 ([results](nature-results-core.md#n1a-depth-pre-pass-with-equal-shading)) | Core | 3–4 | – | M |
| N1b | GTAO on the pre-pass. Done: same Frame, pre-pass normals, 0.25 ms on a laptop 3070 either way ([results](nature-results-core.md#n1b-gtao-on-the-pre-pass)) | Core | 2–3 | N1a | C |
| N1c | Motion vectors. Done: every pre-pass path writes RG16F motion, exactly 0 when still ([results](nature-results-core.md#n1c-motion-vectors)) | Core | 3 | N1a | – |
| N2a | TAA: jitter, history, resolve. Done: 0.087 ms p50 on the RTX 5090 at 1080p, MSAA off under it ([results](nature-results-core.md#n2a-jitter-history-and-the-resolve)) | Core | 4 | N1b, N1c | M |
| N2b | Temporal dither, fades and GTAO. Done: soft coverage under TAA, fades shade once, GTAO −31% under TAA ([results](nature-results-core.md#n2b-temporal-dither-fades-and-gtao)) | Core | 2–3 | N2a | C |
| N2c | Render Scale and the upscaler seam. Done: TAAU from 50 to 100%; at 67% the Frame falls 22% on a laptop 3070 (12.4 to 9.7 ms p50), RCAS ([results](nature-results-core-2.md#n2c-render-scale-and-the-upscaler-seam)) | Core | 3–4 | N2b | M |
| N2d | FSR 3.1 as an upscaler plug-in. Done: FSR 3.1.4 behind the seam for win-x64 and linux-x64, TAAU the default and fallback; at 67% FSR's upscale costs 0.99 ms against TAAU's 0.53 on a laptop 3070 ([results](nature-results-core-2.md#n2d-fsr-31-as-an-upscaler-plug-in)) | Core | 4–5 | N2c | M, L |
| N3a | Look Revision and the output split (**done**) | Content | 2–3 | – | – |
| N3b | Test migration and FLIP drift checks (**done**) | Content | 3–4 | N3a | – |
| N3c | Renderer goldens on fixture content (**done**) | Content | 2 | N3b | – |
| N4a | Per-pass tripwires and the Quality table | Core | 2–3 | N2c, N0b | M, L |
| N4b | Camera stops as named poses. Done: `--stop meadow`, `edge`, `interior`, `close`; scene goldens dropped (maintainer, 2026-12-19) ([results](nature-results-core-2.md#n4b-camera-stops-as-named-poses)) | Core | 1–2 | N3c, N4a | – |
| N4c | Engine captures (maintainer, 2026-12-19). Done: `--record` clips from the engine's readback at a fixed clock step, per-window capture, `--output-size` with a 0.04 ms present on a laptop 3070, a DPI-aware sample ([results](nature-results-core-2.md#n4c-engine-captures)) | Core | 2–3 | N4b | – |
| N5a | Leaf Generator | Content | 3–4 | N3a, N0a | – |
| N5b | Twig Generator and baked atlas. Done: twigs baked on the CPU, 1.3 to 1.7 s a species, about 20 to 35% coverage at true size ([write-up](../research/nature-twig-generator.md)) | Content | 3–4 | N5a | – |
| N5c | Bark Generator | Content | 3 | N3a, N0a | – |
| N5d | The sample's species, Close-stop approval. Built: cards from the baked atlas's measured footprint, the species on baked twigs and bark tiles; foliage +7% and shadows +21% at p50 on a laptop 3070 ([results](nature-results-content.md#n5d-the-samples-species-and-the-close-stop-approval)); approved 2026-12-18 | Content | 2 | N5b, N5c, N2b, N4a, N9c | C |
| N6a | Grass Field. Done: thins under crowns, bare at trunks and rocks, seamless between Nodes; 7.3 ms a Surface Chunk on a laptop CPU ([results](nature-results-grass.md#n6a-grass-field)) | Content | 3 | N3a | – |
| N6b | Blades | Content | 4 | N6a, N5a, N2b, N4a | M |
| N6c | Flowers, debris and the hand-over | Content | 3 | N6b | M |
| N6d | Grass that bends and is trampled | Content | 3 | N6b | C |
| N7a | Self-organising growth. Done: buds compete for light, shaded limbs are shed; the broadleaf's crown interior holds a fifth of its shell's leaf density, and a closed stand lifts its crown base from 31% to 58% of the height ([results](nature-results-trees.md#n7a-self-organising-growth)) | Content | 4 | N3a | – |
| N7b | Species architecture and light context. Done: beech, birch and spruce each grow by their own architecture (Troll, Rauh made sympodial, Rauh/Massart with whorls of six), their branch angles, lengths and widths by order within each species' targets, and an interior context lifts the crown base to about half the height ([results](nature-results-trees.md#n7b-species-architecture-and-light-context)) | Content | 4 | N7a | – |
| N7c | The sample's forest by context | Content | 2 | N7b, N5d | C |
| N8a | Macro colour and the far field | Content | 4 | N6c, N4a | M |
| N8b | Ground texturing and slope-aware sinks | Content | 3 | N4a | C |
| N9a | Caster Levels and the shadow cache. Built: opaque, still Caster Levels and cached cascades from 1 on, redrawn by dirty rects; `shadows` −65% / −78% at p50 / p95 on a laptop 3070 at 1280 × 720 ([results](nature-results-world.md#n9a-caster-levels-and-the-shadow-cache)) | Core | 4 | N4a, N7b | M |
| N9b | Contact shadows. Built: a jittered march over this Frame's depth that TAA averages, for grass and rocks, 30 cm thick after the maintainer's review; 0.097 ms p50 on a laptop 3070 at the pinned walk, about +0.3 ms on the GPU Frame ([results](nature-results-world.md#n9b-contact-shadows)) | Core | 3 | N2b, N4a | M |
| N9c | Forest-interior light and exposure calibration: canopy sky light and the meter from measured stands and photos, before N5d is judged | Core | 2–3 | N2b | C |
| N10a | Cumulus. Built: volumetric cumulus at a third of the resolution with their own history, from a Recipe; the `clouds` pass 0.35 ms p50 on a laptop 3070 at High, 67% to 1080p ([results](nature-results-world.md#n10a-cumulus)) | Core | 4 | N2c, N4a | M |
| N10b | Cloud shadows and the flat layer | Core | 3 | N10a | M |
| N10c | Cumulus cauliflower ([#249](https://github.com/ShyRed/CaelithasEngine/issues/249)). Built: domed, lobed cumulus instead of boxes, a Catmull-Rom upsample and sub-texel rays on a still camera, SDR Scripted Run stills first; the `clouds` pass about 0.52 ms p50 on a laptop 3070 at High, 67% to 1080p ([results](nature-results-world.md#n10c-cumulus-cauliflower)) | Core | 3 | N10a | M |
| PC1 | One Generation pool and the throttle, merged with risk 12's terrain-streaming session ([design](../design/progressive-content.md)). Done: laptop warm terrain 4.58 to 1.75 s, 23 to 15 Generation threads ([results](nature-results-progressive.md#pc1-one-generation-pool-and-the-throttle)) | Core | 3–4 | N4a | L |
| PC2 | The sample's forest arrives progressively: Ladders, Stand-ins, arrival fades; before the Worlds phase. Built in two rounds: laptop first trees 9.8 to 1.7 s cold, cold Settled 42.9 to 41.7 s; the 1 s, 0.5 s and Visible bars missed ([results](nature-results-progressive.md#pc2-the-samples-forest-arrives-progressively)) | Content | 3–4 | PC1, N5d | L |
| N11 | The exit run | Exit | 2–3 | all | M, L |

## Lanes and the critical path

- **Rendering core:** N1a → N1b and N1c side by side → N2a → N2b → N2c → N4a → N4b, then N2d, N9 and N10. N9c, the forest light, needs only N2b and goes before N5d.
- **Content:** N3a → N3b → N3c. From N3a, four Generator chains run at once in `Procedural`: N5a → N5b and N5c → N5d; N7a → N7b → N7c; N6a; then N6b → N6c → N8a once N4a has landed, with N6d after N6b. N8b needs only N4a.
- **N1a and N3a start together,** now that ADR 0029 is accepted.

The local GPU is the bottleneck. After N4a every look slice that measures joins one **GPU queue**, and that queue is the critical path: N4a → N2d → N6b → N9b → N6c → N9a → N8a → N10a → N10b → N10c → N11. N2d follows N4a so that N4a's preset table and the content slices are not held up by the plug-in. The orchestrator may swap neighbours in the queue when one is not ready; no two M sessions run at once. The content Generators (N3, N5, N6a, N7) need no GPU and run beside it.

## Start order

1. **Now:** N0a, N1a and N3a; N0b, whose runs take the GPU on N1a's research day, before N1a measures.
2. **After N1a:** N1b and N1c together.
3. **After N3a:** N3b, N5a, N5c, N6a and N7a together (all –). **After N1b and N1c:** N2a.
4. **Then:** N3c, N5b and N7b as their parents merge; N2b, then N2c.
5. **After N2c:** N4a, then N4b, N9c, N5d and N8b, then the GPU queue. N9c lands before N5d, so the new trees are judged in calibrated light. N7c follows N5d, N6d follows N6b.
6. **Progressive content:** PC1 now that N4a has landed, on the laptop queue, as risk 12's session; PC2 after PC1 and N5d. Both land before the Worlds phase.

The orchestrator runs at most four sessions at once (D2), only one of them M. Runs on the integrated GPU are M too: it shares the CPU, so no build, test or other heavy job runs beside them. The laptop queue runs beside the desktop's: N0b's and N4a's laptop runs, the HDR checks, and from N4a on, each look slice's laptop measurement, one at a time. The laptop has the Vulkan SDK and its validation layer since 2026-12-17.

**Shared files, merged one at a time:**

- `mesh.slang` and `shading.slang`: N1a, N1c, N2b, N9c, N9b, N10b, in that order.
- `ambient.slang`, `brdf.slang` and `ExposureMeter.cs`: N9c, N10b.
- `terrain.slang`: N1a, N1c, N6c, N8a, N8b, N10b.
- `gtao.slang` and `AmbientOcclusion.cs`: N1b, N2b, N2c.
- `wind.slang`: N1c, N6b. `grass.slang`: N6b, N6c, N6d. `cull.slang`: N9a.
- `Views/TemporalAa.cs`: N2a, N2b, N2c, N2d.
- `Procedural/Trees` and `TreeRecipe.cs`: N5b, N7a, N7b, N9a; N5b and N7a never together.
- `RenderingFeature.cs` (settings, Quality): N2a, N2c, N4a, N10b.
- `preview.lock.json` and golden PNGs: regenerated after each rebase, never merged by hand.

## Decisions from the maintainer

| # | Decision | Answer |
| --- | --- | --- |
| D1 | ADR 0029 | Accepted on 2026-12-17 ("Yes, accept"), as worded with grass as Visual Output and bending and trampling from an interaction field that reads replicated contacts (N6d). FLIP bounds and lock images as proposed; N3a names the `CE0003` opt-out ([the acceptance step](nature-foundation-sessions.md#adr-0029s-acceptance-step)) |
| D2 | Sessions at once | At most four, only one M |
| D3 | Mid-range card | A laptop RTX 3070 (115 W), reached through Remote Control, is the measured mid-range point; an AMD integrated GPU (RDNA) is the low-spec point (N0b). The RTX 5090, that iGPU and the laptop are the only test points: no session changes any GPU's clocks, power limits or driver settings, or emulates another GPU class (maintainer's rule, 2026-12-17). HDR checks run on the laptop's panel |
| D4 | Approval artefacts | Shown in the session, sent to the maintainer through the orchestrator, verdict in the pull request body |
| D5 | FSR 3.1 | Inside the phase, as N2d; our TAAU stays the default and fallback |

## What this phase absorbs

| Item | Where |
| --- | --- |
| "Sharper leaves at close range" card | N5 (generated leaves) and N2b (dither) |
| Forest review (b): TAA with wind motion vectors | N1c, N2a |
| Forest review (b): sun contact shadows | N9b |
| Forest review (b): single-sample threshold | N2b |
| Forest review (b): grass root darkening, grass-coloured ground | N6c, N8a |
| Forest review (b): thin grass under the canopy | N6a (the Grass Field reads the crowns) |
| Forest review (b): slope-aware sinks | N8b |
| M3 plan's "later rendering": TAA | N2 |

Left for after the phase, as rows in the roadmap's Carried over table: per-Node terrain error, measured after N4; DLSS and XeSS as opt-in packages; imported surfaces for games; M4's characters and Vehicles writing their contacts into N6d's hook.
