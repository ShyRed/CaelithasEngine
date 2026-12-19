# Leaf and bark reference: the N0a comparison sheet

Date: 2026-12-17. Spike N0a of the [nature foundation](../plans/nature-foundation-sessions-spikes.md#n0a-spike-the-leaf-and-bark-comparison-sheet). The question: are the close-range leaves blurry because of the content or because of the renderer? N5's Leaf, Twig and Bark Generators take their yardstick from the answer. Tags as in [visual-foundation.md](visual-foundation.md): [V] read this session, [S] secondary or search summary, [M] memory, [calc] our arithmetic, [A] analysis, plus [meas] measured here.

## Reference species

The sample's species are generic types ([`TreeSpecies`](../../src/CaelithasEngine.Procedural/Trees/TreeRecipe.cs)). Each stands in for a Central European species:

| `TreeSpecies` | Reference | Why |
| --- | --- | --- |
| `Broadleaf` | European beech, *Fagus sylvatica* | Elliptic leaves with entire margins, like today's leaf shape; beech stands are [forest-sample.md](forest-sample.md)'s main reference. Pedunculate oak, *Quercus robur*, is the alternative below |
| `Conifer` | Norway spruce, *Picea abies* | "Spruce-like" in its doc comment |
| `Birch` | Silver birch, *Betula pendula* | Its name |

## Method

- **Close stop**, as defined in [nature-foundation-sessions.md](../plans/nature-foundation-sessions.md#visual-checkpoints-with-the-maintainer): 1 m from a Level 0 Leaf Cluster and a trunk.
  - The walker cannot reach an arbitrary pose, so a throwaway Gpu test, not committed, rebuilt the stop. It used each species' Level 0 tree at Seed 0 with the forest's own materials (bark at 1024 with `TextureScale` (1, 4); leaf atlas at 1024, cut out, foliage-lit).
  - Camera and settings: the walker's 65° field of view, Photoreal, and High: MSAA off, so cut-outs take the dithered single-sample path; shadows and GTAO High; parallax 32; Detail bias 0. Lighting: an Earth Atmosphere, a sun 30° up over the viewer's shoulder, EV100 13, SDR.
  - Leaves: the lowest dense outer cluster of the crown, seen from 1 m outside it. Bark: eye height 1.7 m, 1 m from the trunk's surface.
- **Three ways**, on the RTX 5090:
  1. **Walk:** 1920 × 1080, one sample per pixel, as High draws it.
  2. **16 spp:** 7680 × 4320, box-filtered 4 × 4 in linear light down to 1080p. This is the upper bound of what any anti-aliasing could reach at 1080p, since it also samples finer mips.
  3. **16 spp, mip bias +2:** the same, with textures sampled at the mips 1080p would pick. It stands in for what TAA converges to: coverage averaged, texture sharpness unchanged.
  4. Preview's flat map for comparison: `preview material` with each Recipe's template and Seed at 1024.
- **Reference photographs:** CC0 and public-domain photographs from Wikimedia Commons sit beside the sheet, outside the repository ([below](#photographs)).
- **The sheet:** one PNG per species, leaves above bark, with the three renders, Preview's map and a photograph side by side. The renders are 520 px centre crops at 1:1 pixels. A fourth PNG zooms the leaf edges that differ most. All are in `artifacts/approvals/n0a/`, not committed.
- **Statistics:** from floras and atlases, every value with a source. The generated values come from the Generator code ([calc]).

## Result: content, not renderer

[meas] Luma differences between the walk frame and the 16 spp frames (0 to 255):

| Close stop | Walk vs 16 spp: mean | Pixels off by > 16 | Walk vs 16 spp, bias +2: mean | Pixels off by > 16 |
| --- | --- | --- | --- | --- |
| Broadleaf leaves | 2.1 | 1.9% | 3.8 | 6.4% |
| Conifer leaves | 1.4 | 1.6% | 1.6 | 2.3% |
| Birch leaves | 1.9 | 2.0% | 3.3 | 5.0% |
| Bark (three species) | 0.4 to 0.6 | 0.2 to 0.4% | 0.3 to 1.8 | 0.1 to 2.6% |

- **The renderer accounts for little of the gap in a still.** Supersampling 16× changes about 2% of the leaf pixels, all on cut-out edges, where the dither's stair-steps become smooth. The leaf interiors and the bark do not change. With the mip bias, the image is a little softer than the walk frame: it is not sharper.
- **Texel density is not the cause either.** At 1 m, 1080p and 65°, the screen shows [calc] about 850 px/m. The atlas gives 1,024 texels/m on a broadleaf card, 1,280 on a birch card and 930 on a conifer card, so magnification is about 1:1. Cards nearer than 1 m are magnified: the conifer's nearest card, at about 0.5 m, is visibly soft at about two pixels per texel.
- **What reads as blur is the content:**
  - flat leaves with no secondary veins;
  - a cell pattern of uniform contrast;
  - one roughness value, with no gloss, translucency or back-face colour;
  - needle sprays whose needles fall below a texel;
  - bark whose only structure is plates and fine noise.
- **The renderer's share is motion:** the dither shimmers between Frames, which a still does not show. That is TAA's job in N1, and it changes the edges, not the leaf.

So N5 owns the close-range look. N1's TAA removes edge shimmer but will not make today's leaves look real.

## Statistics: reference against generated

Generated values are [calc] from `MaterialTemplates.Twig`, `Needles` and `Bark`, `TextureGraphRunner`'s twig and spray layouts, and each species' `LeafCluster` card side. A unit of the twig layout is half a card.

### Leaves and shoots

| Statistic | Beech, reference | Birch, reference | Broadleaf and Birch, generated |
| --- | --- | --- | --- |
| Blade length | 4 to 10 cm, to 16 on vigorous shoots [V] T&S, JRC; [S] Packham 2012 | 3 to 7.5 cm [V] FoC, T&S | Broadleaf 13 to 22 cm; Birch 11 to 18 cm: **2 to 3× too long** |
| Aspect (length / width) | 1.4 to 2.5, typically about 1.8 [calc] | 1.0 to 1.5, deltoid to rhombic [calc] from FoC, T&S | 1.3, elliptic, widest at a third, the same for both |
| Petiole | 0.3 to 1.5 cm [V] T&S, botany.cz | 2 to 3 cm, a quarter to a third of the blade [V] FoC, T&S | A tenth of the leaf: about 1.5 to 2 cm |
| Margin | Entire to wavy, ciliate, a small tooth at each vein's end [V] T&S, JRC, botany.cz | Doubly serrate [V] FoC, T&S; [A] 8 to 14 primary teeth a side | Entire: **no teeth** |
| Secondary veins | 5 to 9 pairs, straight, parallel, to the margin [V] botany.cz, T&S | 5 to 8 pairs, one to each primary tooth [V] FoC, T&S | **None:** a midrib, then a Worley cell network of 48 cells across the whole atlas, not per leaf |
| Arrangement | Alternate, two-ranked [S] Packham; [M] | Alternate, long and spur shoots [M] | Alternate, 6 to 12 leaves on a 0.33 m stem (Broadleaf) |
| Spacing | [A] 1 to 3 cm on long shoots | [A] 1 to 3 cm | [calc] 3 to 6 cm |
| Distinct species | — | — | **No:** both use `Twig` with the same stamp layout; only the colour noise's Seed and the card side differ |

| Statistic | Spruce, reference | Conifer, generated |
| --- | --- | --- |
| Needle length | 1 to 2.5 cm [V] JRC, FNA, T&S | Up to about 6 cm (band half-width 0.23 units of 0.275 m): **3 to 4× too long** |
| Needle width | 1 to 2 mm [V] T&S | About 5.6 mm (0.6 of a 9.4 mm pitch) |
| Needles per cm of shoot | 13 to 31 [V] Austrian J. For. Sci. 2019; Stenberg et al. 1999 found 13 to 23 | About 2: **ten times too sparse** |
| Arrangement | Spiral; upper needles point forward, lower ones comb-like to the sides [V] T&S | Two flat rows, angled forward |
| Needle angle | [A] 30° to 50° above, 70° to 90° below | Forward along the band (0.8 shear) |
| Texels per needle width at 1,024 | — | [calc] 0.93 texels/mm: a 1.5 mm needle is 1.4 texels, **below what the atlas can draw**. Real needles need a 2,048 atlas, smaller cards, or needle geometry |

### Bark

| Statistic | Beech | Spruce | Birch | Generated, all three |
| --- | --- | --- | --- | --- |
| Texture | Smooth, thin, rarely fissured; "elephant hide" wrinkles with age [V] botany.cz, JRC, T&S | Scaly; breaks into irregular small plates with age [V] T&S, FNA | White, smooth, peeling in thin shreds; old trunks dark, corky and fissured at the base [V] T&S, FoC | Worley plates over warped ridged fibres, **one template**; only the Seed differs |
| Colour | Silver-grey [V] JRC, T&S | Reddish-brown young, grey-brown old; "orange brown" [V] T&S, JRC | White, with dark lenticels; black base | Brown, sRGB 38 to 128 |
| Plate or scale size | None | Roundish scales about 5 to 10 cm across, about 5 mm thick [S] | Base fissures [A] 3 to 8 cm wide, 1 to 3 cm deep | 4 Worley cells a tile, a tile 1 m around × 0.25 m high: plates about 25 cm wide and 6 cm high, **stretched 4:1 across the trunk** |
| Furrows | None | [A] shallow cracks, 2 to 6 mm deep, scale pitch 4 to 8 cm | [A] lenticels: dark horizontal dashes 5 to 30 mm long, 1 to 3 mm tall | Thin cracks between plates |
| Bark thickness | About 6 mm at 30 cm diameter [S] Packham 2012, citing Thomas 2000 | 4.5 to 11.2 mm mean per stem slice [V] Stängle et al. 2016 | — | Height map only |
| Texel density at the stop | — | — | — | [calc] about 1,000 texels/m around the trunk and 4,096 along it |

### Alternative broadleaf: pedunculate oak

- [V] FNA: blade (50–)70 to 150(–200) × (20–)35 to 85 mm, obovate, base cordate; petiole 3 to 6 mm; 5 to 7 rounded lobes a side, sinuses one third to seven eighths of the way to the midrib; (3–)5 to 7 arched secondary veins a side, one to each lobe.
- [V] FNA: bark light grey and scaly when young. [A] Old trunks have ridges about 3 to 6 cm apart, with furrows 1 to 3 cm deep.

## What N5 should name in its Recipes

[A], from the tables:

1. **Per-species Leaf Generators**, with their outputs:
   - contour: aspect, widest point, petiole share;
   - margin: tooth count and depth, single or double;
   - secondary vein pairs, running to the margin;
   - back-face colour, translucency and roughness maps.

   Leaf length in metres, set by the Recipe, with the twig layout spacing leaves by the real internode.
2. **Card side from leaf size:** at real sizes, a 0.5 m card holds a twig of about 10 beech leaves at 1,024 texels/m, about 70 texels per leaf length. That is enough for 5 to 9 vein pairs but not for teeth. Teeth need a 2,048 atlas at Level 0 or a smaller card.
3. **Needles** need 13 to 31 per cm of shoot and 1 to 2.5 cm length. Two texels across a 1 mm needle means 2,000 texels/m: a 2,048 atlas for 0.5 m cards, or needle-shoot meshes at Level 0.
4. **One bark template per species:** smooth grey beech with wrinkles; small spruce scales of 5 to 10 cm; white birch with lenticels and a black, fissured base. Bark texels should be square on the trunk: today's (1, 4) scale squashes plates 4:1.

## Photographs

Kept beside the sheet in `artifacts/approvals/n0a/`, which git ignores, and never committed. Each is CC0 or a public-domain dedication on Wikimedia Commons, as its file page states:

| Subject | Commons file | Author | Licence as stated |
| --- | --- | --- | --- |
| Beech leaf | [Fagus_sylvatica_leaf_-_16_June_2025.jpg](https://commons.wikimedia.org/wiki/File:Fagus_sylvatica_leaf_-_16_June_2025.jpg) | Aethonatic | CC0 |
| Beech bark (burly, rougher than typical) | [Rotbuche_Stamm_Rinde.JPG](https://commons.wikimedia.org/wiki/File:Rotbuche_Stamm_Rinde.JPG) | Angela Huster | CC0 |
| Spruce spring shoots | [Picea_abies_spring_shoots.JPG](https://commons.wikimedia.org/wiki/File:Picea_abies_spring_shoots.JPG) | Sarah777 | Public domain |
| Spruce bark | [Norway_Spruce_bark_detail.jpg](https://commons.wikimedia.org/wiki/File:Norway_Spruce_bark_detail.jpg) | MONGO | Public domain |
| Spruce trunk | [Fichte_Zell,_1.jpg](https://commons.wikimedia.org/wiki/File:Fichte_Zell,_1.jpg) | Rainer Lippert | CC0 |
| Birch leaves | [Betula_pendula_leaves.jpg](https://commons.wikimedia.org/wiki/File:Betula_pendula_leaves.jpg) | Nefronus | CC0 |
| Birch bark | [Birch_trunk_with_bark_in_Norrkila.jpg](https://commons.wikimedia.org/wiki/File:Birch_trunk_with_bark_in_Norrkila.jpg) | W.carter | CC0 |
| Oak twig | [20180703Quercus_robur1.jpg](https://commons.wikimedia.org/wiki/File:20180703Quercus_robur1.jpg) | AnRo0002 | CC0 |
| Oak bark | [Stieleiche_Stamm_mit_Austrieb.jpg](https://commons.wikimedia.org/wiki/File:Stieleiche_Stamm_mit_Austrieb.jpg) | Pedalito | CC0 |

None shows a scale, so the photographs set ratios, counts and look, and the floras set sizes. The spruce shoots are fresh spring growth, paler and softer than mature needles.

## Sources

- T&S: Trees and Shrubs Online, [Fagus sylvatica](https://www.treesandshrubsonline.org/articles/fagus/fagus-sylvatica/), [Picea abies](https://www.treesandshrubsonline.org/articles/picea/picea-abies/), [Betula pendula](https://www.treesandshrubsonline.org/articles/betula/betula-pendula/), [Quercus robur](https://www.treesandshrubsonline.org/articles/quercus/quercus-robur/). Read [V].
- JRC: European Atlas of Forest Tree Species (San-Miguel-Ayanz et al. 2016), [Fagus sylvatica](https://forest.jrc.ec.europa.eu/media/atlas/Fagus_sylvatica.pdf) and [Picea abies](https://forest.jrc.ec.europa.eu/media/atlas/Picea_abies.pdf); [botany.cz](https://botany.cz/en/fagus-sylvatica/) for beech. Read [V].
- FoC: Flora of China's *Betula pendula*, through [World Flora Online](https://www.worldfloraonline.org/taxon/wfo-0000335449). Read [V].
- FNA: Flora of North America through World Flora Online, [Picea abies](https://www.worldfloraonline.org/taxon/wfo-0000482030) and [Quercus robur](https://www.worldfloraonline.org/taxon/wfo-0000292858). Read [V].
- Needles per cm of shoot: [Austrian Journal of Forest Science, 2019](https://www.forestscience.at/artikel/2019/1/abschaetzung-von-neu-zugewachsener-nadelflaeche-der-fichte.html), which also cites Stenberg et al. 1999. Read [V].
- Stängle et al. 2016, spruce bark thickness, *Canadian Journal of Forest Research*, [PDF](https://www.biom.uni-freiburg.de/mitarbeiter/dormann/staengle2016canjforres.pdf). Read [V].
- Packham et al. 2012, Biological Flora of the British Isles: *Fagus sylvatica*, *Journal of Ecology*, [doi:10.1111/j.1365-2745.2012.02017.x](https://besjournals.onlinelibrary.wiley.com/doi/10.1111/j.1365-2745.2012.02017.x). The fetch was refused, so [S].
- Atkinson 1992, Biological Flora: *Betula pendula* and *B. pubescens*, *Journal of Ecology* 80. The fetch was refused, so [S].
