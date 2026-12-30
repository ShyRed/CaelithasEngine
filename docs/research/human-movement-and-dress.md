# How people walk, run and wade, what they wore, and free data for them

Date: 2026-12-29. Question: what numbers, free movements and free body data does M4's person ([plan](../plans/m4-person.md)) build on? Before it: [skeletal-animation.md](skeletal-animation.md), [humanoid-rig-standards.md](humanoid-rig-standards.md), [procedural-humans.md](procedural-humans.md).

Tags: [V] read at the source; [S] a search summary or somebody else's list; [C] calculated; [A] judgement. Licence lines are no legal advice.

## Body

Shares of the height, Drillis and Contini, [figure 4.1 in Winter](https://courses.grainger.illinois.edu/me481/sp2021/Anthro-Winter.pdf) [V]. Means of grown people, meant for want of better.

| Above the ground | | Length or width | |
| --- | --- | --- | --- |
| Eyes / chin | 0.936 / 0.870 | Upper arm / forearm / hand | 0.186 / 0.146 / 0.108 |
| Shoulder | 0.818 | Shoulders, joint to joint | 0.259 |
| Hip | 0.530 | Hips, joint to joint | 0.191 |
| Knee / ankle | 0.285 / 0.039 | Foot, length and breadth | 0.152 / 0.055 |

## Movement

| | Value | Source |
| --- | --- | --- |
| Run, 860 runners at 9.9 km/h | A foot down 39% (SD 4), 164 steps a minute, the body rises and falls 7.7 cm | [Malisoux 2023](https://pmc.ncbi.nlm.nih.gov/articles/PMC10588426/) [V] |
| The same at 3.5 m/s, 1.80 m, 75 kg, 30 years, by their equations | Down 34%, stride 2.53 m, 0.24 s on the ground, 0.11 s in the air at each step | [C] |
| Our stride rule there | 2.38 m, 6% less | [C] |
| Walk in water, eight people | 0.88 to 0.62 m/s, stride 1.23 to 0.90 m, down 66 to 61%, the knee 10° more bent at landing | [Cadenas-Sánchez 2015](https://pmc.ncbi.nlm.nih.gov/articles/PMC4723164/) [V]; hip deep by its abstract, chest deep by its methods |
| Arms in a walk | About 32° at the shoulder, 30° at the elbow | Perry and Burnfield 2010 [S] |
| Turning | Over the outer foot for balance, over the inner one when quick | [Hase and Stein 1999](https://journals.physiology.org/doi/full/10.1152/jn.1999.81.6.2914), Taylor 2005 [S] |

**Not found:** seconds to stop from a walk, joint angles knee deep in water.

## Free movements

| Set | Licence | For us |
| --- | --- | --- |
| [Quaternius, Universal Animation Library](https://quaternius.itch.io/universal-animation-library), Standard | CC0 in its own licence file [V] | Yes. 43 clips on 65 bones in others' lists of the file [S]; nothing for stopping, turning, stairs or wading |
| [Mesh2Motion](https://github.com/Mesh2Motion/mesh2motion-app) | CC0 for the whole repository [V] | Not yet. It has turning, sidestepping and walking backwards, but a [review](https://github.com/Bforartists/Bforartists/pull/7245) found proof only for the clips that are Quaternius' [V] |
| Mixamo, CMU | Free in products, not to be passed on | No, the repository is public ([before](humanoid-rig-standards.md)) |

## MakeHuman's data

Read at commit a8bc2d54ff [V]:

- **`base.obj`:** 19,158 vertices. The body has 13,378 quads; hidden helpers are a skirt (684), tights (2,650), eyes, teeth, tongue, lashes, hair and 125 marks for joints.
- **Shapes of grown-ups:** 6 for the base forms and 18 for muscle and weight, 5.2 MB as text. Those for height and proportions, 72 more files, aren't needed when joints do that.
- **Skeleton and weights:** 163 bones, eyes and lids among them.
- **Licence:** the mesh and all 24 shapes begin with "This asset was explicitly released as CC0 in september 2020", and skeleton and weights name CC0 with their owners. The licence text of the repository says so for all its data; the program is AGPL.
- **Sexual content** is in files of its own (genitals, bulge, pregnancy), and in one hidden helper of the mesh (182 quads).

## MakeClothes and its garments

From its [introduction](https://static.makehumancommunity.org/assets/creatingassets/makeclothes/introduction.html) and the [format's description](https://static.makehumancommunity.org/oldsite/documentation/file_formats_and_extensions.html) [V]; its code wasn't opened.

- **A garment** is an OBJ and a `.mhclo` file. Each line of that is a point: three points of the body, a share of each, and an offset. Three more lines name two points of the body for each axis and their distance when the garment was made, which scale the offsets.
- **Hidden parts:** a list of the body's points under it. **Order:** `z_depth`, 50 by default. **Bone weights:** none of its own, they follow the three points. **One material** a garment.
- **Not described:** how the hidden points are written, and what `verts 0` means.

Its packs come as [CC0 or CC BY](https://static.makehumancommunity.org/assets/assetpacks.html), sorted by licence, with author and licence for each piece [V]. Those near ours, all CC0 by the packs' pages; each file has to be read before use:

| Piece | Author | Pack |
| --- | --- | --- |
| Viking tunic, trousers, boots | RehmanPolanski | [suits02](https://static.makehumancommunity.org/assets/assetpacks/suits02.html), 183 MB |
| Monk's robe, with its hood up or down | Donitz | the same |
| Templar's helmet | javherre | [hats02](https://static.makehumancommunity.org/assets/assetpacks/hats02.html), 22 MB |

The Viking tunic would test our fit beside a mesh somebody modelled. The same pack holds suits after characters of films and comics, which a CC0 note doesn't free: never take a pack as a whole.

## Clothes and helms

| | Size | Source |
| --- | --- | --- |
| Hood of the Bocksten Man, 14th century | 69 cm from crown to lower edge, 160 cm round the bottom, 70 cm round the face, tail 90 cm | [Carlson](https://lib.utulsa.edu/speccoll/marccarlson/cloth/bockhood.html) [S] |
| Barbute, about 1470 | 27.9 × 21 × 27.9 cm, 2.6 kg | [Metropolitan Museum, 14.25.580](https://www.metmuseum.org/art/collection/search/27124), CC0 [V] |

## A camera behind somebody

- [Unreal](https://dev.epicgames.com/documentation/en-us/unreal-engine/API/Runtime/Engine/USpringArmComponent) and [Godot](https://docs.godotengine.org/en/stable/tutorials/3d/spring_arm.html) sweep a ball or the picture's own shape from the person to the camera, and stop it where that hits [V].
- [Known faults](https://www.gamedeveloper.com/design/third-person-camera-view-in-games-a-record-of-the-most-common-problems-in-modern-games-solutions-taken-from-new-and-retro-games) [V]: bouncing off walls and people, leaves in the way, a camera beside the person that catches in doorways, sudden moves that make players sick.
