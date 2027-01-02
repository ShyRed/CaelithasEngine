# Bodies made to order

Status: principle **decided** by the maintainer (2026-12-23); the design is proposed (the Worlds phase builds it, [plan](../plans/worlds.md)). Built: `BodyRecipe` with Seed and radius, asked for through `BodyBakes` (W2b), with the share of ocean and `Tectonics` (W3a), and with orbit, mass, air, temperature, starting points and `Check` (W4a), and rain (W4b); the list of bodies with relief and places, and their drawing (W2i) · Packages: `CaelithasEngine.Procedural` (`BodyRecipe`, the list of bodies), `CaelithasEngine.Rendering` (draws them), `CaelithasEngine.UI` (the optional Screen)

How a game says what world it wants. How that world is then made during play is in [planet-runtime.md](planet-runtime.md), and what the stages do in [planet-bake.md](planet-bake.md).

## The principle

**The engine enables developers and forces nothing on them.**

- **A Seed alone is enough.** Everything else is derived and gives a sensible world.
- **Every parameter can be set.** A set value is a **Pin**, and it wins over what physics would derive ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)). A body that is one hot dry desert, all ocean or frozen from pole to pole is an ordinary Recipe.
- **Every part is optional.** A game may leave out a stage, bring its own, or use a Surface of its own and no Bake at all. The UI below is never opened unless the game opens it.

## What a check may say

The outcomes are those Star Systems already use (`CheckOutcome`). None of them refuses a Recipe.

| Outcome | Meaning | Example | The body |
| --- | --- | --- | --- |
| `Held` | Physics agrees | Ocean share 0.7 at 15 °C | As asked |
| `BrokenByPin` | Physically unusual, and asked for | A hot desert far outside the Habitable Zone; rain on a body without a sea | **As asked.** The report names the Pin |
| `Unmet` | The generator truly can't do it | A radius the grids can't hold, or any value outside its range; a liquid without a `LiquidKind`; half an ocean on a perfectly smooth ball | The nearest it can do. `BodyReport.Made` is the Recipe that was made |

So "unusual" is never `Unmet`, and nothing is changed silently. Only a value with no nearest one throws: NaN, or a mass, day or year that isn't above 0. A slice may find another impossible case; it then joins this list by name. A game decides which outcomes it treats as errors.

## Parameters

Ranges are proposals [A]; each slice settles its own. Everything not set is derived from the Seed, the star's light and the body's mass. In code, units are SI and temperatures kelvin; the Screen shows °C.

