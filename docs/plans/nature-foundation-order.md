# Nature foundation: order, decisions and what it absorbs

Status: **accepted** · The lanes, critical path and start order of the [nature foundation](nature-foundation.md) phase, the files its sessions share, the maintainer's decisions, and the items it absorbs. The session table and exit criterion are in [nature-foundation.md](nature-foundation.md).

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
