# Ground by Surface Class

Status: built (W7b), volcanic ground and deserts (W7c) · Package: `CaelithasEngine.Rendering` (`GroundByClass`, `ClassGround`, `TerrainMaterial.Classes`; internal `ClassGrounds`, `NodeClasses`, `terrain.slang`'s `HasClasses`) · Which class lies where: [body-surface-classes.md](body-surface-classes.md)

A terrain draws each Surface Class of its Surface as the game says. **The Surface's table says where a class lies, `GroundByClass` what it looks like,** so a game changes either alone.

## What a game sets

`GroundByClass` goes from a class's name to a `ClassGround`, with one for every class it doesn't name:

- **`Layer`:** its textures, as any `TerrainLayer`.
- **`Colour`:** what it looks like from far. Past 800 m it is all that shows, and no texture is read.
- **`IsTinted`:** whether that colour takes the textures' own place near by too, with their fine detail on it. So one material serves many kinds of ground. **`Relief`** says how much of that detail shows: snow has little.
- **`Grows`:** whether grass may stand there: then the colour is its sward's.
- **`IsWooded`, `Weathering`, `Plants`:** whether woods stand on it, how its rock is weathered (streaks, pale patches and cracks, by strength, width and length), and what grows on rock too steep for a wood. They need the Ground Patterns: `GroundPatternGenerator` makes them once, `WithPatterns` hands them over. Without them each class is its plain self.
- **`WithRock`** gives a wall and the loose stone below it from one colour: the stone a quarter brighter and half as weathered, as on photographs. A planet of red rock is one call. **Classes that fade into each other need streaks of one size** (`RockWeathering.Width`, `Longer`): a pixel has the stronger one's, and where that changed the pattern jumped along an outline.

A Surface without classes, or a material without `Classes`, is drawn as before, by the same shader: the four layers by height and slope, snow by height.

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Where the class is | 16 bits beside each point in the Tile Pool, which nothing used: two classes and a share | No memory and no read more |
| What a Node carries | Four classes with their materials' rows and colours, in the same 32 bytes of its record as the four layers | Nothing more to stream. By a count on four bodies hardly any Node near by has more than three |
| Its parent's classes | They are among the four, after its own | A Node far off is drawn by its parent's points. Where one had a class the Node lacked, its ground showed as a square |
| More than four | From 60 m between two points on, each point then takes its own class's colour. So do all Nodes to level 6, a third and more of which have more than four | From orbit a Node may hold fifteen. Near by, what is left over takes the fourth's ground: under 1 % of a Node |
| Weights | By the vertex, 1 for a point's class and 0 for the others, blended by the GPU between points | Numbers of classes can't be blended: between 3 and 9 doesn't lie 6 |
| In a pixel | The two strongest, blended by height, as ever | Nothing new to pay |
| While the textures are read | What only the end needs of the classes waits two numbers to a register, in half precision | That is where a pixel holds the most. Held plainly, an AMD integrated GPU took 249 vector registers, over our limit of 240; now 240, as the fullest shader did before |
| A pipeline of its own | A specialization constant. Made beside the game with those for changing ground, first for the Shading Preset in use (`TerrainDraw.PrepareSteps`); without that, in the first Frame with such ground | Ground without classes keeps its shader. Made in that Frame, pipelines a driver hadn't seen held it up for 9.5 s on a fast GPU and 14.6 s on an integrated one |
| From vertex to pixel | No value more: height, slope and one more carry weights instead | One output more lost an AMD integrated GPU the device ([gpu-workarounds.md](gpu-workarounds.md)) |
| While ground changes | A terrain keeps numbers of its own for classes, by their names | A step may go to a Surface with another table, as when a body is replaced, and Nodes of both lie side by side until all are built. By the tables' numbers one would show the other's ground |
| Woods, weather, bushes | One tiling texture of our own, 512² over 96 m: growth, brightness, cracks and crowns, a channel each. Three reads for each plane, two on Low | Worked out in the pixel it took some 25 noises. A texture's mips don't shimmer either |
| Streaks down a wall | The same texture, with most of its height taken out of a point before it is read, so it is many times longer down than wide | Fixed to the body, so it stands still for every eye, and one texture serves any length |
| Streaks on Low | One read of the plane that faces the ground most, without anisotropic filtering. Where a second plane has nearly as much of the ground they give way to plain rock | One filtered read for each plane cost an AMD integrated GPU 0.7 to 0.8 ms at 1280 x 720; this form is 0.3 to 0.5 ms faster than rock without streaks was, probably as the shader is shorter for all such ground. Changing planes at once would draw a seam where a wall turns |
| Where plants stand | By the place on the body alone; the points drawn say only how much. A wall's bushes go by its height, most at its foot, and by its cracks | By the points alone, High and Low were green in different places, and each patch had one closed outline, like camouflage |
| Where growth is thin | Each crown is lowest in the middle of the growth, so whole bushes are left of a patch | A soft edge looks like mist, a hard one cut out |
| Woods and bushes near by | None from some 100 m on: moss on a wall, dark ground in a wood | They would look painted. Trees and bushes that stand there are Scatter's |
| Far patches | Their hues only where grass grows; other ground gets lighter and darker by them | They are a meadow's: on ice they were pink and green |

**Considered and not built:** a map of classes around the camera, as grass has: slow to fill in flight, with an edge of its own. Weights painted into textures: made for land painted by hand.

## Materials for bare ground

`GroundMaterials` (`CaelithasEngine.Procedural`) makes a layer's maps on a worker from a Recipe. A game sets its own numbers or takes the ready ones:

- **`LavaGround`:** lava that flowed and set in lobes of several sizes, one lying over the next: how wide the widest are, how far apart the ropes on their skin, its colour, how rusty and how grown over with lichen it is.
- **`RubbleGround`:** loose stones on each other: from which width to which, how worn, how full of holes, two colours and their share, lichen. `BrokenLava`, `Cinder` and `RiverGravel` are three settings of it.
  With **fine ground** between them (`FineShare`) the stones lie one beside the other instead of in a heap: `StonyPlain` for hot deserts and `ColdPlain`, grey-brown and sharp-edged, for cold ones.
- **`CrustGround`:** a skin of salt or mud that dried and cracked: how far apart cracks lie, how wide and how many are open, how ragged, smaller ones within larger ones, lumps, raised edges, what shows beneath. `Salt`, `SaltPlates`, `Mud` and the smooth, shinier `WaterIce` are four settings of it.
- **`SandGround`:** sand in ripples: how wide, how high, how much steeper on one side, how far they wander, how level in between, how dark in the troughs. `Dune` is wind's, `Beach` what waves leave.

| Topic | Decision | Why |
| --- | --- | --- |
| Stones on a plain | Laid one by one, the largest first, each where there is room, some leaning on others (`TextureGraphBuilder.Pack`) | Scattered by chance they covered each other and looked like fallen leaves |
| Ripples | A narrow band of waves summed, all as high as each other (`TextureGraphBuilder.Ripples`) | Crests run on for metres and end one at a time, as real ones. Two trains of stripes, one giving way to the other, broke off in rows |
| Where two hexagons meet | Stones: the higher one shows. Ripples: both, mixed | [Textures without a visible repeat](texture-repeat.md#decisions) |
| Plain and sand | The plain's dust has the sand's hue. Four parts of plain and one of sand have the colour satellites see | At their border stones get fewer, as the higher ground shows, and the colour doesn't jump |
| Variation by distance | Up to some 40 m by the maps, from there by the class's `Weathering` | The maps' detail fades there, as it repeats |
| Cinder's flank | Weathered in soft bands down the slope, without cracks | On a photograph its brightness varies by 13 to 23 %, a lava field's by 63 % ([numbers](../research/volcanic-ground.md)) |
| Its own colours | Not `IsTinted`: black grains lie beside red ones. `Colour` is `MaterialTextures.MeanColour` | A tint has one hue |
| A volcano's rock and gravel | Dark, by [rows of their own](body-surface-classes.md#one-table-the-first-row-that-fits) in the default table | Beside ash the rock of other mountains looked wrong, on any game's volcano. On a photograph a wall of broken lava is half as bright as cinder, much of it shade between blocks, which the colour stands in for |
| A crust's cracks | By the true distance to a cell's border (`WorleyKind.Border`), not by the difference to the second nearest point | That one is wide where points lie far apart, and filled whole plates |
| Cracks that are no borders | Laid one by one as lines that wander, branch and run out, and cross each other or end at the first they meet (`TextureGraphBuilder.Fractures`, `CrustGround.Fine` and `Large`) | The borders of cells are always a closed net. On [photographs](../research/walking-on-ice.md#what-it-looks-like) a lake's ice has a fine, uneven one with single long cracks that branch, and dried mud has cracks that end at each other |
| No patch on a crust's tile that an eye could find again | Nothing lies bare by default (`BeneathShare` 0) and all patches wider than a tile are the class's `Weathering` | On a dead flat floor one sees hundreds of repeats at once |
| Young lava beside old | Darker: at noon old lava is about 1.1 times as bright | The maintainer (2026-12-30). A photograph has young lava about as bright as cinder; here it is darker than that, as old lava and cinder are nearly alike |
| What is as wide as a tile | Taken out of young lava, most of it on Low | One deep hollow, seen again and again, drew rows. Low has no hexagons to hide them |
| Low | Two maps in place of four: colour with the gaps' darkness in it, and normals. One roughness for all, no parallax | Each read counts on an integrated GPU. A map that isn't there costs the shader next to nothing, so it needs no second path |
| Until they are made | The classes wear the home's rock and mud in their own dark colours | Nobody waits longer than 15 s for them |

They are built from the Texture Graph alone, whose new parts any material can use: `Waves` (stripes, straight or bent by another tile), `SplatShape.Stone` and `Lobe` (it rises to a steep front and runs out behind), `SplatOutput.Number` (a number for each stamp) and `Along` (how far along its stamp a place lies, for folds that follow it).

## Not done

- **Sand looks woven where the ground faces between two texture planes,** as ripples of both show there, each its own way: some 8 % of a body's surface. The shader has no register left to choose more sharply. An idea, not tried: a `ClassGround` names a second, calm ground for such places, and where a Node gets its materials (`NodeClasses`) its points go over from one to the other by the way they face, as between two classes. A Node with four classes already has no place for it. Not a row of the class table: what the ground is must not hang on how it is drawn.
- **Grass by class** (W7d) and **materials of each Biome** (W7c) beyond lava, cinder and deserts. **Dunes** as shapes are landforms.
- **A class changes at once when ground gets finer** while a player watches, as only the ground after the step has classes.
- **Until its textures are there** a terrain shows the stand-in colours by height, not its classes'.
