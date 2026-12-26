# Bodies made to order

Status: principle **decided** by the maintainer (2026-12-23); the design is proposed (the Worlds phase builds it, [plan](../plans/worlds.md)). Built: `BodyRecipe` with Seed and radius, asked for through `BodyBakes` (W2b), with the share of ocean and `Tectonics` (W3a), and with orbit, mass, air, temperature, starting points and `Check` (W4a), and rain (W4b) · Packages: `CaelithasEngine.Procedural` (`BodyRecipe`, the list of bodies), `CaelithasEngine.Rendering` (draws them), `CaelithasEngine.UI` (the optional Screen)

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
| `Unmet` | The generator truly can't do it | A radius the grids can't hold; a liquid without a `LiquidKind`; half an ocean on a perfectly smooth ball | The nearest it can do. The report names what was asked and what was made |

So "unusual" is never `Unmet`, and nothing is changed silently. A slice may find another impossible case; it then joins this list by name. A game decides which outcomes it treats as errors.

## Parameters

Ranges are proposals [A]; each slice settles its own. Everything not set is derived from the Seed, the star's light and the body's mass. In code, units are SI and temperatures kelvin, as everywhere; the Screen shows °C.

| Parameter | Range | Set to the end of its range | Slice |
| --- | --- | --- | --- |
| Seed; radius | 20 to 1,000,000 km (built): below, heights kept under half the radius would leave little of Earth's; above, noise can't resolve a few metres. Until W2i makes it `Unmet`, a value outside any built range throws | – | W2b |
| Orbit: star's light, eccentricity, tilt, midsummer, day, year | Any (built, `BodyOrbit`); Earth's unless given | No light; no seasons | W4a |
| Mass | Any above 0 (built); a rocky body's of that radius unless set | – | W4a |
| Relief | 0 to 3 times the derived height | A smooth ball, all land or all sea; giant mountains | W2i |
| Ocean share | 0 to 100% of the area (built); from light, air and Seed unless set, 70% without an orbit | No sea at all; no land at all | W3a |
| Tectonics: style | Plates, or none (built) | Heights from noise | W3a |
| Number of plates; how unlike in size | 1 to 64, 18 to 30 from the Seed unless set; 0 to 1 (built) | One plate, no belts; equal plates | W3a |
| Strength of belts and trenches | 0 to 3 times Earth's (built) | No mountains | W3a |
| Drift; scatter | 0 to 1 each, from the Seed unless set (built) | One continent; islands all over | W3a |
| Width of shelves; raggedness of coasts | 0 to 4 times Earth's; 0 to 2 times (built) | No shelf; smooth coasts | W3a |
| Mean temperature | −120 to 120 °C (built), of the ground, its heights counted | Cold or hot on average | W4a |
| Contrast between places; swing of the seasons | 0 to 3 times the derived (built) | 0: the same everywhere, or all year | W4a |
| Air pressure | 0 to 10 bar (built); from mass, light and Seed unless set, 1 without an orbit | Airless | W4a |
| Rainfall | Mean rain over sea and land in metres a year, 0 to 5 (`Rainfall`), and 0 to 3 times it or the derived (`RainFactor`) (built) | 0: no rain, rivers or lakes. Rain on a body without a sea needs the first form; without air there is none | W4b |
| Smallest river | 10 m and up | – | W5d |
| Surface Class table | C# rows | One row: one kind of ground everywhere | W7a |

Surface gravity (M4), Storminess (M4, WL) and Resurfacing Age (with craters) join when something reads them.

A pinned mean is solved for, not hoped for: the Climate gives the air the greenhouse it takes, and the finished ground has the mean asked. Sea level is set by counting cells until the share is right. Erosion moves no cell over it, so it holds on the finished coarse map; on the ground it holds within one percentage point [A], since fine ground moves the coast a little. At 0% and 100% there is no tolerance: the level lies outside the `Bounds` of every tier, so no fine hill becomes an island.

**Frozen** means that the warmest month is below the liquid's freezing point everywhere. A low mean alone doesn't promise that, so the starting point `Frozen` sets contrast and swing as well, and the report's `Warmest` tells whether a game's own values leave a warm belt, on ground of the mean height: deep valleys, and the sea of a body that is nearly all land, are warmer.

**Starting points** are ordinary Recipes a game can change: `Temperate`, `Desert`, `Ocean`, `Frozen` (built), and `Rocky` for an airless one. They hold Pins only, so they work with any Seed. They replace the name `BodyPresets` of earlier designs, since a preset is a Shading Preset here.

