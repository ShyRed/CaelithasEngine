# Leaf clusters on tree cards

Date: 2026-12-16. Brief A2 of [forest-review.md](forest-review.md), from topics 4 and 5 of [forest-review-foliage.md](forest-review-foliage.md). Tags as there: [V] read this session, [S] search summary only, [calc] our arithmetic, [meas] measured here. The decisions are recorded in [flora-generators.md](../design/flora-generators.md#trees).

## The problem

- Before this change, each Level 0 card was one 0.15 m leaf from a 2 × 2 atlas of single leaves, and leaves grew only where a limb was at most 4× the finest twig's radius. Levels 1 to 3 merged cards but showed the first member's single leaf, scaled up.
- Most trees in view draw at Levels 1 to 3, so the forest showed bare limbs under a few giant leaves.
- The 20,000-triangle budget was not the cause.

## What practice does

- [S] SpeedTree's Leaf Mesh Generator makes "clusters": many-leaf texture maps, or the low-triangle mesh used to render them. Its documentation warns that per-leaf lighting nuance can be lost to texture resolution and mip filtering (https://docs.speedtree.com/doku.php?id=glossary; the site refused the fetch, so this is a search summary).
- [S] SpeedTree's leaf LOD uses fewer, larger leaf instances as the camera moves away. Since version 5 it no longer fizzles them out with alpha: some instances shrink away while the rest grow (https://docs.speedtree.com/doku.php?id=overview_level-ofdetail, search summary).
- [S] Artists' practice (Polycount, vendor blogs) is to use leaf clusters, not many single cards, against overdraw; to cut cards close to the leaf cluster; and to raise the texture's leaf coverage before adding cards (https://polycount.com/discussion/204716/foliage-polycount-vs-alpha-cutout-which-one-to-favour-in-trees, refused the fetch).
- [V] One Unity developer names the same lever: with too many cards for a full canopy, "increase leaf coverage in the texture". They share one atlas and material across all foliage (https://www.gamedeveloper.com/programming/foliage-optimization-in-unity).
- [V] Coverage-preserving alpha mips (Castaño 2010) are already in `TextureMips`. Hashed alpha and TAA remain the fix for cut-out aliasing ([forest-review-foliage.md](forest-review-foliage.md#5-pixelated-trees-and-grass)).

## Decisions

1. **A leaf-cluster atlas.** New templates `MaterialTemplate.Twig` (broadleaf, birch) and `MaterialTemplate.Needles` (conifer) keep the 2 × 2 layout and its gutter.
   - Cells 0 to 2: one twig of 6 to 12 leaves (from half to all of 12) on a bending stem, or one spray of 11 needled side shoots.
   - Cell 3: a dense fan of three, for merged cards.
   - Two new Splat shapes draw them (`SplatShape.Twig`, `SplatShape.Spray`), with `SplatOptions.Leaves` and `Fan`. They are packed into the shape's upper bytes, so older graphs keep their canonical bytes. A part that would cross the stamp's edge is shortened instead of clipped.
   - [meas] Coverage at the 0.5 cut-off: twigs and sprays 0.38 to 0.44 of their cells, dense fans 0.61 to 0.62.
2. **Needles solid near the shoot.** Gaps between needles only in the outer quarter of each band, with grooves elsewhere carried in height and colour.
   - [meas] With gaps across the whole band, coarse mips averaged it to a flat 50% alpha. BC7 then moved 2% of coverage across the cut-off at some mip; the test allows 1%.
3. **Cards follow the leaf area, not the budget.** `TreeRecipe.LeafCluster` is the Level 0 card's side: 0.5 m broadleaf, 0.55 m conifer, 0.4 m birch. The count is `LeafAreaIndex · π R² / (0.4 · side²)`, capped by the budget.
   - [calc] The default broadleaf gets about 1,390 cards (2,770 triangles) where it had about 6,500 single leaves. Level 0 lands near 9,800 of its 20,000 triangles.
   - Level 1's budget then holds every Level 0 card, so Level 1 shows them unmerged with coarser tubes.
   - The leaf area index now counts leaves, not card squares. At the same index a crown carries about 2.5× the card area it had.
4. **Merged cards show the dense cell.** A card standing for two or more sites uses cell 3. Leaf-cluster cards no longer move into the crown as they grow: since leaves now reach into the crown, a merged card's centre is already inside it.
5. **The silhouette match sees cut-outs.** The mesher matches each level's coverage to Level 0's along X, Y and Z on a 96² grid.
   - A leaf-cluster card is solid in each of its 4 × 4 blocks only with the chance that block holds leaves, taken from footprints measured on the atlases. The hash is of card and block.
   - Gaps therefore sit where every card has them, and they grow with the card, as cut-out leaves do.
   - Opaque squares gave Level 2 4 to 15% too dense and Level 3 3 to 18% too thin. A hash per grid cell instead of per card block left conifer Level 3 seen from above at 85% [meas].
6. **Leaves into the crown.** `TreeRecipe.LeafLimbRadius` (default 10, bushes 4) admits space-colonised limbs up to 10× the finest twig's radius. Weber–Penn needles now cover the outer 80% of each limb, up from 60%.
7. **Bushes unchanged.** A bush passes `LeafCluster` 0 and `LeafLimbRadius` 4, so its output and Version 1 stay as they were.

## Results

- [meas] **Silhouette, cut out by the real atlas** (`Silhouette.Coverage` with a 128² alpha mask), 1,000 Seeds per species:
  - Every level of every tree stays within 15% of Level 0 along each axis, the test's bound.
  - While tuning, the worst Seed reached 13.5%, on Level 3; Levels 1 and 2 stayed within 11%.
- [meas] **Preview.** The tool's rasteriser now cuts tree leaves out by their atlas at 128². The contact sheets read as full crowns, and Levels 0 to 3 match.
  - The old sheets drew cards as solid squares, so they made the before state look fuller than it rendered.
- [meas] **GPU, RTX 5090, 1080p, MSAA off, Photoreal, 14 m/s wind.** The scene was slice 17's: 1,600 broadleaves at 400 a hectare, 256² maps, Impostors ready, in a throwaway test that is not committed.
  - Each number is the fastest of 3 × 300 Frames of the `views` pass. The Frame figure includes shadows. Medians swung by up to 0.5 ms with the clocks.

| View | Before | After | Frame before → after |
| --- | --- | --- | --- |
| Inside the forest, 1.7 m up | 0.98 ms | 1.15 ms | 1.25 → 1.49 ms |
| 60 m from its edge (Levels 2, 3, Impostors) | 0.75 ms | 0.96 ms | 1.15 → 1.42 ms |
| Under a crown, close up | 1.15 ms | 1.39 ms | 1.47 → 1.81 ms |

- **Cost.** Fuller crowns cost 0.17 to 0.24 ms more in the Views pass, about 20 to 28%, and about as much again in shadows. Slice 23 re-measures its forest with them. The leaf area index per species is the knob if the budget needs it back.
- [meas] **Generator cost** (Bench, Release, `--compare origin/main`, 3 alternating rounds): broadleaf 20.1 → 13.8 ms, conifer 16.6 → 10.8 ms, birch 16.6 → 9.6 ms, and the output halves (3.4 → 1.6 MB for the broadleaf), since Level 0 holds fewer cards.
- **Look.** The before shots show bare limbs with a few leaves at the tips. After, the canopy is closed from inside and reads as crowns from the edge.

## Not done

- Leaf AO from crown depth, and bent card normals: they need a vertex byte beside the Wind Word ((b) in the review).
- Species leaf shapes and fronds (M8).
- The single-sample cut-out still dithers in screen space until TAA ([forest-review-foliage.md](forest-review-foliage.md#5-pixelated-trees-and-grass)).
- Cards are squares: cutting them to the Leaf Cluster's outline would save the empty corners' fragments.
- Merged leaf-cluster cards no longer move inward, so coarse levels spill about 0.25 m outside Level 0's crown. The silhouette test holds them to 15%.
- Flutter on a 0.5 m twig reads weaker than on a 0.15 m leaf, about 3° against 11°, at the same tip displacement.
- Birch crowns still show gaps between their twigs.
