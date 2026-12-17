# Twig Generator and the baked Leaf Cluster atlas: research and the Reference Set for N5b

Date: 2026-12-17. Research for slice N5b, building on [leaf-clusters.md](leaf-clusters.md) (today's splatted `MaterialTemplate.Twig` and `Needles` atlases), [nature-leaf-generator.md](nature-leaf-generator.md) (N5a's leaves, which this bakes) and [visual-foundation-generators.md](visual-foundation-generators.md) section 2. Tags as there: [V] read this session from the primary source, [S] secondary or search summary, [calc] our arithmetic, [A] analysis or assumption, [meas] measured here from a photograph or our output.

Species: `Broadleaf` is European beech (*Fagus sylvatica*), `Birch` silver birch (*Betula pendula*), `Conifer` Norway spruce (*Picea abies*).

## 1. How production bakes a Leaf Cluster

- **SpeedTree's cluster workflow** [V] ([Unity SpeedTree Modeler 10, "Clusters"](https://docs.unity.com/en-us/speedtree-modeler/10/clusters)): model one twig, switch the viewport to an orthographic XY view with the branch's base on the frame's bottom edge (it becomes the origin), and export the material. A cutout mesh then trims the empty space with few triangles.
- **Overlap removal** [V] (same page): "cluster plane overlapping" tests leaves at the same camera-space position and removes the occluded ones. Without it a cluster reads as a solid colour from afar.
- **Unified normals** [V] (same page): local orientation set to global makes the leaves face outward; lighting "unify" cuts the normal variance per leaf, for broader highlights; a little variance is added back. Fold and curl deformations are kept small.
- **Maps** [S] (SpeedTree's export-material pages): colour, opacity, tangent-space normal, gloss, AO, subsurface colour and amount. "Streak colours" bleed the opaque colour into the transparent texels so mips do not pull in the background.
- **GPU Gems 3, chapter 4** [V] ([Next-generation SpeedTree rendering](https://developer.nvidia.com/gpugems/gpugems3/part-i-geometry/chapter-4-next-generation-speedtree-rendering)): back-lit transmission dominates a leaf lit from behind; nothing on unified normals or baked AO.
- **Alpha mips** [V] ([Castaño 2010](http://the-witness.net/news/2010/09/computing-alpha-mipmaps/)): each mip's alpha is scaled so the share above the cut-off matches level 0's, found by bisection. `TextureMips` already does this.

## 2. Where to bake

The brief left open: a CPU rasteriser in `Procedural`, or the Impostor baker's GPU path.

- **Size of the job** [calc]: a beech or birch spray is 40 to 70 leaves of 32 triangles; a spruce spray about 22,000 needles of 8, about 180,000 triangles, plus a few hundred shoot pieces. At 1,024² with 2 × 2 samples a texel that is 4 M samples, a few tens of millions of sample tests with overdraw.
- **No published CPU numbers** for an attribute-writing raster [S]; Intel's masked occlusion culling (HPG 2016) is depth-only. At an assumed 100 to 300 M tests a second a core [A], the raster is 0.1 to 0.5 s.
- **GPU path:** `Procedural` may not touch the GPU (package layers), so the bake would move into `Rendering`, run only where a device exists, need an orchestrator slot to measure, and break the Preview's cross-OS hashes (lavapipe rounds differently by CPU vendor, [leaf-clusters review](leaf-clusters.md)).
- **Decision:** CPU, in `Procedural`, exact arithmetic. It is pure, headless and testable. Timings in section 5.

## 3. Reference Set

In [nature-twig-reference.md](nature-twig-reference.md): 23 CC0 or public-domain photographs of twigs and shoots in the reference library (`flora/beech/`, `flora/birch/`, `flora/spruce/`), the floras' and the photographs' numbers, the targets `TwigGeneratorTests` checks, and what the Generator measures. In short:

- **Beech:** distichous on a zigzag axis, petioles 5 to 12 mm, blades tilted 20 to 45°, 10 to 15 leaves a shoot; a 0.5 m card holds a spray of a main shoot and three to five side shoots, about 50 leaves.
- **Birch:** nearly two-ranked, most leaves in twos or threes on short shoots, petioles 20 to 30 mm; open, with little overlap and no layers.
- **Spruce:** needles spiral at 137.5° all round every shoot, 30 to 45° forward, about 15 mm; side shoots of two orders in a flat spray.
- **Coverage at true size** is about 0.2 to 0.35 of a one-twig cell, below the tree mesher's 40%: N5d counts cards from it.

## 4. Decisions [A]

- **One Generator in `Procedural/Trees`,** `TwigGenerator`, whose Recipe holds the species' `LeafRecipe`: the twig's look changes with the leaves', so its key carries the Leaf Generator's Version and Look Revision.
- **The 2 × 2 layout stays:** cells 0 to 2 one twig, cell 3 a fan for merged cards, each rising from the middle of its cell's bottom edge, so the tree mesher's cards, its dense cell and its silhouette tables keep working. A cell is the card's side in metres, and leaves keep their true size; a twig that would cross the gutter is shrunk to fit, and the test holds that to a fifth.
- **Leaves as bent strips** textured by their own leaf from a 4 × 4 Leaf Generator atlas (16 leaves to pick from): droop growing as the square of the distance along the blade, a fold along the midrib, a tilt out of the card's plane (the leaf inclination) and a random twist. Needles are strips turned about their axis to face the front, since a needle is four-sided and looks alike from all round.
- **Drop the hidden leaves** as SpeedTree does: a leaf showing under 15% of its covered samples is removed and the cell drawn again, so its petiole does not poke out and it does not darken the light through the cluster.
- **Unified normals:** a dome tilted 0.6 rad at the cell's edge, mixed 60% with each leaf's own (50% for spruce), with the veins' relief from the leaf atlas. Overlap shading goes into occlusion: horizons within 2.5 cm of each texel and depth below the twig's front, not into albedo, so the renderer's sun still lights it.
- **Thickness and transmittance through every layer** stay in the bundle: the material has no slot for them yet (foliage uses its diffuse colour for transmission, [foliage.md](../design/foliage.md#leaves)).
- **The sample keeps today's atlases until N5d,** which switches the species and recaptures the scene goldens, as N5a and N5c did. Switching here would move renderer goldens before N3c points them at fixtures.

## 5. Cost and start-up

[meas] Bench, Release, Ryzen 7 9800X3D (the desktop that measured M3's start-up), one worker thread, 1,024² atlas, 30 samples, median:

| Benchmark | Median | Allocated an operation |
| --- | --- | --- |
| `Twig.Broadleaf` | 1.52 s | 289 MB |
| `Twig.Birch` | 1.32 s | 247 MB |
| `Twig.Conifer` | 1.70 s | 371 MB |
| `Material.Twig`, today's splatted atlas | 0.85 s | 44 MB |

- The bake includes its 4 × 4 leaf atlas at 1,024² and the raster at 2 × 2 samples a texel; a Leaf Cluster material then encodes it as any other (`Material.TwigCompressed`, 2.1 to 2.2 s, is today's whole material with BC7 and mips).
- **Start-up** [calc]: M3's forest Assets took 5.4 s cold and 1.1 s warm (bars 20 s and 2 s, [m3-results-sample.md](../plans/m3-results-sample.md)). Baking the three species instead of splatting adds 0.5 to 0.9 s each, at most 2.0 s if one worker made all three in turn: about 7.4 s cold, inside the bar and not within 25% of it. This is arithmetic, not a run: the sample switches in N5d, whose run measures it. A warm start reads the encoded material from the Asset Cache and bakes nothing.
- The brief asked for the bake's time as a property test; [testing-and-ci.md](../design/testing-and-ci.md) rules out tests of performance by timing, so the Bench's `Twig.*` entries measure it instead.

## Sources

- Unity, SpeedTree Modeler 10 documentation, "Clusters": https://docs.unity.com/en-us/speedtree-modeler/10/clusters
- NVIDIA, GPU Gems 3, chapter 4, "Next-Generation SpeedTree Rendering": https://developer.nvidia.com/gpugems/gpugems3/part-i-geometry/chapter-4-next-generation-speedtree-rendering
- I. Castaño, "Computing alpha mipmaps", 2010: http://the-witness.net/news/2010/09/computing-alpha-mipmaps/
- Flora of China via World Flora Online, *Betula pendula*: http://www.worldfloraonline.org/taxon/wfo-0000335449
- Flora of North America, *Betula*: http://floranorthamerica.org/Betula
- J. R. Packham et al., "Biological Flora of the British Isles: *Fagus sylvatica*", Journal of Ecology 100, 2012 (via search summary).
- A. Greis and S. Kellomäki 1981 and P. Stenberg 1999 on spruce shoot structure (via search summary).
