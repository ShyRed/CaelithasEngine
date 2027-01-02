# Characters and the ground they walk on

Status: built (M4, B3), in the sample too ([sample-player.md](sample-player.md)) · Packages: `CaelithasEngine.Physics`

A game puts somebody on an Orbital Body, or in a hall, who stands, steps, jumps, slides, wades and floats. Split out of [physics.md](physics.md), which decides on Jolt, Zones and gravity. Numbers of people walking and where they come from: [character-on-a-planet.md](../research/character-on-a-planet.md).

```csharp
using var scene = new PhysicsScene(spawn, Gravity.OnSurface(radius: 6_371_000, acceleration: 9.81));
scene.AddGround(body.Ground, game.Generation);                       // or none, in a hall
scene.AddStatic(rock.Physics, rockPosition, rockRotation);           // what its Generator returned
var gate = scene.AddMoving(leaf, hinge);                             // goes where the game says
var player = scene.AddCharacter(spawn, new CharacterSettings { RunSpeed = 4 });

player.Input = new CharacterInput { Move = ahead, Run = isRunning, Jump = wasPressed };
gate.MoveTo(hinge, turn);
scene.Advance(elapsed);                                              // each Frame; an Authority calls Step()
```

## What is a game's own

No Feature makes a scene, and `UseGameDefaults()` has none, so a game without bodies pays nothing. Rules stay out of it:

| Wish | How |
| --- | --- |
| A fall hurts | `Character.LandingSpeed` says how hard it was; nothing else happens |
| Slower uphill, in bushes or with a load | A shorter `CharacterInput.Move`; `GroundNormal` gives the slope |
| Bushes stop some and not others | A layer of the game's own (`Layers.Custom`), and `CollidesWith` |
| No swimming, or walking on the bottom | `FloatDepth` |
| Rivers don't carry | `Drift = 0` |
| Spikes, or nobody ever slips | `Grip`, or `GroundFriction.Firm` for the ground ([ground-friction.md](ground-friction.md)) |
| A gate waits for who is in its way, or hurts them | The game stops it, or asks where they are; `MovingBody` only pushes |

## How it works, and why

- **`PhysicsScene`** has one owner thread and steps at 60 Hz: `Advance(elapsed)` each Frame on a client, with `ViewPosition` between the last two steps, or `Step()` on an Authority. It recentres itself after 1 km, or follows its Zone by `Shift`. Jolt's own step isn't called, as nothing dynamic exists yet, so its job system isn't either.
- **`GroundColliders`** keeps a mesh for each Surface Chunk within 64 m of a Character and lets go of it at 96 m, or when the last Character leaves. Workers of the Generation pool make samples and mesh in the Ground band; the owner adds the body. Requests rank by distance over the reach, 0 to 1, the scale of the terrain's own in that band. It never asks for exact ground: whoever goes somewhere does (`GroundAhead`). A chunk that can't be made or doesn't fit counts as failed, is logged once and not tried again.
- **Ground that isn't there holds a Character** where it is (`Footing.Waiting`), with its speed. Who was put there by a coarser look at the ground, and then is below it with nothing under them, is put onto it: they would fall for ever. Nobody walks into it either: they stop at its edge, and still fall and leap there. A floor sampled from the Surface was the other way: it would let people into trunks that aren't there yet.
- **`AddStatic`** takes the `PhysicsDescription` a Generator returned. The same description at the same scale is one Jolt shape.
- **`AddMoving`** takes the same and gives a `MovingBody`, for whatever goes where the game says: a creature's trunk, a gate, a cart. Nothing pushes it back. `MoveTo` says where it is to be at the end of the Frame, and each step puts it where it is at the step's own time. So its speed is even at any Frame rate, and a Character is pushed along at its pace and not overrun. By the Frame alone it would jump between 0.8 and 1.3 of it at 144 Frames a second. Jolt hears of 98% of the speed, so whoever is pushed stays a millimetre or two inside the body: where the two only just touch, rounding left out a push about once a second. More than a metre a step is a jump, and pushes nobody. Such bodies have a search tree of their own in Jolt, so a walker that moves leaves the forest's as it is.
- **Between a Moving Body and a wall** somebody is squeezed. What is fixed wins: they slide along it as far as they get, and once the body is half through them they come out on its other side, 6 cm in one step at most in the test's gate. To shove them clear ahead of a closing gate they would have to go faster and faster.
- **A Character walks along the ground's own slope,** so uphill and downhill are as fast as level ground and nobody leaves the ground at a hilltop. It presses against the ground along the ground's normal, not along the pull, or it would creep downhill. Slower uphill is the game's: a shorter `Move`.
- **Above its limit it slides,** with friction. What is steeper than about 80° is a wall: beside one it falls and steers as in the open. Jolt calls both steep ground, and its ground normal is a mean over all contacts, so footing and normal come from the contacts themselves.
- **On slippery ground** it starts, stops and turns by what the ground holds, and slides where a slope is steeper than that ([ground-friction.md](ground-friction.md)).
- **Held for half a second** between steep sides it counts as standing, or it could never leave. Held is who touches something and comes down less than half as far as it should; being slow isn't enough, or a leap on a small moon could be repeated at its top.
- **Every end of a fall or a slide is a landing** with a speed of its own: onto a steep face, then onto the flat below it. A wall isn't one.
- **In water** it wades slower from the ankles on, and from 0.72 of its height it floats and goes with the flow, until the water is an eighth shallower.
- **One scene is one Zone.** Characters kilometres apart have no origin that serves them all, so each group needs a scene. Beyond 4 km from the origin the scene warns once.
- **Not yet:** Characters that stop each other, pushing things about, being carried by what one stands on, getting out of water over a bank higher than its step, another size while in a scene.
- **Settings may change at any time,** except the size.