## In code

A sketch; W2i settles the names.

```csharp
// A Seed is enough.
var body = game.Bodies.Add(new BodyRecipe { Seed = Seed.From(42) }, orbit);

// Made to order: what is set wins.
var recipe = BodyRecipe.Desert with { Seed = Seed.From(7), MeanTemperature = 328, OceanShare = 0, Rainfall = 0 };
foreach (var check in recipe.Check().Checks)
    log.BodyCheck(check.Kind, check.Outcome, check.BrokenBy);
var dune = game.Bodies.Add(recipe, orbit);

// Without rivers, and with the game's own plates.
var custom = BodyRecipe.Temperate with
{
    Stages = BodyStages.Default.Without(BodyStage.Rivers).With(BodyStage.Plates, new MyPlates()),
};

game.Bodies.Remove(dune);
```

- **A home that must not change pins what it has.** Giving a body an orbit derives its air and sea anew. So the sample pins the ocean share, the pressure and the mean when W2f gives its home one.
- **The orbit counts.** Light, tilt and spin come from the body's Rails, so the same Recipe on two orbits gives two bodies. `Add` works them out first; they are part of what is generated and of its key.
- **`Add` returns at once** with the body's handle. Generation starts in the background, and the handle tells how far it is ([Readiness](progressive-content.md)). Works on a Dedicated Server as well; on a client `Rendering` draws every body in the list, Atmosphere included.
- **A body never changes.** To change a parameter, add the new Recipe in its place with `Replace`: the old body stays until the new one has its first shape. A stage's key holds the parameters it reads and the key of the stage before it, not the whole Recipe, so a wetter body keeps its plates from the cache.
- **`Remove`** cancels the Bake and frees the memory; the cache keeps what is finished. While a Zone or a moon hangs on the body it fails and says which. Where players go is the game's choice. `Replace` keeps the body's frame, so moons stay; Zones have to leave first, as the ground under them changes.
- **Rails** of other bodies don't react to an added one, and the generated Star System stays as it is.
- **In a Session** only the Authority adds and removes. Sending that to clients is M5's; the Recipe and the orbit are all that has to be sent.

### Own stages

- A stage that is left out has a stated stand-in for the stages after it: no Climate means even rain and one temperature, no plates means today's noise, no drainage means no rivers or lakes.
- A replacement is a Generator with the same output. Its id, Version and Recipe become part of the cache key, and two Recipes are equal when those are, not when they hold the same object.
- It is Gameplay Output, so it keeps the rules of [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md), and server and clients need the same one. The engine can't prove that; its tests offer the same checks to a game's stage.

## In the game: `BodyScreen`

A Screen in `CaelithasEngine.UI`, beside `CreditsScreen` and `HdrCalibrationScreen`: `game.Ui.Show(new BodyScreen(game.Bodies, orbit))`, where the game says on which orbit new bodies appear. It is engine code so that any game can offer it, to its developer or to its players, and it uses only the public calls above.

- **It does:** choose a starting point, change parameters and the Seed, take a random one, show the checks in words, create, replace or remove the body, all while the game runs behind it. A game may give it fewer parameters to show.
- **It doesn't:** edit other Recipes, compare before and after, draw maps, paint masks, pin Landforms, save JSON or copy C#. That is the Editor's Recipe editor ([editor-and-tools.md](editor-and-tools.md), M8), which may open this Screen's parameters as one of its pages.
- **Never required:** a game that doesn't open it has nothing of it, and trimming removes it.

## Standing on a body without land

Until M4 nothing floats and water is opaque. So the walking camera stands on whatever is higher, the ground or the liquid's level, everywhere and not only at the coast:

- **All ocean:** landing puts the player on the sea's surface at the shallowest place, with the eye above the water, and they walk on it. That is a stand-in, not a feature: M4 replaces it by swimming and boats.
- **Frozen:** the same rule puts them on the ice. Its friction and collision come in M4.

The search for a landing place says what it found: land, ice or open sea. A game may refuse to land on open sea.

## Tests

- Every starting point, and every corner and pair of corners of the table, over many Seeds in the [Seed corpus](planet-runtime.md#every-seed-works): what was asked is what the finished body measures.
- A physically odd Recipe gives `BrokenByPin` and the asked values; only the named cases give `Unmet`.
- Adding, replacing and removing during play leaks no memory and leaves other bodies' hashes alone.
