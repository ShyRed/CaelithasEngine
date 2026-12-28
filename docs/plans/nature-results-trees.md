# Nature foundation results: tree growth and species

What the tree sessions of the [nature foundation](nature-foundation.md) built and measured, N7 ([briefs](nature-foundation-sessions-world.md#n7-tree-growth-and-species-architecture)).

## N7a. Self-organising growth

**Result:** Built ([flora-generators.md](../design/flora-generators.md#trees); research [nature-self-organising-growth.md](../research/nature-self-organising-growth.md), Reference Set [nature-growth-reference.md](../research/nature-growth-reference.md)).

- Broadleaves grow by `TreeGrowth.SelfOrganising` (`SelfOrganisingGrowth`), the new default; conifers keep Weber–Penn and bushes space colonisation, whose output is unchanged.
- The broadleaf grows by it. The birch stays on space colonisation until N7b (maintainer's verdict, 2026-12-18, below).
- The Tree Generator's `Version` is 4: the broadleaf's skeleton changed, and every skeleton gained `TreeSkeleton.Light`, so the birch's and the conifer's hashes moved too. Their meshes and Preview pictures are unchanged.
- New Recipe fields: `ApicalControl`, `ShedThreshold`, `LeafShade`, `BranchAngle`, `Phototropism`, `LatePhototropism`, `Gravitropism`, `LateGravitropism` and `StandShade`. The sample keeps its open-grown trees (`StandShade` 0); N7b names light contexts on top.
- Level 0's leaf cards spread along leafy limbs weighted by each limb's light, capped at open sky, so shaded twigs carry fewer.

**Leaf density by crown depth** (16 Seeds; Level 0's leaf-card centres in the crown's ellipsoid, from the 2nd to the 98th percentile of the leaves on each axis; density per shell of normalised radius r, 1 for an evenly filled crown; the last shell takes the leaves beyond r = 1):

| Tree | r 0 to 0.25 | 0.25 to 0.5 | 0.5 to 0.75 | 0.75 and out | Crown ratio | Internodes |
| --- | --- | --- | --- | --- | --- | --- |
| Broadleaf, before (space colonisation) | 0.43 | 0.54 | 0.55 | 1.33 | 0.64 | 1,093 |
| Broadleaf, open | 0.18 | 0.26 | 0.29 | 1.53 | 0.69 | 4,586 |
| Broadleaf, closed stand | 0.56 | 0.63 | 0.73 | 1.22 | 0.42 | 1,229 |
| Birch, space colonisation (kept) | 0.31 | 0.49 | 0.46 | 1.39 | 0.60 | 739 |
| Birch, self-organised (rejected) | 0.27 | 0.29 | 0.37 | 1.48 | 0.56 | 2,634 |

- **Crowns thin inside:** the inner half of an open-grown crown holds 0.22 of the outer half's density, against 0.49 by space colonisation. A beech's crown is a shell around a leafless core (Fleck 2001, in the Reference Set).
- **Tall boles in a stand:** a closed stand lifts the broadleaf's crown base from 31% to 58% of its height. Measured crown ratios in beech stands are 0.47 to 0.50; the model gives 0.42. A stand-grown crown thins less inside: it is short, so most of it is shell.
- **Open-grown crowns** stay short of the photographs' 0.75 to 1.0, as before: the Recipe's `CrownBase` floor (0.3 and 0.35 of the height) holds them there.

**Cost** (Bench `Tree.*`, three alternating runs a side against main, desktop): broadleaf 17.4 ms before, 34.0 ms after (noise floor 7%); birch and conifer unchanged. Growth takes 12 to 16 ms of a tree; the rest is the levels, as before.

**Start-up**, measured with the self-organised birch, which costs more than the kept one (RTX 5090, desktop, High at 1280 × 720; Play, warp to 150 minutes after sunrise, face 255°, settle, `--measure 10`; the cold run with `--rebuild-cache`): the forest's Assets took 4.7 s cold and 1.1 s warm, against M3's bars of 20 s and 2 s and N0b's 5.5 s and 0.9 to 1.0 s on the same GPU. No Frame was slower than 60 fps in either measured window. The three broadleaves add about 17 ms of worker time each.

**Smoke run:** `dotnet test -c Release --project tests/CaelithasKingdoms.Tests --filter-trait Category=LocalGpu` on the RTX 5090: Passed, 2 of 2.

**What a player sees:** the sample's broadleaves show limbs and gaps inside their crowns instead of an even ball of leaves, with a little more of the crown low down. Heights, crown widths, leaf area, the birches and the conifers are unchanged. N5d switches the species later.

**Tests:** the skeleton's golden hash for the broadleaf, birch, conifer and a stand-grown broadleaf (Windows; Linux in CI); across 1,000 Seeds (`Slow`), open and in a stand, the top is at the height and no internode is stretched past two steps (the tree reaches its height within its node budget), every node keeps the pipe rule, and every limb but the trunk holds at least the shedding threshold; over 32 Seeds, the crown thins inside and a stand raises its base.

**Maintainer's verdict** (2026-12-18): the broadleaf is approved as it is. The self-organised birch crowded its leaves at the top on thin, nearly bare lower limbs, like a broom, where a silver birch carries leaves along long hanging branchlets down most of its crown. So the birch keeps space colonisation until N7b gives it its architecture. Its tuning (`LeafShade` 0.5, `ShedThreshold` 0.15) is recorded in the research write-up.

**Not done:** dead stubs on a clear bole (a shed limb goes whole); relative light in the crown as a statistic; species architecture and light contexts by name (N7b).

## N7b. Species architecture and light context

**Result:** Built ([flora-generators.md](../design/flora-generators.md#trees); research [nature-species-architecture.md](../research/nature-species-architecture.md), Reference Set [nature-species-reference.md](../research/nature-species-reference.md)).

- All three species grow by Self-Organising Growth, each from its Species Architecture: three `TreeOrder`s (trunk, limbs, twigs) with monopodial or sympodial axes, continuous branching or whorls, angle, divergence, internode length and tropisms young and late; with λ, the shedding threshold and `ReiterationAge`. Beech is Troll's model, birch Rauh's made sympodial with pendulous twigs, spruce between Rauh's and Massart's with whorls of six under a conical envelope (`TreeCrown.Conical`).
- `TreeLight` (open, edge, interior) replaces `StandShade`. Edge shades the −X side only, so the crown leans to +X; interior shades every side, its stand as dark as the species' own leaves (`LeafShade`).
- The Tree Generator's `Version` is 5: every species' skeleton changed. `TreeSkeleton.Branching` measures branches by order, and `TreeRecipe.Targets` holds each species' ranges, which Preview's flora report prints beside the statistics.
- The birch moves to Self-Organising Growth. Its leaves hang on pendulous twigs down most of the crown, under ascending limbs: no broom. The spruce leaves Weber–Penn for a cone of whorls to the ground with a needled leader.

**Branch statistics by order** (16 open-grown Seeds, means; targets in brackets, [V] measured, [S] secondary, [M] from the photographs):

| Species | Order 1 angle | Order 2 angle | Length / parent, 1 and 2 | Width / parent, 1 and 2 |
| --- | --- | --- | --- | --- |
| Beech | 49° (30 to 60 [S]) | 48° (35 to 75) | 0.36, 0.53 (0.2 to 0.5, 0.3 to 0.7 [M]) | 0.54, 0.69 (0.35 to 0.7, 0.5 to 0.9 [M]) |
| Birch | 43° (25 to 55 [M]) | 71° (40 to 85) | 0.37, 0.38 (0.25 to 0.5, 0.2 to 0.5 [M]) | 0.55, 0.71 (0.3 to 0.7, 0.5 to 0.9 [M]) |
| Spruce | 79° (70 to 95 [V]) | 52° (40 to 70 [V]) | 0.15, 0.22 (0.1 to 0.3, 0.1 to 0.35 [M]) | 0.22, 0.35 (0.1 to 0.3, 0.25 to 0.6 [M]) |

**Crown ratio by light context** (32 Seeds, Level 0's leaves): beech 0.76 open, 0.75 edge, 0.55 interior; birch 0.76, 0.75, 0.64; spruce 0.95, 0.87, 0.49. Edge crowns lean 8 to 11% of the height to the open side. N7a's broadleaf reached 0.69 open, short of the photographs' 0.75; the beech's lower crown base (0.18), spiral limbs and slightly stronger apical control (0.53) now reach 0.76 with limbs spread through the crown.

**Misses:** the spruce's thickest limb at 2 to 3 m is 0.16 of the stem's radius against 0.09 to 0.10 measured; its pipe exponent is 2 (da Vinci's rule), and the pipe model still thickens a spruce's limbs. Exactly two-ranked sprays stacked into opaque layers in the 0.3 m shadow grid, so a limb's or twig's two ranks tilt up to 0.6 rad. Branch stubs on stand-grown boles are still not modelled.

**Cost** (Bench `Tree.*`, five alternating rounds against main, laptop RTX 3070 machine): beech 35.6 ms before and 29.8 ms after (noise floor 3%), spruce 14.9 and 35.5 ms, birch 13.0 and 33.9 ms; each allocates only its output, 1.9, 2.3 and 2.1 MB. The spruce and birch now cost what a self-organised beech does.

**Start-up** (laptop, High at 1280 × 720; Play, warp to 150 minutes after sunrise, face 255°, settle, `--measure 10`; cold with `--rebuild-cache`): the forest's Assets took 6.1 s cold and 1.01 s warm, against main's 6.1 s and 0.92 s and the bars of 20 s and 2 s, with no Frame slower than 60 fps in either window. The run went through a test host whose clock may follow the game rather than the wall, so the cold figure cannot show N7b's added work: six of the sample's nine tree variants are spruce or birch, about 6 × 21 ms ≈ 0.13 s more worker time on that machine.

**Smoke run:** `dotnet test -c Release --project tests/CaelithasKingdoms.Tests --filter-trait Category=LocalGpu` on the laptop: Passed, 2 of 2. The full `dotnet test` on the desktop passed 1,816 of 1,816, the sample's Scripted Runs on its RTX 5090 included.

**What a player sees:** the beech's crown is fuller and rounder and starts lower; the birch's crown is a wider ovoid with leaves hanging in curtains down most of it; the spruce is a dense cone to the ground instead of a thin spire. Heights, leaf materials and the open-grown placement are unchanged; N7c gives the forest its contexts and N5d its new leaves.

**ICTree** cannot serve as a Preview report: its repository is MIT, but its project page forbids commercial use without permission and its weights carry no licence. Nothing of it enters the repository.

## N7c. The sample's forest by context

**Result:** Built ([procedural-content.md](../design/procedural-content.md#cpu-scatter), [sample-game.md](../design/sample-game.md#the-forest-m3); research and Reference Set [nature-forest-context.md](../research/nature-forest-context.md)). **Maintainer's verdict, 2026-12-21:** approved on the Edge, Interior and Close sheet and a walk from the meadow into the stand, with follow-ups for the forest-edge mantle (#274) and denser spruce tops (#275).

- **Light Context in the CPU Scatter:** a layer's `ScatterLightContext` gives each instance a context from its own layer's instances within a radius, in the Scatter's fixed point.
  - Open below 3 instances; Edge by Rayleigh's test, |Σo|² ≥ 4 · Σ|o|²; Interior otherwise.
  - Each context rolls the variant by its own weights.
  - An Edge instance turns its +X away from the instances around it, as `TreeLight.Edge` grows.
  - The Scatter Generator's `Version` is 2.
- **The sample:** each species has two individuals grown inside a stand and one at an edge, nine meshes as before.
  - Shares of broadleaf, conifer and birch are 45/30/25 inside and 35/25/40 at an edge.
  - An Open tree draws an edge individual.
  - A species' first mesh comes before any second one.
- **#177, the stand-grown spruce:** its `LeafShade` of 1.4 made its stand darker than a beech's, though a spruce stand lets 4% of the sky through against beech's 1.3%. A new Recipe field, `StandShade`, sets the stand apart from the crown; the spruce's is 0.8. The Tree Generator's `Version` is 6. Only the stand-grown and edge spruce skeletons moved.

**Context by stand** (the Procedural tests' ground, 550 stems a hectare, edge on an altitude contour; sweep in the slice's notes): at R = 15 m and k = 4:
- all 84 trees deeper than 17 m are Interior;
- all 22 within 3.75 m of the edge are Edge, and they face the open ground;
- at R = 10 m only 7 of 15 edge trees were found.

**The stand-grown spruce** (16 Seeds; live crown from the 2nd percentile of leaves, bulk from the 10th):

| | Live crown | Bulk crown | Widest radius |
| --- | --- | --- | --- |
| Before (stand as `LeafShade` 1.4) | 0.49 | 0.33 | 0.066 H |
| After (`StandShade` 0.8) | 0.73 | 0.53 | 0.107 H |
| Measured | 0.62 to 0.75 [V] | 0.4 to 0.6 [S] | 0.08 to 0.12 H [M] |

The limb point of #177 needed no change: the 0.09 to 0.10 was measured in stands. The stand-grown spruce's thickest low limb is about 0.07 of the stem, and open-grown trees carry thicker ones (0.17 here), as branch diameter rises with spacing.

**Cost**, on a laptop RTX 3070 (115 W):
- **Bench** (`Scatter.Forest*`, two alternating rounds a side, no allocations either way):

  | Baseline | Scatter.ForestNode | Scatter.ForestNodeCorner |
  | --- | --- | --- |
  | main ca81daa, full count | +44.7% | +34.1% |
  | main dc1606c, instance bits | +34.4%, 369 to 496 µs | +27.9% |

  That is over the plan's +25% bar: +127 µs per 76 m Node on a worker thread. The orchestrator accepted it, as the bigger window, not the count, takes most of it and start-up did not move.
- **Start-up**, from Play: High, Photoreal, FIFO, 1280 × 720; main dc1606c, cold `--rebuild-cache`.

  | Seconds | Main | 15 meshes | 9 meshes |
  | --- | --- | --- | --- |
  | First trees, cold | 3.48, 3.58 | 3.56, 3.31 | 3.33 |
  | Visible, cold | 3.86, 4.57 | 4.58, 4.19 | 4.12 |
  | Settled, cold | 42.3, 42.4 | 51.2, 50.7 | 39.7 |
  | First trees / Visible / Settled, warm | 2.34 / 2.54 / 16.8 | 2.23 / 2.48 / 16.3 | – |

  Fifteen meshes (three interior and two edge per species, the maintainer's first choice) cost cold Settled 20%, over the 10% bar, so the sample takes the agreed fallback of nine (#273).
- **Forest walk** (slice 23's walk from the Edge still): High, Photoreal, TAA, 67%, 1280 × 720, uncapped; 3,000 Frames after 600; two alternating pairs against main dc1606c; means of two, p50 / p95. The triangle and command counts hold, so there is no re-budget.

  | | Main | N7c | Change |
  | --- | --- | --- | --- |
  | Instances | 416,535 | 416,535 | 0 |
  | Commands | 200.5 / 226.5 | 197.5 / 224 | −1.5% / −1.1% |
  | Triangles (Views) | 4.45M / 5.17M | 4.26M / 4.90M | −4.3% / −5.2% |
  | GPU Frame, ms | 7.11 / 7.89 | 7.14 / 7.91 | +0.4% / +0.2% |
  | `shadows`, ms | 1.09 / 1.45 | 1.13 / 1.49 | +4.1% / +2.8% |
  | Foliage shading, ms | 1.51 / 1.69 | 1.46 / 1.62 | −3.2% / −3.9% |

**Look:** the spruces have full crowns instead of bare poles with tufts, and stand trees have clear boles under high crowns. Two gaps remain against the photographs:
- **The edge:** a band of bare trunks shows under the canopy along the meadow, where the edge photographs show foliage to the ground: young trees and shrubs, and crowns low on the open side (#274).
- **Spruce tops at range:** the interior spruces' tops clear the beech canopy as whorled tufts. The upper crown is full by leaf share and radius, so the cause is the spruce's top architecture (#275, [fixed](nature-results-forest.md#spruce-tops)).

**Follow-ups:** #273, each tree variant's cold Settled cost; #274, the forest-edge mantle; #275, denser spruce tops at range.

## Leaves clear of the trunk

Up close, a spruce's trunk wore what looked like huge leaves: needle sprays that started inside the trunk, on its axis, and lay flat against the bark. A card now starts where its limb is clear of the bark ([flora-generators.md](../design/flora-generators.md)), for all three species. Bushes are unchanged.

- **The stand-grown spruce's crown** had passed its test only by needles inside the wood: without them its live crown was 0.57 of the height, against the measured 0.62 to 0.75. `StandShade` goes from 0.8 to 0.5, so low limbs live longer and the crown is 0.65. Its widest radius grows from 0.145 to 0.183 of the height, wider than the measured 0.08 to 0.12.
- **What moved:** the skeletons of the edge and the stand-grown spruce, the leaf cards of all three species, `Version` 8 and Look Revision 5. A spruce keeps its 2,362 cards.
- **Cost** at Low on an AMD integrated GPU (RDNA 2), two alternating pairs in one speed state: the forest walk 29.8 ms p95 before and 29.9 ms after, of 33.3; `close` +0.15 ms at p50; the edge and the interior within 0.1 ms.
