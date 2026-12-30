# Swinging chains

Status: chains and the air at a place built (M4 slice B12, first part); a banner, the deer's tail and ears, linked chains and shapes to bump against [planned](../plans/m4-swinging-chains.md) · Packages: `CaelithasEngine.Animation` (`SwingingChains`, `ChainPlan`), `CaelithasEngine.Rendering` (`Renderer.WindAt`)

What hangs swings: a rope, a lantern on a belt, a tail, a mane, a banner. A **Chain** is bones that hang one on another. Each lags behind what it hangs on, falls, takes the wind, and is pulled back to its place in the pose if the game wants it.

## What a game does

```csharp
var tail = new ChainPlan
{
    Chains = [new Chain(["tail1", "tail2", "tail3"], Tip: new Vector3(0, -0.08f, -0.02f))],
    Joint = new ChainJoint { PullBack = 2.5f, Drag = 3, Weight = 0 },
};
var swinging = new SwingingChains(hind.Skeleton, hind.Names, tail);

// Each Frame, last of all:
driver.Advance(ground, motion, seconds);
layers.Apply(driver.Pose, seconds);
swinging.Apply(driver.Pose, gravity, renderer.WindAt(place), seconds);
animal.SetPose(driver.Pose.Bones);
```

- **Optional:** no Feature, nothing in `UseGameDefaults()`. Who makes none pays nothing.
- **Look alone:** once a Frame on the client. No Tick, Gameplay or network reads it, so two players may see a tail hang a little differently.
- **Without a body** it is the same: a `Skeleton` with no legs, what carries the chains as bone 0, and a `Pose` whose `Origin` the game sets if it moves. `MeshInstance.SetPose` takes its bones ([posed-meshes.md](posed-meshes.md)).
- **Pull and wind are handed in,** in the axes of `Pose.Origin`: a small planet, a ship and a game with weather of its own need nothing else. A ship's hard turn is felt only if the game adds it to the pull.

| `ChainJoint` | Rope | Cloth | Tail |
| --- | --- | --- | --- |
| `PullBack`, swings a second about its place in the pose | 0 | 0 | 2 to 4 |
| `Drag`, how fast a swing dies out, a second | 0.1 | 0.5 | 3 |
| `Weight`, its share of the pull. 0 where the pose is modelled as it hangs | 1 | 1 | 0 |
| `Mass`, for its length, against the others. A lantern at the end: 50 | 1 | 1 | 1 |
| `Air`, how strongly the air takes it along, a metre | 0.05 | 1 (canvas) to 3 | 0 to 0.1 |
| `Flutter`, unrest in the air about it, as a share of the wind | 0 | 0.2 to 0.3 | 0 |

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Steps | Fixed, 1/120 s; what is drawn lies between the last two | The same swing at 30 and at 240 Frames a second. VRM's reference method scales the pull by the Frame's time but not the momentum, so its hair doesn't |
| Drawn from | What it hangs on now, not where that was a step ago | A tail would trail its body by up to 4 cm at a run [calc] |
| Lengths | All pulls along a chain are solved at once: each depends on its two neighbours alone (a tridiagonal system), two rounds, then once from the top down to be exact | Joint by joint a chain stretches under a heavy end or needs many passes. This holds 1,200 times the weight at the end, and no bone changes its length |
| Pull back | Each joint to its own place in the pose, not to one that follows from how the bone before it hangs, as VRM has it | That pull has no counterpart, so it feeds energy in: a chain of 12 crumpled. A chain of three doesn't show it |
| Air | By the square of what blows across the bone, worked out so that it never overshoots the air's own speed | No wind and no step can shake it apart |
| Flutter | Gradient noise that drifts along the chain with the wind | A chain in steady air would lie still, and cloth doesn't |
| Long Frame | At most 8 steps, the rest is dropped; what it hangs on moves evenly in between | No spiral, no whip |
| Jump | More than 2 m or a quarter turn since the last Frame: it goes along stiffly. `Reset` begins anew | A teleport is no push |
| Far from the origin | Places count from the body's own in single precision, its way since the last Frame in double | Exact on any body |
| At rest | What hangs still in still air takes no steps and gives the same bits | No mesh is bent, no shadow drawn anew |

## The air at a place

`Renderer.WindAt(position)` is the Wind at a place, gusts included. There are two kinds of gusts in the renderer. A tree's have a phase drawn by lot for each tree and know no place ([foliage.md](foliage.md#wind)). The grass's travel over the ground, and those are what `WindAt` gives, so a banner fills as the grass below it bends. `Wind.Gusts` says how much, as for trees: 0 is steady, 1 between still air and twice the mean. How far the gusts have gone is held in one place (`GustDrift`), which the grass's shader and `WindAt` both read. M4's weather core takes its place later, handed in the same way.

## Known limits

- Chains don't bump against anything yet, and nothing holds several together: that comes with the banner and the cloak.
- No chain hangs on another one, and none has branches.
- A rope doesn't wind up: a bone turns the shortest way.
- A bone's mass counts half at either end, so a single short bone swings a little slower than a stick would.

## Tests

`SwingingChainsTests`: a rope of 1 m swings once in 1.67 s, within 5%, at 30, 60 and 240 Frames a second, and as a pendulum with a heavy end; it keeps every bone's length in every Frame, through a pause, a Frame of 2 s, a jump and a turn; with a pull back it comes to its pose and leaves all other bones to the bit; in wind it leans the more the harder it blows, flutters, and comes to rest after; no allocation. The gusts' property test is in `FoliageWindTests`, and `FoliageTests` asks `WindAt` along a line in a held wind. Costs: `Animation.ChainJointInWind` and `Animation.ChainJointOfTail` in the bench.
