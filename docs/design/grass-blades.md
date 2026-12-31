# Grass blades

Status: built (N6b; cards N6c-2) · How the renderer grows grass blades, flower heads and fallen leaves from each Node's Grass Field ([procedural-content.md](procedural-content.md#grass-field)), every Frame, per View. Research and Reference Set: [nature-grass-blades.md](../research/nature-grass-blades.md). Results: [nature-results-grass.md](../plans/nature-results-grass.md#n6b-blades). The mechanics are in `grass.slang`, `GrassDraw`, its CPU twin `BladePlacement` and `GrassWind`.

## Decisions

| Decision | Choice | Why |
| --- | --- | --- |
| Where blades come from | Generated each Frame per View from the Grass Field, stored nowhere | Memory does not grow with density, thinning follows the camera, and N6c and N6d plug into one shader |
| Tiles | One per Surface Chunk quad (4 × 4 field texels, about 1.2 m), candidates on the Node's lattice | Candidates never move with the camera or the floating origin |
| Thinning | A stratified roll `(i + u) / N` per candidate; a tile visits only those that can pass at its nearest point | A far survivor is always a near survivor, so nothing flickers, and far tiles cost a few threads |
| Density by distance (`BladeDistances`) | All to `Full`, half per distance doubling at twice the width to `Knee`, then as the square of the distance to `Far`, widened to at least 1.2 px. High: 400/m², 3, 15, 60 m (5 m measured 0.03 ms over the gate on the Edge walk) | The brief's rule near; past the knee, blades per pixel stay level. The ground carries the sward under and past `Far` ([ground-cover.md](ground-cover.md)) |
| Shape | A cubic Bézier (Ghost of Tsushima's), arc kept to the blade's height after the wind; 15 vertices near, 7 far, the far set's points a subset of the near's; near while over 40 px tall | A blade switching lists keeps its points |
| Clumps | The nearest of 3 × 3 jittered points on a 0.6 m grid sets facing, height, lean and a colour offset | Tufts that lean together, as the Reference Set shows |
| Kinds | The Grass Field's four weights pick each blade's kind, with its own colour and width (6 to 10 mm, two to three times the floras'); a shaded midrib, no texture | A drawn blade stands for several real leaves; at the stops a blade is a few pixels wide, so a venation atlas waits for a closer camera (#277) |
| Sun shadow | Taken once per blade in the blade pass, at 0.6 of its height; contact shadows stay per pixel, of which a blade receives half | Per pixel it cost about 1 ms on thin blades on a laptop RTX 3070 (115 W); the maintainer chose per blade (2026-12-21) |
| Normals | Bent ±30° across the width, blending towards up with distance | A rounded blade, and specular that does not sparkle at a sub-pixel width |
| Root darkening (N6c) | A blade's light falls as `root^(1 − t)` from tip to root, `root` 1 to 0.55 by the field's density, easing to 0.8 between `Knee` and `Far` | A dense sward's floor gets about 13% of the light; dark roots far off read as spots (Ghost of Tsushima) |
| Wind | With `Renderer.Air`, the [gust map](gust-map.md) and small waves on it, a blade bent by 0.054 for each m/s at 5 m; it keeps its bend as a vector in the Node's axes, so it goes the way the gust goes. Without: a periodic value noise of 6 m cells on axes fixed in the camera frame (along and across the wind, chosen again only when it turns or the camera has gone 2 km), scrolled downwind at 1.5 × the wind, its offset integrated in double on the CPU, plus a per-blade sway at 48 cycles a wind period | Gusts belong to the ground and travel over it; neither the clock's wrap nor a change of speed jumps them |
| Motion | The pre-pass places each vertex again with the last Frame's group transform, clock and gust | Motion vectors from the first Frame; no history is kept |
| Cards (N6c-2) | Flower heads on stems and fallen leaves, kept from the blades' candidates and roll in bands below theirs: a head where `roll < share × (FlowerRho / Rho0) × flowers`, else a leaf where `roll < share × (that + (LeafRho / Rho0) × litter × (1 − density))`. `CardDistances` High: 750 and 40 per m², heads to 40 m, leaves to 20 m (the maintainer: "Do the third batch with yellower drifts and more heads"; three times the Reference Set's estimate, to the buttercup-drift photograph) | No candidates of their own, so cards add no visits, a far card is always a near one, and their share never exceeds the blades' (the twin checks it) |
| Card size | Area kept as they thin: × 1/√share, capped at 12, at least 1.5 px | A drift's drawn cover stays level with distance, as the blades' width does |
| Past the heads | Blades take the kind's colour by the drift's cover from above (`750 × flowers × π × 15 mm²`), from 0.85 of the heads' far distance; the Ground Cover map carries it too | Coverage is conserved: the drift's colour does not fade with the heads (the maintainer: heads to 40 m, then drift colour) |
| Card pass | The blade pass writes only a kept card's seed; `grassCards` places, lights and blows the kept cards in whole waves | A card is kept in few threads of a wave, which waited on its work: 0.4 to 0.65 ms at the Meadow, back to +0.02 ms (N6c-2's prototype) |
| Near heads | Within 5 m a head has a tilt of its own, 15 to 60° with some of the turn to the camera kept, never more than 50° away from it; a cup's or a dome's normals by kind; and a state by its hash, 88% open, 8% half open, 4% in bud. Over 5 to 12 m it eases to the far head: half turned to the camera, open, flat | One tilt for all and closed petals made every head the same disc. Far heads keep their look, so a drift's cover and colour from afar don't change |
| Head atlas | `FlowerHeadGenerator` composes each kind's petals from `LeafGenerator`, shaded at their margins and roots at an unchanged mean colour, open, half open and in bud, into a 4 × 4 atlas of 128 px cells at runtime (the Cook runs no Generators), ranked behind the tree meshes; under 4 px, or before it is made, a flat disc or ellipse | A cut-out at a few pixels erodes and bleeds in its mips; a flat card reads the same there |
| Draws | Four counted indirect draws in two calls (near and far blades; heads on stems within 10 m, and quads: heads past it and fallen leaves), clamped to their lists' capacities (`GrassLists`) by a one-thread fix-up, with an overflow flag in `DrawCounts`. One pipeline layout for all: the material table at set 0, the receivers at 1, the Hi-Z pyramid at 2 | Instanced beat vertex pulling by about 0.55 ms (N6b, batch 2); the cards sample the bindless material table |
| Shadow casting | None: blades only receive | #247 stays open: no headroom in the walk |
| Bending under contacts (N6d) | Blades and flower heads read the Interaction Field at their root and lie its way ([grass-interaction.md](grass-interaction.md)) | One field for both, and nothing read while no grass is pressed |

