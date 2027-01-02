# Walkable ice

Status: built (#341) · Packages: `CaelithasEngine.Procedural` (`BodyRecipe.Ice`, `LastingIce`; internal `IceField`), `CaelithasEngine.Universe` (`LiquidSample.Ice`, `SurfaceLiquid.Ice`) · Research: [walking-on-ice.md](../research/walking-on-ice.md) · How slippery it is: [ground-friction.md](ground-friction.md)

Ice on a body's sea, lakes and rivers that no summer melts, and that people, horses and carts go on.

```csharp
var world = BodyRecipe.Temperate with { Seed = Seed.From(7), Ice = LastingIce.Natural };     // its polar seas
```

## Ice is ground

| Decision | Why |
| --- | --- |
| **Where lasting ice is thick enough the ground is its top:** height, normal and class, on exact, drawn and coarse ground alike | Colliders, feet, hooves, grass, stones, cameras and the terrain's drawing ask the ground already. None of them needed a line for ice, and no shader changed |
| **It floats:** its top stands 8% of its thickness over the water, 12 cm at least, and less towards a shore. The liquid keeps its level by the edge and by a shore; away from both it counts as up to 40 m lower | The place is dry by the rule that was there: liquid shows where its level is above the ground. With a plane of water some centimetres below it, the ice was speckled from space |
| **Thinner ice isn't there.** Water is open and one goes down into it, by the same code as at any shore. `LastingIce.Thinnest` is 0.3 m, which carries a loaded cart of 3 t by Gold's formula | One clear rule for thin ice. Ice that is seen and doesn't carry would need something that breaks |
| **For a game's own rule** `LiquidSample.Ice` says how thick it is and `LoadOn` what that carries: with `Thinnest` at 0.05 it may let a horse break in where a child walks | What breaks, and what happens then, is a game's taste |
| **By the Climate's year:** what a winter adds, 2.7 cm by the root of its degree-days, less 6 mm [A] for each degree-day of thaw, up to 4 m | From what the Climate already has. A polar sea's ice ends where a summer just melts a winter's |
| **All water alike:** sea, lakes and rivers, so a river that reaches a frozen sea is frozen as well, where its own air is as cold. Under ice it isn't drawn as a river, nor has it banks | One rule, and no open water in front of a closed sea. Flowing water freezes later in truth: a limit |
| **Off unless asked for,** on in the starting point `BodyRecipe.Frozen` | As with lakes: no other body changes its ground, look or keys |
| **Gameplay Output,** in the restricted arithmetic, worked out at each place and not baked | An Authority and its clients stand on the same ice to the bit, and no Bake Region is solved again for it |
| **A class of its own, "water ice",** first in the default table (`SurfaceLiquid.Ice`), with a friction of 0.15. A table without such a row has snow or rock there by its other rows | So a game draws, hears and grips it as it likes. "ice" stays the glacier's |

**Sea and lake apart,** where a game wants it: a row before `water ice` that asks for ice no more than 3 m over the sea takes the sea's. Each then has its own look, and needs its own grip (`GroundFriction.With`), as a class without one holds. The ice's top is 0.33 m high at most, so 3 m leave room. The body's map knows no height over the sea and keeps `water ice`, so wind and weather don't change. The sample's two icy planets do it: old lake ice is blue, young sea ice grey ([photographs](../research/walking-on-ice.md#what-it-looks-like)).

```csharp
var two = SurfaceClasses.Default.Before("water ice", new SurfaceClass("sea ice") { Liquid = SurfaceLiquid.Ice, OverSea = (null, 3) });
```

`water ice` changed the default table, so its stage has a new version: every body's classes are made again, in milliseconds.

**One idea of ice.** `LiquidSample.FrozenShare` says for how much of the year a lake is below freezing, and is no second rule of where one may walk: it is for who draws or freezes a lake in winter. A lake with lasting ice has a share of 1, or close to it.

## Its edge

| Decision | Why |
| --- | --- |
| **Ragged,** by the noise and the degrees that fray the borders of the Surface Classes (`ClassEdges`): bays and tongues from 6 km down to 12 m | By the Climate alone it was one smooth line over hundreds of kilometres |
| **The top goes down into the water as a slope:** from its full height to the water's line in some 2 m, 1.5 m under it after 3, 5 m after 6, down to 12 m, and then to the sea's own floor | The ground and the water's level are blended between a grid's points, so the line between ice and water is smooth. By a step, both would meet at the grid's own squares, in teeth |
| **About as steep on both sides of the line** | With one side steeper it lies at the points of that side, and teeth come back |
| **Who walks off it** wades down the slope and floats, and comes back up the same way | Else nobody who fell off could get back: out of deep water nobody climbs higher than a step |

**By a shore** the ice comes down to the water's line, and how far it still stands over that tells how deep the water is below, up to some decimetres. Where the next point lies farther out, seen from higher up, the land's slope says it. So the line between ice and land is known between the grid's points too, and the class of a point near it is a mix of both (`PlaceClasses`). With one class at each point snow and ice met in steps of 1.2 m. How slippery the ground is goes by both classes of a point, so within one point of a shore it lies between the two.

**A frozen sea has no beach:** `beach` and `dry shore` ask for ground below the sea's level close by, and under ice there is none. What else covers the land goes on down to the ice. On Ice World that is its white, where sand lay.

## Known limits

- **Ice that comes and goes with the seasons** isn't made: ground doesn't change with time. Nobody can stand on a lake that is frozen for a part of the year.
- **No floes, leads or ridges,** and no water shows through. Snow lies on it where a table has a row for it ([patches](ground-patches.md)), as the sample's do. Nothing breaks, creaks or splashes.
- **Brown water by its edge:** the water's shader knows one sea floor for a body, its shore's mud, and draws that under shallow water and not the ice. So the edge has a brown band, and a small bay is brown all over.
- **Salt** isn't counted: the sea freezes as fresh water does.

## Tests

`LastingIceTests`: how much of a frozen, a mild and a hot world's sea is ice; how it ends; a Node by a frozen shore against its own places, for sea and lake, with rivers and without; that no far Node shows a river where it is ice, and still shows the others; a person and a horse on ice and on open water of generated ground.
