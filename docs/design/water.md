# Water

Status: the liquid seam and the terrain's sea level (Worlds slice W1a) and the sea's drawing (W1b) and rivers the grid is too coarse for built; waves, lakes, flowing water and underwater designed, not built (M4's boat may need it first; rivers and lakes come with the Worlds phase, [roadmap.md](roadmap.md)) · Moved from [rendering.md](rendering.md) · Packages: `CaelithasEngine.Universe` (`ISurface.SampleLiquid`, `BuildLiquid`, `LiquidSample`, `LiquidKind`), `CaelithasEngine.Rendering` (drawing), `CaelithasEngine.Procedural` (sea level, `RiverField`, wave sum)

Water comes from the body's `ISurface` liquid layer (sea level and water bodies, [universe.md](universe.md)), so rendering, buoyancy and audio read one source.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| One point or a whole Node | Both queries, and the Node's answer is the point's at every sample, to the bit | Gameplay wants one point; drawing wants 4,489, and rivers find a Node's few segments once ([below](#the-liquid-seam)) |
| Two wave models | Boats feel a deterministic Gerstner-style sum of about 32 components (Gameplay Output). The FFT ocean is Visual Output only | The FFT cannot be exact on every machine; buoyancy must be ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)) |
| Swell | From the Weather Systems' storm list by deep-water dispersion | Distant storms send long waves ahead of themselves |
| Wind for waves | Smoothed wind, fetch and storm age from Weather ([weather.md](weather.md)) | One source for sky, foliage and sea |
| Shoreline | Only the crossing of terrain height and liquid level | No separate coast mesh to disagree with collision |
| Tides | Equilibrium tide from Rails plus a per-coast amplification; off by default | Cheap and deterministic; most games do not want them |
| Liquid Kind | `LiquidKind` carries density, viscosity, refractive index, absorption, back-scatter and freezing point from the start; only `LiquidKind.Water` is built in v1. A game sets its own values | Alien presets later need no new seam |
| Rivers | From the River Network through `RiverField`, with a sloped level profile, not one level | Rivers fall downstream; a flat level floods the banks ([planet-bake.md](planet-bake.md)) |
| Ice | Lake ice is walkable in v1; sea ice is visual | Walking needs collision, sea ice would need drift |

Research: [planet-water-bodies.md](../research/planet-water-bodies.md), [erosion-and-hydrology.md](../research/erosion-and-hydrology.md), [sea-drawing.md](../research/sea-drawing.md).

## The liquid seam

`ISurface.SampleLiquid(direction)` answers a `LiquidSample`: level, `LiquidKind` and flow. `ISurface.BuildLiquid(node, samples)` fills a caller's buffer in a Surface Chunk's layout. Decisions:

- **Bits are equal by definition.** The default Node query asks the point query at each lattice direction, which every Node and face already gives the same bits. A Surface with a river index overrides it and keeps the bits: it considers each sample's nearest river, border included, and breaks ties by id. Levels stay doubles, since as floats the two would agree only after rounding.
- **The level goes on under dry land.** Liquid shows where the level is above the ground, and a consumer finds that crossing only if it knows the level on both sides. So a kind alone doesn't mean wet; `DepthAt(height) > 0` does.
- **No liquid is a level of negative infinity,** and `default`. Comparing, depth and "the higher of ground and liquid" need no special case. Blending levels does: once lakes and rivers end somewhere past their banks, a coarse Node can hold a sample without liquid beside a wet one, and the drawer leaves out a triangle with such a corner.
- **A Surface says nothing and is dry.** Both queries have defaults, so a game's own Surface keeps compiling. One that wraps another has to forward both.
- **`Bounds` holds the ground only; `LiquidBounds(node)` holds the levels.** Over a deep ocean the liquid stands kilometres above the ground's sphere. The default asks nine points of the Node, exact for one sea and for none; a Surface whose levels differ from place to place writes its own.
- **Selection judges a Node by what shows:** the higher of its ground and its liquid, or the ground alone once the eye is under the liquid or the liquid isn't drawn (`DetailView.IgnoresLiquid`).
- **The kind comes with each sample,** so one body may hold two liquids.
- **`LiquidKind.Water`** is pure water at 15 °C, except its back-scatter, a coast's with fine particles, chosen for the look at six times a clear open sea's (pure water looks violet); sources are in its remarks. Sea water is `Water with { Density = 1_025, FreezingPoint = 271.35 }`.

## Drawing the sea

`TerrainDraw.Water.cs`, `TerrainWater` and `engine/shaders/water.slang`. It draws whatever level and kind the seam gives; `TerrainInstance.LiquidVisible` turns it off for a game with water of its own.

- **The terrain's Nodes, drawn again at the level.** Each vertex is the ground's own, morphed as the ground is and lifted by its depth. So ground and liquid cross where the drawn depth is 0 at every moment of a morph, and the depth test finds the shoreline per pixel. Clamping the ground's grid to the level would put the shore on triangle edges, and a separate ocean mesh knows only one level.
- **Depths sit beside the Tile Pool's slots,** a float per sample, and only for a terrain that may be wet: `LiquidBounds` against `Bounds` on the six root Nodes when it is added. A dry one gets no buffer, no pipeline and no draw. How a sample lies to its river follows them, 4 bytes more ([below](#rivers-the-grid-is-too-coarse-for)).
- **A drowned Node** (all its ground under the level) doesn't draw or cast its ground while the eye is a metre or more above the level. From under it, only the ground draws. Its liquid takes every eighth row where the flat facets' sag stays under the level's own error.
- **Opaque, in the depth pre-pass,** with normals, motion and the material `Water`. So GTAO, TAA and Hi-Z treat it as ground, and light under it costs nothing. The sea floor's colour is worked out from the ground's rules at the known depth, not read from the pixel behind, so there is no refraction yet.
- **Colour by depth** is the liquid's absorption and back-scatter over the floor's colour (Maritorena, Morel and Gentili 1994), so it follows the Liquid Kind: Photoreal draws the kind as it is, and Anime takes a sixth of its back-scatter (`AnimeScatter`), an art choice for its deep tones.
- **Ripples** are 16 plane waves in body axes at the speeds gravity gives them. Their steepness is a light breeze's (Cox and Munk) whatever the wind, until the waves of M4. A wave too fine for a pixel becomes roughness, so the horizon neither glitters nor mirrors. Endless straight waves draw a grid up close, so Photoreal bends their crests and adds three octaves of drifting noise, 20 to 5 cm long.
- **The sky's reflection** is looked up along the mean ray of the facets that can be seen, some 14° up at the horizon. A mirror ray would half read the ground's light. The Sky-View Table holds no clouds, so Photoreal adds the clouds pass's change to the sky in three bands of height, seen through the air in front of the clouds ([sky-ambient.md](sky-ambient.md#sky-light)); single clouds don't show in the water. Anime keeps the clouds' share from the sky's harmonics, and takes that sky's brightness and the blue between its clouds.
- **The shore** ends in a film a few centimetres deep over the floor's colour, with a line of foam 0.8 m of beach wide that breathes slowly.
- **Anime** draws three flat tones by depth, a two-step sky tint, hard-edged foam and hard sparkles.
- **The walker** (`GroundCamera`) stands on the higher of ground and liquid until M4 has swimming.

## Rivers the grid is too coarse for

Water shows where a drawn triangle lies under its level. A river much narrower than the distance between samples falls between them, and breaks into ponds and then into nothing. So the terrain's water draws such a river from numbers instead of from its bed, for any Surface that gives them.

- **A `LiquidSample` says how a place lies to the nearest river:** how far from its middle, with a sign for the side (`Across`), how wide the river is (`RiverWidth`), and whether the level is the river's or a sea's (`IsRiver`). Between samples `Across` crosses 0 at the river's middle, so a pixel knows the river's true width whatever the grid's. A Surface without rivers leaves them at 0 and draws as before.
- **It takes over by the distance between samples:** nothing at a quarter of the river's width, all of it at half. Near the eye the bed alone makes the water, down to the pixel. The river's own bed counts as dry as the line takes over, or its ponds would show as beads. A sea or a lake beside it still counts.
- **The water lies on the ground there,** lifted by 2e-4 of the distance to the eye, a tenth of a pixel, and the pre-pass throws away pixels past half the width. The shading needs no test: its depth test is EQUAL.
- **Between two rivers there is none.** Side by side, one sample goes by the river on its left and the next by the one on its right, so `Across` passes 0 between them too, and zigzags of water ran along every pair. But it passes faster there: at a river it can't change by more from sample to sample than they lie apart, so over a triangle by no more than the root of 2 a metre. The pre-pass throws away what is steeper, seen from above. It asks every pixel before any branch, since it compares neighbours.
- **A river thinner than a pixel is drawn a pixel wide,** as pixels would hit and miss it along its way: gaps, which wander as the eye moves. In full from a quarter of a pixel on, thinner down to an eighth, and none below, or every brook would be a line from space, as on a road map. From 90 km up at 1080p that is rivers from some 27 m on. From where a river is a pixel wide it has its true width, so nothing jumps on the way down, and what floats or wades never sees another: a river of 10 m is there from 8.5 km on.
- **It morphs as the ground does.** A Node at the end of its morph has the share, width and lift that the coarser one starts with, so nothing jumps when one takes over from the other.
- **A river ends where it ends.** Past its first or last place the width runs out on to below 0, so no grid carries it on above its spring.
- **Where two rivers join both are whole,** each right into the other's water. A sample holds two: the nearest one, and the nearest of the other kind. A river is of the second kind on its last way into another one and of the first everywhere else (`LiquidSample.IsJoining`), so two that join always differ and no triangle mixes their numbers. It goes over between the last place where it may take in side rivers of its own and its end, and is of both kinds there for as far as triangles reach. Every reach says that by itself: counted by the rivers between one and the sea it hung on ground that may not be known yet. On its last way the narrower one goes straight on, for as many samples as a triangle reaches. With one river a sample the wider one broke beside a narrower one, or that one ended 2.4 samples before it.
- **Stored in 15 bits each,** in steps that grow with the number (`SurfaceChunk.PackRiver`): `Across` within 2%, the width within 9%, up to 4,096 m, as wide as a river may be. The last of the 32 says whether the level is a river's, the one before it whether the Node has a third one.
- **Where two of one kind come near each other,** as side rivers that join one river at about the same place do, the Node has a third number a sample for the narrowest of them (`SurfaceChunk.ThirdLines`). Only where a sample beside that one's line goes by another river: elsewhere both are whole without. Few Nodes have such a place, so only one slot in eight has room for it (`TilePool`), and only such Nodes and those that morph into one are drawn by the pipelines that read it (`HasThirds` in `water.slang`): asked for at every wet Node it cost an AMD integrated GPU up to 0.8 ms a Frame, though it showed nowhere in view. With no room left the Node least lately drawn gives up its own, never one in view; if all are, those built last are drawn with two. Room changes hands only when a Node is built, so nothing flickers; no Frame in flight reads what is overwritten, as the copy waits for the vertex shaders before it, as for the slot itself.
- **Water without a river pays for none** (`HasRivers` in `water.slang`): where neither a Node nor its parent knows one, as on nearly all of a sea, pipelines of their own read no line, and their pre-pass leaves no pixel out, so the depth test comes before it. The picture is the same.
- **Cost:** 17,956 bytes a slot, on wet terrains only: 35 MiB for 2,048 slots, and 4.4 MiB for the third number, at every Graphics Quality.
- **Of two of one kind near each other** the wider one stays whole: a sample within the root of 2 samples of it goes by it and not by the nearest (`RiverField.Both`). The narrower one shows by the third number. So how a place lies to its river depends on the grid it is drawn on, and `SampleLiquid` always tells of the nearest; the level is the same to the bit.
- **Not solved:** of three rivers of one kind within some samples the middle one breaks, as where three small ones join a large river at its mouth or source (3 of 23,000 joints), and where both kinds have two only one gets the third number. Bends tighter than the grid run together into a patch. From space thin rivers still have gaps, and from some 1,000 km up most break into dashes. That is no matter of width nor of the test between two rivers, but of what far samples say of them (W6b). At Low the bank of a near river has a row of dark dots at a low sun, its shadow on a coarse grid.

## Design

- **Ocean and lakes**: an FFT spectrum ocean near the camera or Gerstner sums on weaker GPUs, cascaded and blended to a flat plane with distance (Visual Output). Its spectrum takes wind, fetch and storm age from Weather. Buoyancy and swimming read the Gameplay sum of about 32 Gerstner-style components, which the same wind and swell drive; the two agree in amplitude and period, not in detail ([gameplay.md](gameplay.md)).
- **Look**: Fresnel, planar reflection for small lakes, screen-space reflection plus the sky probe elsewhere, refraction from a copy of the opaque colour and depth, depth-based absorption and foam at the shoreline and on wave crests.
- **Rivers**: `RiverField` gives each point its discharge, width, flow direction and water level on a monotone profile, so `SampleLiquid`, collision and buoyancy agree. Flow maps baked per Surface Chunk scroll normals and foam along the flow (Visual Output). Waterfalls sit at flagged hard-rock steps.
- **Lakes and endorheic basins**: their levels, liquid and ground are built, for a body that asks for them ([lakes.md](lakes.md)). Drawing has nothing of its own for them yet: no ice, no waves by their size.
- **Liquid Kind fields**: the liquid seam returns the kind with the level, so density, viscosity and absorption reach buoyancy, drag and the look.
- **Underwater**: volume fog and caustics below the surface; audio switches to its underwater snapshot.

The depth pre-pass's normals and depth ([depth-prepass.md](depth-prepass.md)) are what screen-space reflection and refraction will read.

## Tests

- The Gameplay wave sum has golden values on Windows and Linux.
- River levels never rise downstream, and a point inside a river reads the river's level at three Detail Levels.
- Shoreline: the liquid crossing equals the height and level crossing (built, W1a, with the equality of Node and point). Drawn, it lies within a pixel of a CPU twin's crossing while Nodes morph, and the water's motion is the twin's (`MotionTests`).
- Rivers too narrow for the grid are drawn without a gap, at a full and at a half grid and in a sharp bend, and nothing between two of them (`TerrainRenderingTests`); a generated river's numbers cross 0 at its middle and end at its spring (`RiverFieldTests`).
- Two goldens, `water-coast` and `water-coast-anime`; a body whose sea lies under all its ground draws no water.

## Open questions

- How far past its banks does a lake's or a river's level go on, so that coarse Nodes still find the crossing (W5e)?
- How many of the 32 components does a small boat need, and does a ship need more?
- Does a swell's arrival time need to match a forecast to the minute, or only its direction and period?