## Cost

High at 67% of 1080p on a laptop RTX 3070 (115 W): the grass parts (`GrassBlades`, `GrassDraw`, `GrassShading`) 1.15 ms p95 at the Meadow stop and 1.30 on the Edge walk against the 1.56 ms gate (N6b); with the cards (N6c-2's prototype) 1.23 and 1.39 (the RTX 5090's 0.30 ms share × 5.2), about +0.1 ms on the Frame against no grass and cheaper than M3's Clumps. The `grass` tripwire row holds the 0.30 ms share. Measured numbers: the results doc.

## Memory

Forty field slots of 594 KB each on the GPU, with their CPU copies: about 24 MB each side. The sample gives grass to at most the forty nearest Nodes (`GrassLayer.MaxNodes`) within its grass reach. A Node is 47 to 83 m a side, by its place on the cube face, so Ultra's reach of about 244 m holds about 28 to 65 Nodes, 38 on average (41 at the Meadow), and more than forty at about 3 in 10 places; High's 215 m at about 1 in 40. The Nodes then left out add no memory and lose no blade: their ground starts about 155 m or more from where the player was planned for, at most 16 m before the next plan, past Ultra's blades (80 m) and the Ground Cover map's sides (128 m); only the map's far corners, up to 181 m, may show the terrain's own sward there (#296). A Node refused a slot, while those of Nodes just dropped are still in use, is offered again each Frame, and the forest settles once it stands.

Per View, one set of lists for both frame slots (#286): the near and far blades, the heads on stems within 10 m, the quads (the heads past it and the fallen leaves), 48 bytes each, and the tile pass's work items, 16 bytes. Only the counts, the settings and the node table are per slot; a barrier at the first View's tile pass orders a Frame's writes after the last Frame's reads on the one queue. `GrassLists` sizes them by the Quality: High's as N6c-2 sized them, every other Quality's scaled by how many blades, visits and cards its distances stand to High's. Blades scale with `Rho0`; cards with their own densities, as `Rho0` cancels in their roll, or with `Rho0` where it is larger, for drifts that take every candidate. Before, every Quality took High's lists per slot, about 35 MB a View.

| Quality | Near | Far | Stemmed | Quads | Items | Per View |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Low | 24,000 | 36,000 | 29,000 | 16,000 | 30,720 | 5.5 MB |
| Medium | 46,000 | 113,000 | 49,000 | 46,000 | 87,040 | 13.6 MB |
| High | 48,000 | 160,000 | 48,000 | 64,000 | 131,072 | 17.5 MB |
| Ultra | 108,000 | 583,000 | 99,000 | 215,000 | 367,616 | 54.1 MB |

Ultra's far blades stand at three times High's (`Rho0 × Full × Knee`) and its heads to 50 m, so its lists are larger than the 35 MB a View that every Quality used to take.

## Readiness

A Node's grass is Visible once its field reaches the GPU (ground shows where it has not) and grows in over 0.25 s; the forest is Settled once every Node given grass, all within the blades' far distance among them, has its field there and the head atlas is made ([progressive-content-kinds.md](progressive-content-kinds.md)).
