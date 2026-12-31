# Cut wood

Status: pieces of wood, piles and boards built, in the sample as a campfire's logs, a torch's stick, a stack of firewood and a bench, and the bed of coals and ash under a fire · Package: `CaelithasEngine.Procedural` (`Wood/`) · Code: `WoodRecipe`, `WoodGenerator`, `WoodMaterials`, `WoodPile`, `WrapRecipe`, `WrapGenerator`, `BoardRecipe`, `BoardGenerator`, `EmberBedRecipe`, `EmberBedGenerator`, `EmberBedMaterials`; the sample's `SampleWood`, `HomeBench`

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

## Boards

What was sawn square: a bench's seat, a beam, a post, a door's boards. `BoardGenerator` makes one from its length, width, thickness, wear, sag and two tints. A game builds a bench, a table or a fence from several.

| Topic | Decision | Why |
| --- | --- | --- |
| Not a `WoodRecipe` | A Generator of its own, from three Sheets that share their edges ([shapes.md](shapes.md)): the four faces, and an end each | A log is round, from rings of corners; a board is flat faces between rounded edges |
| Worn | One number rounds the edges and says how deep they are chipped. Chips only take wood away | Rounded edges tell age more than anything else in the photographs: 2 mm on a new board, over a centimetre on an old seat |
| Size | Never longer or wider than asked. Up and down it also bows, by less than 1% of its length | A game can lay boards side by side by their numbers |
| Two materials | `Grain` with the grain along it, `End` for the sawn ends | `WoodMaterials.Weathered` is grey wood of many years; any wood along v will do |
| Collider | One box and its mass, 600 kg/m³, from the Recipe alone (`BoardGenerator.PhysicsOf`). It is flat, as high as the board lies on average | A seat sags by a few centimetres, which a player's feet don't tell |

Grey wood follows the Reference Set `structures/bench`: old planks whose fronts are 1.11 : 1 : 1.01 in linear red, green and blue, with fine fibres and a few thin cracks, 4 to 5% of the face. Cracks as long as the board made it look like a zebra: real ones are short and stand in groups. The ends of old logs are as grey as their sides, not brown like fresh cuts.

`HomeBench` is the sample's: a plank on two debarked logs, which have settled 2.5 cm into the ground. It lies as the ground does along it, and level across.

## Under a fire

A star lets a fire's light pass over it. Worked out for a light 0.25 m up between walls at 0.75 and 1.35 m: a star of five or six logs darkens none of the walls, two crossed layers none, a tent of six 92%, as our light is a point and its shadows are hard. A tent's light belongs above `WoodPile.TentHeight`.

What lies in a fire is a few centimetres from that point, but a real flame shines from all its height. So `EffectRecipes.Campfire` lets its light grow no stronger than at 0.6 of the fire's width; before, char beside it showed golden.

## The bed

What lies under a fire, or is left of one: `EmberBedGenerator`.

- **Coals are short pieces of burnt wood,** drawn by the wood's own mesher into one mesh with the ash. A few large ones among many small, most of them blunt.
- **Four materials by place:** ash, black coals, coals under a coat of ash, and what glows, which is what lies deep between the coals. As in photographs, the tops that the air cools don't glow.
- **How hot it is is no part of the Recipe.** One number from 0 to 1 (`EmberBedMaterials.GlowOf`) sets the glowing material's `Emissive`, at any time: fresh, dying down, cold. No rule of ours turns it.
- **By a black body:** a fresh bed at 930 °C has 140 cd/m² at its brightest, one at 780 °C a seventeenth. Held for the night, that differs little on the screen.
- **It hardly lights the ground.** Coals shine up out of their gaps, so `EffectRecipes.Embers` has a light that shines upwards alone (`EffectLight.Cone`). As a lamp above the bed it made the ash brighter than the coals. Its strength follows from the bed's glow and area, held to a twelfth: a wall 0.75 m off has a four-hundredth of the coals' brightness in nature, but at night the coals are held some ten stops down and the wall isn't, so in full it outshone them.
- **Beside a flame the glow hardly shows:** ash 25 cm from a campfire's light has some 270 cd/m², twice what the coals have.
- The outer half is burnt ground, about 1.6 stops darker than the ash (photographs: 0.9 to 1.7), and the rim takes the ground's brown.
- It stops nobody and has no collider. It lies level: a game turns it with the slope.

## On a torch

Flames cling to a torch's head and meet over it. So its parts are born on a ring about the head and lean in, and the first of them is always on the eye's side ([effects.md](effects.md)).

## Cost

None that shows, on an AMD integrated GPU (RDNA 2) at Low, 1280x720, one start each of main and with the wood (2026-12-30): campfire with six logs from 3 m 14.49 and 14.51 ms a Frame, in the tower 16.67 and 16.68, torch in the hand 14.51 and 14.46; by day 15.56 without and with the stack 2 m ahead.

## Arrival

One rung: a piece takes about as long as a rock. No Stand-in: the sample shows a pile piece by piece as it is made. The Gameplay stage is the hull and the mass. Settled: every piece is on the GPU with its maps.

## Tests

`WoodGeneratorTests`: mass and hull pinned, levels pure; any piece, from a match to a trunk, is closed at every level, as large as asked and inside its hull but for bumps and splinters; more `Burnt` is more char from the fire on, and the shape stays; pieces of a pile lie beside one another; any bed stays within its width, has ash and grey coals by its `Ash`, and glows only among coals. `MaterialGeneratorTests` holds the materials like every other.

`BoardGeneratorTests`: a seat, a beam and a slat are closed at every level, no larger than asked, with the mass and the box of those numbers; what no board can be is refused. `HomeTowerTests`: the sample's bench touches no stone, and its plank rests on both logs.

## Limits

- The ash is smooth: no loose flakes, no crumbs of coal but in its texture. Close up the edges of the glow are jagged, as they follow the coals' triangles.
- Two beds of unlike heat need a mesh and a material each.
- No knots, no loose bark, no moss.
- A board is straight but for its sag: no twist, no holes, no joints.
- A log's sawn end shows its corners from less than a metre.
- The trunk's bark is one tile, so a birch's bands or a beech's smooth skin come only from the bark's own Recipe.
- The sample's star is very even, and the fire's glow is seen only once its flame is gone.
- At Low, which has no ambient occlusion, a stack shows no dark gaps between its logs.
- The sample's torch is placed from the eye, so a camera behind the player sees it before the figure, not in its hand.
- `WoodPile` settles nothing: pieces of unlike thickness touch only roughly.
