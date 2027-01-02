# Slippery ground

Status: built (#341) · Packages: `CaelithasEngine.Physics` (`GroundFriction`, `Character`, `LongBody`), `CaelithasEngine.Animation` (`CreatureMotion.Slides`) · Research: [walking-on-ice.md](../research/walking-on-ice.md)

How much hold the ground gives who walks or rides on it, by its [Surface Class](body-surface-classes.md).

```csharp
var options = new GroundColliderOptions { Friction = GroundFriction.Default.With("salt flat", 0.5) };
var barefoot = scene.AddCharacter(spawn, new CharacterSettings { Grip = 0.6f });
var studded = scene.AddLongBody(meadow, north, new LongBodySettings { Grip = 4 });
```

## Decisions

`GroundFriction` is a table in Physics: a number for the name of a Surface Class, as the weather has one for how rough each is to the wind. It is a coefficient: the share of a body's weight that the ground takes up along itself.

| Decision | Why |
| --- | --- |
| **A class that isn't named holds whatever is asked of it** | Ground as it was before stays so to the bit, the home's too, which has no classes |
| **Beside the Recipe, not in the class's row** | Tuning it makes no planet anew. In a Session everybody needs the same table |
| **It limits push, brake and bend, never the top speed** | As real ground does, and as games do that are still playable. A stop's length is the speed's square over twice friction times pull, the same each time |
| **Gravity counts:** less pull, less hold, and a slope steeper than the friction lets go | The same ground, ice too, is right on a moon and on a hillside without a rule of its own |
| **`Grip` on whoever walks,** infinite for who never slips. `GroundFriction.Firm` turns it off for all | Spikes, studs, bare feet, and a game for small children |
| **Only on the ground itself:** not on a rock or a bridge that lies on it | Those are other bodies |
| **Worked out with each Surface Chunk,** at its 65 × 65 points, and read between them | A step then reads four numbers. Asking the class itself would cost more than all of the step |
| **Where two classes mix the slippery one counts for more:** the mean is of one over the friction. Half mud and half firm ground has twice the mud's number | Ground that holds whatever is asked has no number to take a mean with, and the edge of mud is muddy |

## What it begins with

| Class | Friction | What one feels |
| --- | --- | --- |
| `mud flat`, a dry lake's floor | 0.35, assumed | Level ground: a run ends after 1.8 m and not 0.5. A horse brakes by 2.5 m/s² anyway, so it stops as ever; its bends at a trot would need less than 2.9, which the mud still gives |
| `water ice`, a [frozen](walkable-ice.md) sea or lake | 0.15, between boots on wet and on dry ice | A run ends after 4.2 m. A horse at 4.5 m/s needs 6.9 m instead of 4.05, and 14 m for the radius of a bend instead of 7 |
| Every kind of `scree` | 0.9, assumed | Steep ground: a run downhill ends after 2.2 m at 30 degrees, 4.3 at 36 and 11.8 at 40, and not after 0.5; 20 m up at a walk take 14.6 to 15.8 s instead of 14.3. It closes no way: it lies at up to 40 degrees, and 0.9 holds up to 42. With 0.7, the slope at which loose stones come to rest, nobody got up what is steeper than 35, and whoever stepped onto it slid to its foot |

Snow and glaciers are trodden snow here and hold, [patches of snow on ice](ground-patches.md) too. A planet's own classes, such as Giant Mountains' `mountain scree`, hold until a game names them.

## A slide looks like one

- **`IsSlipping`** on both bodies says that the ground holds them less than they ask.
- **`CreatureMotion.Slides`** takes a gait's feet along without a step. Whoever no longer wants to go on has speed 0 and slides: they put their feet together and glide. By their speed alone they would walk on to where they stop.
- **Who slides fast, or down a slope,** braces themself: [slides-and-swimming.md](slides-and-swimming.md).

## Who doesn't feel it yet

- **Herds and others that go by `Steering`** ([herds.md](herds.md#steering)): they have no body in a Physics Scene. They go on mud as on grass.
- **Loose bodies** don't exist in the scene. `GroundColliders.FrictionAt` is what they will ask, and what a game's own sledge can ask today.
- **A Long Body slides only the way it faces:** its bends get wider, but it never drifts sideways, nor down a slope it stands across.

## Tests

`GroundFrictionTests`: stops, bends and slopes by class, grip and pull, over a slab and with friction off. `GaitDriverTests` has a body that glides after it stopped.
