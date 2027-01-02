# Textures without a visible repeat

Status: hex tiling and patches on bare ground built (W5h) · Package: `CaelithasEngine.Rendering` (`TerrainMaterial.HexTiled`, `RenderingSettings.HexTiling`, `TerrainFarField.PatchesFrom`, `VariesBareGround`, `tiling.slang`) · Extends [terrain-materials.md](terrain-materials.md) and [materials.md](materials.md) · Research: [nature-ground-tiling.md](../research/nature-ground-tiling.md)

A ground texture of 4 m comes back 250 times in a kilometre. Under grass nobody sees it; on bare ground it draws rays towards the horizon and a grid on slopes. This page says what the engine does about it, and what fits which surface.

## What repeats, and what is done

| What comes back | Where it shows | Done |
| --- | --- | --- |
| The texture itself, every 4 m | From the feet to where a pixel is longer than a repeat | **Hex tiling:** each hexagon of a lattice reads the texture from another place |
| The same, farther off | Past some 40 m on level ground | Colour fades to its mean by a pixel's length along the view ([why](terrain-materials.md#the-fine-details-fade)); on bare ground the normals do too |
| The broad tint, the texture read 7 times larger, every 28 m | 20 to 1,000 m | Through hexagons as well, 8 times larger there; or patches of noise in its place |
| The Ground Patterns, by whose brightness ground is weathered, every 100 m to 2 km | From some km up on wide even ground, such as salt: rows, and from orbit a grid of dots that ends in a straight line where Nodes are too large for it | It fades out as a pixel gets longer than 3 to 15 m |

- **Hexagons are moved, never turned or mirrored.** So a normal map's lit side stays where it is, and nothing has to be turned back.
- **Medium, High and Ultra read through hexagons, Low doesn't** (`QualityLevel`). Low lets the far field's patches begin at 14 to 40 m instead of 128 and take the tint's place there, 70 to 90 m wide instead of 220: broad variation without a repeat, for less detail in the middle distance. In a desert a few faint rays stay there, from normals that haven't faded yet.
- **A ground asks for it** (`TerrainMaterial.HexTiled`), and ground that doesn't pays nothing, as the shader has a pipeline of its own for it. The home doesn't ask: its grass hides the repeat.