| Parameter | Range | Set to the end of its range | Slice |
| --- | --- | --- | --- |
| Seed; radius | 20 to 1,000,000 km (built): below, heights kept under half the radius would leave little of Earth's; above, noise can't resolve a few metres | – | W2b |
| Orbit: star's light, eccentricity, tilt, midsummer, day, year | Any (built, `BodyOrbit`); Earth's unless given | No light; no seasons | W4a |
| Mass | Any above 0 (built); a rocky body's of that radius unless set | – | W4a |
| Relief | 0 to 3 times the heights the body has otherwise (built) | A smooth ball, all land or all sea; giant mountains | W2i |
| Ocean share | 0 to 100% of the area (built); from light, air and Seed unless set, 70% without an orbit | No sea at all; no land at all | W3a |
| Tectonics: style | Plates, or none (built) | Heights from noise | W3a |
| Number of plates; how unlike in size | 1 to 64, 18 to 30 from the Seed unless set; 0 to 1 (built) | One plate, no belts; equal plates | W3a |
| Strength of belts and trenches | 0 to 3 times Earth's (built) | No mountains | W3a |
| Drift; scatter | 0 to 1 each, from the Seed unless set (built) | One continent; islands all over | W3a |
| Width of shelves; raggedness of coasts | 0 to 4 times Earth's; 0 to 2 times (built) | No shelf; smooth coasts | W3a |
| Mean temperature | −120 to 120 °C (built), of the ground, its heights counted | Cold or hot on average | W4a |
| Contrast between places; swing of the seasons | 0 to 3 times the derived (built) | 0: the same everywhere, or all year | W4a |
| Air pressure | 0 to 10 bar (built); from mass, light and Seed unless set, 1 without an orbit | Airless | W4a |
| Rainfall | Mean rain over sea and land in metres a year, 0 to 5 (`Rainfall`), and 0 to 3 times it or the derived (`RainFactor`) (built) | 0: no rain and no rivers. Without a sea only the first form brings rain, without air none | W4b |
| Smallest river | 1 m to 100 km wide (`SmallestRiver`), 10 m unless set (built) | Wider than any: no river, only valleys | W5d |
| Uneven banks; arms; grain | `Rivers`: 0 to 3 times Earth's each; 0.05 to 200 mm (built, [rules](river-banks.md)) | 0: canals | W5d |
| Smallest dry valley | By how wide its river was, 1 m to 100 km (`SmallestValley`); half of the smallest river unless set (built) | As wide as the smallest river: no dry valleys, and far ground is made faster | W5e |
| Lakes | How full they are (`Lakes`, built, [rules](lakes.md)): times what open water loses, 0 to 100, every hollow full unless asked; `Lakes.Natural` for the Climate's | 0: every hollow full; 100: hardly any water | W5g |
| Ice on water that one walks on | `Ice` (built, [rules](walkable-ice.md)): 0 to 10 times what frost adds, none unless asked; `LastingIce.Natural` for the Climate's | 0: open water, however cold; melt at 0: ice wherever it ever freezes | #341 |
| Valleys | How far water has shaped the small hills, 0 to 1 (`Valleys`) (built); by how much runs off the land unless set | 0: hills of noise, and no river has a bed | W5e |
| Volcano chains; old ranges; heights of volcanoes; single ones by hand | 0 to 10 times Earth's each, 0 unless asked; 0 to 3 times; up to 64 pins (built, [rules](body-landforms.md)) | No volcano; no worn range | W3b |
| Young ranges: walls and sharp crests | 0 to 2, 0 unless asked, 1 like the Alps (built, [rules](body-ranges.md#young-ranges)) | Mountains of soft hills | W5h |
| Archipelagos; their islands' land, height, spacing, clumping, unevenness | 0 to 10 times Earth's, 0 unless asked; each in its own range; pins (built, [rules](body-landforms.md#archipelagos)) | No small islands; flat rocks or single mountains among them | W3b |
| Craters: Resurfacing Age; how many, how worn, how large; single ones by hand | 0 to 4,200 million years, 0 unless asked; 0 to 3 times each (built) | No crater; the Moon's highlands | W3c |
| Surface Class table | Up to 63 rows (`SurfaceClasses`, built, [rules](body-surface-classes.md)); Earth's Biomes, ice, lava and regolith unless set | One row: one kind of ground everywhere; none: no classes | W7a |

Surface gravity (M4) and Storminess (M4, WL) join when something reads them.

A pinned mean is solved for, not hoped for: the Climate gives the air the greenhouse it takes, and the finished ground has the mean asked. Sea level is set by counting cells until the share is right. Erosion moves no cell over it, so it holds on the finished coarse map; on the ground it holds within one percentage point [A], since fine ground moves the coast a little. At 0% and 100% there is no tolerance: the level lies outside the `Bounds` of every tier, so no fine hill becomes an island.

**Relief** multiplies the Bake's heights, and the finer ground follows, as its noise takes its strength from the slopes. On a small body it is capped, as heights stay below half the radius. It isn't derived from gravity: the Moon's heights are about as large as Earth's, so real numbers would have to come first.

**Known limit: land that is all river.** On level land (relief 0) nothing brings the water together, and in some 15 m of rain a year there is enough of it everywhere. Nearly every coarse cell then counts as a large river. Laying them out takes about 5 s once a body, and 170 MB instead of 45. So the 256 MiB of a client hold one of them and about two ordinary bodies, the 1.5 GiB of a server eight or nine; beyond that others rest sooner, and what is in use stays.

**Frozen** means that the warmest month is below the liquid's freezing point everywhere. A low mean alone doesn't promise that, so the starting point `Frozen` sets contrast and swing as well, and the report's `Warmest` tells whether a game's own values leave a warm belt, on ground of the mean height: deep valleys, and the sea of a body that is nearly all land, are warmer.

**Starting points** are ordinary Recipes a game can change: `Temperate`, `Desert`, `Ocean`, `Frozen`, and `Rocky` for an airless one (built). They hold Pins only, so they work with any Seed.

## In code

Built (W2i): `game.Bodies`, from `UseBodies()`. The two calls on stages are still a sketch.

```csharp
// A Seed is enough. The place gives light, days and seasons.
var place = BodyPlace.Of(system, 1, frames, systemFrame);
var world = game.Bodies.Add(new BodyRecipe { Seed = Seed.From(42) }, place);

// Made to order: what is set wins.
var recipe = BodyRecipe.Desert with { Seed = Seed.From(7), MeanTemperature = 328, Relief = 1.5 };
foreach (var check in recipe.Check().Checks)
    log.BodyCheck(check.Kind, check.Outcome, check.BrokenBy);
var dune = game.Bodies.Add(recipe, place);

if (dune.Ground is { } ground) { /* ask for Nodes, stand on them */ }
dune = game.Bodies.Replace(dune, dune.Recipe with { Rainfall = 1 });   // the dry one stays until this can be seen
game.Bodies.Remove(dune);                                              // before that, only calls the change off

// Without rivers, and with the game's own plates: not built yet.
var custom = BodyRecipe.Temperate with
{
    Stages = BodyStages.Default.Without(BodyStage.Rivers).With(BodyStage.Plates, new MyPlates()),
};
```

- **The handle lives in `Procedural`,** as a `Body` in a `BodyList`. `StarSystem` is immutable and Universe can't see Recipes, and a Dedicated Server needs bodies as well, so it can't be `Rendering`'s.
- **`Add` returns at once.** Generation starts in the background, and the handle tells how far it is. Finished work comes in once a Frame, or once a Tick where there is no client, and prepares the ground of one body at most each time. `Rendering` [draws the list](#how-they-are-drawn).
- **The place counts.** Light, tilt and spin come from `BodyPlace`, unless the Recipe sets an `Orbit`. They are part of what is made and of its key, so one Recipe in two places gives two bodies. `BodyPlace.Of` takes them from a generated Star System.
- **The list owns a body's two frames,** the inertial one and the one that turns with the ground, and moves them along the orbit (`MoveTo`). It belongs to one thread, and so do the frames given to it: on a client the main thread's own, never those an Authority in the same process moves its Zones in.
- **Each body has its own ground,** also where two are alike. Their stages and solves run once for both.
- **A body never changes.** `Replace` makes the new Recipe in its place: the old body stays until the new one has its first shape, or for good if it fails before that. The new one takes over the frames, so moons stay; Zones have to leave first, as the ground under them changes.
- **`Remove`** cancels what is being made and frees the memory; the cache keeps what is finished. While a Zone or a moon lies in one of the body's frames it fails and says which. Where players go is the game's choice.
- **Rails** of other bodies don't react to an added one, and the generated Star System stays as it is.
- **In a Session** only the Authority adds and removes. Sending that to clients is M5's; the Recipe and the orbit are all that has to be sent.

### What a change makes anew

A stage's key holds the values it reads and the key of the stage before, not who set them. So a Pin with the value the body has anyway changes no key, and a change remakes only the stages from the first that reads it:

| Changed | First stage made anew |
| --- | --- |
| Seed, plates, drift | Plates |
| Relief, ocean share, belts, coasts | Height |
| Mean temperature, contrast, seasons, pressure, mass, place | Climate |
| Rain | Erosion, which wears ground by its rain |
| Surface Class table | Surface Classes, the last one |

- **The sea is the exception, where it isn't pinned.** Air and light decide whether there is one. A body that loses its air loses its sea, and then every height is new. Without a place it has 70%; with one the Seed picks. Whoever wants the same land pins the ocean share.
- **A home that must not change pins what it has.** Giving a body a place derives its air and sea anew. So the sample pins the ocean share, the pressure and the mean when W2f gives its home one.

### Own stages

- A stage that is left out has a stated stand-in for the stages after it: no Climate means even rain and one temperature, no plates means today's noise, no drainage means no rivers or lakes.
- A replacement is a Generator with the same output. Its id, Version and Recipe become part of the cache key, and two Recipes are equal when those are, not when they hold the same object.
- It is Gameplay Output, so it keeps the rules of [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md), and server and clients need the same one. The engine can't prove that; its tests offer the same checks to a game's stage.

## How they are drawn

Built (W2i), in `CaelithasEngine.Rendering`: `UseBodyDrawing()` adds `game.BodyDrawing`, which draws the list by itself. It is a call of its own, so a game that shows bodies its own way pays nothing.

- **One body at a time:** the one that looks largest from the first View's camera. A terrain that can change takes some 295 MB on the GPU, 331 with a sea, so two don't fit an integrated one. Another body has to look a quarter larger to take over, so the way between two switches once. A body appears within 100 radii and goes beyond 125; dots in the sky are M9's.
- **It gets ready ahead:** the pipelines for ground that changes are made on a thread of their own, from the first body with a place on, also while `BodyDrawing.IsOn` is false. A driver that hasn't seen the shaders takes seconds over them. The pipelines every terrain needs are made at once then, so a game that has drawn no terrain yet adds its first body behind a loading Screen. `IsReady` tells when a body can be drawn; a game waits for it before it cuts to one.
- **It appears with its first shape,** goes to its coarse map as soon as that is laid out, and to exact ground where the first View is and is going. All three by the same fade ([terrain-change.md](terrain-change.md)). A body from the Asset Cache starts with its map at once.
- **A replacement grows out of the old body** where both have the same radius and the same sea level, or none. Otherwise the terrain is made anew, and for some Frames there is none.
- **The game says how it looks:** `BodyDrawing.Look` gives a body's ground textures, terrain options and air. Unless set: stand-in colours, and Earth's air on the body's radius, or an [empty Atmosphere](atmosphere-and-sky.md#a-body-without-air) under 0.02 bar.
- **It asks for exact ground itself** below 1,000 km. A game that asks for its players' ground turns that off (`AsksForGround`), as a body takes one list of wishes a Frame.
- **It runs at the start of the rendered Frame,** after the game's own systems. So a body removed in a Frame is gone in that Frame.

## In the game: `BodyScreen`

A Screen in `CaelithasEngine.UI` in which a player or a developer picks a body, changes it and goes there, while the game runs on. Any game may offer it, none has to. It has a page of its own: [body-screen.md](body-screen.md).

## Standing on a body without land

Whoever has a body floats in open water ([characters.md](characters.md)). The walking camera without one stands on whatever is higher, the ground or the liquid's level, everywhere and not only at the coast:

- **All ocean:** landing puts the player on the sea's surface at the shallowest place, with the eye above the water. Without a body they walk on it, which is a stand-in, not a feature.
- **Frozen:** its ice is ground, and slippery ([walkable-ice.md](walkable-ice.md)).

The search for a landing place says what it found: land, ice or open sea. A game may refuse to land on open sea.

## Tests

- Every starting point, and every corner and pair of corners of the table, over many Seeds in the [Seed corpus](planet-runtime.md#every-seed-works): what was asked is what the finished body measures.
- A physically odd Recipe gives `BrokenByPin` and the asked values; only the named cases give `Unmet`.
- Adding, replacing and removing during play leaks no memory and leaves other bodies' hashes alone.
