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