## What stands on the ground

`GroundColliderOptions.Sources` takes any number of `IGroundColliderSource`s, each a rule that says what stands on a Surface Chunk: a Scatter's trees and rocks, a village, mines. The chunk brings them along.

- **Whole or not at all.** One worker job makes the ground's mesh and everything on it. While a source still lacks something, such as a tree's colliders, the chunk isn't there and a Character is held or stops at its edge. So nobody can stand on it where a trunk appears.
- **A source that fails is left out,** and said once: walking through a tree beats being held for ever.
- **One body for each set of layers,** at most eight a chunk, however many things stand on it. The scene's thread adds only those, for one chunk a step, and lets go of one chunk a step.
- **Who is inside something after all** is pushed out, by a fifth of what is left in each step. That happens at a chunk's border, where a trunk of the chunk that comes reaches over, and after a start, a teleport or a tree that a game adds. `PhysicsScene.HasRoom` asks first.
- **Parts that overlap** may each push them into the next, and then Jolt's solver stops (#694). Who is still inside something fixed after half a second is taken to the nearest place with room, in steps of 12 cm at most: on top of it up to their own height, else on the ground beside it within 8 m, else higher up (`WayOut`). Long Bodies leave the same way. A Moving Body that squeezes somebody doesn't count: it goes on by itself.
- **The Scatter is such a source:** `ScatterColliders` (Procedural). A game names the layers that are in the way, a maker for each variant's colliders, the layers they are on and a smallest scale, such as stones from 0.7 m on. It places them where that Scatter does, on an Authority too. **Which Scatter:** a player alone collides with the one that is drawn, made anew when a Quality thins it differently, so nobody runs into a tree they don't see. In a Session everybody collides with the Authority's, and a thinner Scatter isn't a part of the full one; so what is in the way there must be on layers that no Quality thins. A chunk waits for the exact ground around it, which placing reads. Each variant is made once, when the first chunk needs it; one that can't be made is left out and said once.
- **Colliders need no mesh (PC3).** `TreeColliderGenerator`, `BushColliderGenerator` and `RockColliderGenerator` make only them, the same to the bit as the whole tree's or rock's, with that Generator's Version and a key of their own. A new look makes no new ones.

## Tests

`CharacterTests` and `PhysicsAllocationTests`, headless: walks over hills and borders, one right round a body of 300 m radius over both poles, that check every step's length and height; things and layers; slopes; leaps at home, on the Moon and on two small moons; falls onto steep ground and against a wall; water and the way out of it; ground that is missing, ends ahead, fails or doesn't fit; colliders added round somebody; things that come and go with their chunk. The golden tests of trees, bushes and rocks compare colliders made without a mesh. NativeAOT: [`physics-walk.cs`](../../.github/native-aot/physics-walk.cs) in the nightly.