**A tile larger than 4 m** was weighed for long cracks in ice, which break off after some 2 m, where two hexagons meet ([photographs](../research/walking-on-ice.md#what-it-looks-like)), and left. For one ground with all its maps, counted from their bytes:

| Tile | High | Low |
| --- | --- | --- |
| 4 m | 5.3 MiB at 1,024² | 0.7 MiB at 512² |
| 16 m, half as sharp | 21.3 MiB at 2,048² | 2.7 MiB at 1,024² |
| 16 m, as sharp as now | some 85 MiB at 4,096² [calc] | 11 MiB at 2,048² [calc] |

It also takes some four times as long to make, and the ground comes in after the player. The gain is cracks that go on some metres farther.

## Even copies

Without hexagons it is mostly the colour's broad places that draw the grid: seen from so far that a 4 m repeat is 11 pixels wide, the sample's rock varied by 11.3 % in its colour, most of it in three regular lines, and by 2.8 % in the light on its normals [calc, on the files].

So Cook makes an even copy of a texture that asks for one ([asset-cook.md](asset-cook.md#texture-and-ogg-import-slice-9)), and a game loads it where its ground has no hexagons: what is broader than a width comes to the mean, and what is finer stays. Nothing more is read while drawing. The sample does so at Low for its three photographs.

- **The width is each texture's own:** the widest at which its line is about as weak as High's. Wider keeps more of the texture near by, and more of its grid. That keeps more than a narrow width at less than full strength does: grassland at 0.15 keeps 12.4 % of its 16.9 % of variation near by with a line of 5.0 %, and at 0.06 and seven tenths 11.4 % with one of 5.7 % [calc].
- **In the sample** 0.15 for grass, 0.12 for mud, and 0.06 for rock, whose walls are seen whole. In a low sun the relief of grass and rock draws rows of its own, so these have even copies too, at 0.1 and 0.06; that of mud doesn't.
- **Not for ground with hexagons:** it takes contrast near by, which there hides nothing. So High keeps the full textures.

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Method | Hex tiling on the textures as they are, weights to the fourth power, contrast given back about the mean | No table to cook or stream; fits any generated material ([research](../research/nature-ground-tiling.md#2-the-hex-tiling-we-designed-and-did-not-build)) |
| Reads | A hexagon under 5% isn't read | 1.6 reads of each texture on average, not 3 [calc] |
| Lattice | Hexagons half a repeat apart, rows 7/16 instead of the true 0.433 | Comes out even after 448 repeats, so the coordinates can leave out whole periods near the eye, in float. The broad tint's comes out even after 56 of its own, an eighth of that; at 7 times larger it would have jumped every 448 repeats |
| Contrast | Colour and normals only | Height, roughness and occlusion have no known mean, and weigh the layers |
| Where two meet | Mixed, or the higher one shows: the material says which (`Material.HexJoin`), mixed unless it does | Mixed, single stones show through each other like ghosts. By height they stay whole, but ripples break off along the hexagon's edge, where a mix makes them fork |
| By height | Each hexagon's weight times 1 to 4 by its height, and only what comes within a fifth of the best shows | By a sum, one of hardly any weight could show and would come in with a step. No texture read more: the heights are read there already, and what doesn't show isn't read |
| Parallax | Follows the hexagon that shows most, and fades where two are even | One ray, as before |

## Large surfaces

What the methods fit, for ground now and for cliffs and buildings later. Nothing but ground uses any of it yet.

| Surface | What hides its repeat |
| --- | --- |
| **Without order:** rock, soil, sand, moss, gravel, plaster, rust, concrete | Hex tiling |
| **With order:** bricks, planks, roof tiles, paving, panels | **Not hex tiling:** it cuts through every brick. Variation on a larger scale: a tint for each brick or plank by its number, dirt, damp and wear by place (below sills, at the foot), decals |
| Many alike, such as a street of houses | A material Recipe of its own for each: another Seed, another age, another colour |
| Anything seen from far | The colour's mean and noise in the body's or the building's own axes, as the far field does |

**Meshes** can take `tiling.slang` as it is: it needs coordinates in repeats and their derivatives. Missing are a flag in the material's record, a pipeline or a specialisation constant for it in `mesh.slang`, as a branch costs every mesh, and coordinates that don't grow: more than some 8,000 repeats from their origin a float is coarser than a texel of a 1,024 map. Rocks have no texture coordinates and are shaded by vertex colours; Cliff Chunks would need triplanar ones first.

## What it costs

| RTX 5090, VSync off | Without | Hexagons | More | Windows with, without |
| --- | --- | --- | --- | --- |
| High, 1440p | 0.96 ms | 1.12 ms | 0.16 ms | 4, 2 |
| Ultra, 1440p | 1.27 ms | 1.58 ms | 0.31 ms | 5, 4 |
| High, 4K | 1.60 ms | 1.92 ms | 0.32 ms | 4, 1 |
| Ultra, 4K | 1.86 ms | 2.33 ms | 0.46 ms | 4, 4 |

The GPU time of the whole Frame on a steep bare hillside, hexagons on and off in turns within one launch, medians of windows of 3 s. **Only windows whose memory clock stayed at 7,001 MHz count,** half of the card's full 14,001: it had no pair there, as its driver was set to 60 fps and it idled in between. The limit was 0.3 ms at 1440p; the maintainer took 0.31 at Ultra as it is (2026-12-28).

Low has no hexagons. On an AMD integrated GPU (RDNA 2) its ground takes 2 ms less than before.

## Not done

- Turning hexagons, which would hide features that all point one way. It needs normals turned back.
- Biplanar mapping and materials by weight maps ([terrain-materials.md](terrain-materials.md#not-yet)).
