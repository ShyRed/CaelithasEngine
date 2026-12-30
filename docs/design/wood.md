# Cut wood

Status: pieces of wood and piles built, in the sample as a campfire's logs, a torch's stick and a stack of firewood; the ember bed is not · Package: `CaelithasEngine.Procedural` (`Wood/`) · Code: `WoodRecipe`, `WoodGenerator`, `WoodMaterials`, `WoodPile`, `WrapRecipe`, `WrapGenerator`; the sample's `SampleWood`

Dead wood somebody cut or that broke off: logs, firewood, posts, sticks, a felled trunk. Living trees are [flora-generators.md](flora-generators.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| One piece, one Recipe | Length, thickness, taper, crook, into how many wedges its trunk was split, how each end was made, how much is charred and from where | A log, a fence post and a torch's stick differ only in numbers |
| Not cut from a tree | A mesher of its own: rings, an arc of bark, split faces, two ends | A Tree Skeleton is meshed whole, and a stick needs no tree. The [shape tools](shapes.md) mesh soft bodies; split wood is flat faces and sharp edges, in a few dozen triangles where it is far |
| Detail Levels | Laid out anew by rule at 3,200, 1,200, 380 and 140 triangles at most, never simplified. They change over by how thick a piece shows, as its round ends show the corners first; a coarse level keeps a ring where the black ends | Every level is closed, and a burnt end doesn't come and go with the distance |
| Four materials | Bark, split wood, sawn wood, charcoal. The bark is a Tree Species' own; `WoodMaterials` has the other three | Any species' wood without a new Recipe value. A wrap's cloth is a fifth, `WoodMaterials.Cloth` |
| Burnt | `Burnt` and `BurntFrom` change only the look. Char is a Submesh of its own, and the wood before it goes through brown to black in the vertex colour | A game can let wood burn down in a few steps, each a new mesh from a worker; nothing pays for it while drawn. No rule of ours sets it ([effects.md](effects.md)) |
| Colliders | One convex hull and the mass, 600 kg/m³, from the Recipe alone (`WoodGenerator.PhysicsOf`) | Exact on every machine, and there without the mesh |
| Wound cloth | `WrapGenerator`: a strip around something long, each turn over the last, from neat to a rag, burnt from one end | A torch's head is no cylinder of char but a lump of cloth; a tool's grip or a bandaged pole is the same with other numbers |
| Piles | `WoodPile` gives places for a star, a tent and a stack, from a length and a thickness alone | It piles anything long, not only wood |

## The look

From the Reference Set `scenes/campfire-wood` in the reference library:

- A chainsaw leaves an end rough and torn; year rings hardly show.
- Split faces are straight fibres, pale where fresh and grey where they lay out.
- Before the black lie some 4 cm of brown, ragged along the grain.
- Char is black (some 1% of the light comes back), cracked into blocks of about 2 cm, with grey ash on their rims in places.

A piece thinner than 10 cm has finer bark, grain and cracks, at a tile of four times its thickness.

## Under a fire

A star lets a fire's light pass over it. Worked out for a light 0.25 m up between walls at 0.75 and 1.35 m: a star of five or six logs darkens none of the walls, two crossed layers none, a tent of six 92%, as our light is a point and its shadows are hard. A tent's light belongs above `WoodPile.TentHeight`.

What lies in a fire is a few centimetres from that point, but a real flame shines from all its height. So `EffectRecipes.Campfire` lets its light grow no stronger than at 0.6 of the fire's width; before, char beside it showed golden.

## On a torch

Flames cling to a torch's head and meet over it. So its parts are born on a ring about the head and lean in, and the first of them is always on the eye's side ([effects.md](effects.md)).

## Cost

None that shows, on an AMD integrated GPU (RDNA 2) at Low, 1280x720, one start each of main and with the wood (2026-12-30): campfire with six logs from 3 m 14.49 and 14.51 ms a Frame, in the tower 16.67 and 16.68, torch in the hand 14.51 and 14.46; by day 15.56 without and with the stack 2 m ahead.

## Arrival

One rung: a piece takes about as long as a rock. No Stand-in: the sample shows a pile piece by piece as it is made. The Gameplay stage is the hull and the mass. Settled: every piece is on the GPU with its maps.

## Tests

`WoodGeneratorTests`: mass and hull pinned, levels pure; any piece, from a match to a trunk, is closed at every level, as large as asked and inside its hull but for bumps and splinters; more `Burnt` is more char from the fire on, and the shape stays; pieces of a pile lie beside one another. `MaterialGeneratorTests` holds the three materials like every other.

## Limits

- No knots, no loose bark, no moss.
- The trunk's bark is one tile, so a birch's bands or a beech's smooth skin come only from the bark's own Recipe.
- The sample's star is very even, and until there are coals and ash its middle is bare lit ground.
- At Low, which has no ambient occlusion, a stack shows no dark gaps between its logs.
- The sample's torch is placed from the eye, so a camera behind the player sees it before the figure, not in its hand.
- `WoodPile` settles nothing: pieces of unlike thickness touch only roughly.
