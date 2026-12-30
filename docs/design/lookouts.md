# Lookouts

Status: built; the sample [lands by it](sample-worlds.md#where-the-player-lands) · Package: `CaelithasEngine.Procedural` (`Lookouts`) · Extends [exact-ground.md](exact-ground.md)

A **Lookout** is a place on a generated body with something to see, and the way to look: where a traveller lands, a new game starts, a camera stands or a village lies. `LookoutSearch` finds some on any baked body. It needs no GPU, and nothing runs for a game that doesn't ask.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Where it looks | First over the coarse map, then on exact ground | The map covers a body at once, but the player stands on exact ground. Of the 40 best places by the maps of four planets 16 lay under the sea there, and 27 were worth less than half |
| Near a place | The best of some places within 5 km on exact ground, not only that one | Shores lie up to some km off there |
| Its end | A fixed number of cells and of tries, never a clock | A slow machine has to find the same place |
| What is far off | Ground of the map, never the drawn ground | Drawn ground changes while it is made |
| What is good | Weights in `LookoutWishes`, or the game's own points | No kind of planet has a rule of its own |
| What a name promises | A wish kept with the body as data: `LookoutWishes.HighMountains`, `Volcano`, `ManyIslands`, `LargeRiver`, `CraterRim`, `Coast`, or a game's own | A planet called Fire Islands has to show a volcano, and a game's own planets promise other things |
| When a body hasn't got it | The best there is, and `Lookout.IsAsWished` says no | Else a game or a test takes the best of the bad for good |
| Moments | One light for each moment that counts; the worst decides | Universe Time runs 20 times as fast as play in the sample, so good light can be gone after a minute |

## What is seen

From a person's height, in 48 directions and up to 90 km; a quarter of the way round is one picture (`LookoutSight`):

- **What stands high:** land beyond 4 km, by its angle over the horizon and over what is closer. A single peak in the middle counts nearly as much as a range. A **steep volcano** is told apart by the map's layer `steep`.
- **The tallest thing at any side of the picture** (`Tallest`), from 1.5 km on: a wall beside a valley. It counts in full there, where the first goes by all of the picture and what is far.
- **What lies far,** and **water in view:** the sea and rivers, by the angle they fill; lakes join once they have water (W5g). **A large river's** share is told apart, on exact ground only: the map has none.
- **Islands:** pieces of land that don't hang together with the ground one stands on, each at least 0.3° over its shore. Directions lie 7.5° apart, and pieces side by side at much the same distance count as one, so small islands close to each other do. A full look for islands takes steps of 100 m to 3 km and of 3% of the distance from there to 25 km, as channels between islands are 100 to 300 m wide.
- **What lies deep below:** land beyond 4 km, by its angle under the horizon; 8° is very deep. From a large crater's rim it is 9 to 13°, from a high hill on a moon without craters 5 to 6°, so `CraterRim` asks for 7°. What falls away closer is only a slope. It asks for no crater, so the edge of a canyon counts as well.
- **What hides it:** ground within 4 km. **What shuts it in:** ground that stands high even where it is lowest all round, as in a crater.
- **Light:** from the side is best, from ahead worst. A crater's rim asks for low light, 12 to 40° high, as shadows show its shape. Below or above the heights the wishes name there is none.

**The default weights** are fitted to the order in which the maintainer put eight views of two planets (2026-12-28): what stands high counts most, by far, then water, then distance. Eight more views, which showed no real mountains and no islands, set the lower bars.

**Points order places, `Least` judges them.** The two are apart because the best place of a poor body still gets the most points there.

## What a game sets

- **Which kinds of place** (`LookoutKinds`): feet of mountains, coasts, volcanoes, along large rivers, in Archipelagos, rims of craters wider than 1.2% of the radius, the deepest first, anywhere. A body that has none of them is looked over anywhere.
- **How steep the ground may be to stand on,** 20° unless set, over 20 m and over 100 m on exact ground. A place that is steeper is only given where nothing else is.
- **What it must show at least** (`Least`, `LeastPoints`).
- **The weights,** or a function of the sight in their place.
- **How many places and tries.** Each try takes the Bake Regions around a place, which is most of a search's time. A search that asks for the best of all its tries (`Enough` infinite) has six places' ground made side by side and judges them one after another, so it finds the same: eight tries take 4.8 to 5.0 s on Giant Mountains, where four one after another took 2.1 to 2.4 s before it had walls. That is a first visit, with nothing in the Asset Cache, on a Ryzen 7 9800X3D without other work; with other jobs beside it, 3.6 to 6.6 s. It begins once the planet's map is there, so mostly while the player still reads the menu. The map knows nothing of walls, so a wish for them needs that.
- **Which Surface Classes it may lie on** (`Grounds`), judged on exact ground.
- **The lights,** or none: a village doesn't care.

## Limits

- A place under water is only given on a body without any land.
- If no land has the light asked for at every moment, a place where it comes nearest to that is given, by day before by night.
- **A place by the map alone is given only as the last way out,** where exact ground can't be made or every likely place turned out wet or steep: `IsExact` is false, and it may be under water. The search goes past its last try for a place that somebody can stand on, a few dozen at most.
- Where the body's ground can't be laid out at all, there is a `Failure` instead of a place.
- Its Bake Regions come after all ground that somebody stands on or comes to.
- **Craters count up to 8 km away,** where exact ground ends: the coarse map has none. The floor of a very wide one counts as the map's ground.
- Trees, weather and buildings don't count.
