# Swinging chains

Status: chains and the air at a place built (M4 slice B12, first part); linked chains, banners, an animal's loose parts (`ChainPlan.Of`) and shapes to bump against built; the cloak and long hair have pages of their own ([cloaks.md](cloaks.md), [hair.md](hair.md)) · Packages: `CaelithasEngine.Animation` (`SwingingChains`, `ChainPlan`), `CaelithasEngine.Procedural` (`Banners/`), `CaelithasEngine.Rendering` (`Renderer.WindAt`)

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
| `Radius`, how far its middle keeps from a shape, in metres. A lantern: its own | 0.01 | 0.03 on a body | 0.01 |

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Steps | Fixed, 1/120 s; what is drawn lies between the last two | The same swing at 30 and at 240 Frames a second. VRM's reference method scales the pull by the Frame's time but not the momentum, so its hair doesn't |
| Drawn from | What it hangs on now, not where that was a step ago | A tail would trail its body by up to 4 cm at a run [calc] |
| Lengths | All pulls along a chain are solved at once: each depends on its two neighbours alone (a tridiagonal system), two rounds, then once from the top down to be exact | Joint by joint a chain stretches under a heavy end or needs many passes. This holds 1,200 times the weight at the end, and no bone changes its length |
| Pull back | Each joint to its own place in the pose, not to one that follows from how the bone before it hangs, as VRM has it | [Below](#pull-back-is-not-vrms-stiffness) |
| Air | By the square of what blows across the bone, worked out so that it never overshoots the air's own speed | No wind and no step can shake it apart |
| Flutter | Gradient noise that drifts along the chain with the wind | A chain in steady air would lie still, and cloth doesn't |
| Long Frame | At most 8 steps, the rest is dropped; what it hangs on moves evenly in between | No spiral, no whip |
| Jump | More than 2 m or a quarter turn since the last Frame: it goes along stiffly. `Reset` begins anew | A teleport is no push |
| Far from the origin | Places count from the body's own in single precision, its way since the last Frame in double | Exact on any body |
| At rest | What hangs still in still air takes no steps and gives the same bits | No mesh is bent, no shadow drawn anew |

## Pull back is not VRM's stiffness

VRM pulls the end of each bone to where it would be if the bone hung at rest **from the one before it, as that one hangs now**. Built that way first, a stiff rope of 12 bones that a gust of 1 s had moved never went back: 5.7 s later its end was at 0.64 m of 1 m, the bones crumpled between (`Apply_WithPullBackAndNoGait_ComesBackToRest`, 2026-12-30). The pull moves a bone's end and nothing pushes back on the bone before it, so it feeds energy in. Only this rope of 12 was tried; a character's shorter chains may not show it.

Here each joint is pulled to **its own place in the pose**, counted from what the chain hangs on. It needs no counterpart, and a chain of any length comes to rest. For who fills a `ChainPlan` from a VRM character later:

- **`PullBack` is a rate,** the swings a second a joint would make about its place, the same at every rate of Frames. VRM's `stiffness` is a pull of no unit, scaled by the Frame's time but not matched by its momentum. So one is not a multiple of the other: find it by how fast the hair comes back, not by the number.
- **Far joints pull a chain straighter** than in VRM, where a bend is carried on to the end. A mane that should lie along a turned neck needs less `PullBack` towards its end (`Chain.Joints`).
- `gravityPower` goes to `Weight`, `dragForce` to `Drag` as a rate; neither carries over as a number.

## The air at a place

`Renderer.WindAt(position)` is the Wind at a place, gusts included. There are two kinds of gusts in the renderer. A tree's have a phase drawn by lot for each tree and know no place ([foliage.md](foliage.md#wind)). The grass's travel over the ground, and those are what `WindAt` gives, so a banner fills as the grass below it bends. `Wind.Gusts` says how much, as for trees: 0 is steady, 1 between still air and twice the mean. How far the gusts have gone is held in one place in the engine, `GustDrift`: the grass's shader and `WindAt` both read it, and M4's weather core later stands in for it there. **Next user:** Effects (smoke, sparks, a torch) take `Renderer.Wind` with one gust for the whole picture today. They can ask `WindAt` for the air where they are, so that smoke bends with the grass around the fire.

## Cost

A joint takes 0.06 µs a step in a tail that is pulled back on a moving body, and 0.11 µs in cloth that flutters in the wind, the pose included, on one core of the desktop [M, 2026-12-30]. At 30 Frames a second, four steps each:

| | Joints | A Frame [calc] |
| --- | --- | --- |
| A deer's tail and ears | 3 to 5 | 0.001 ms |
| Four loose chains, as many joints as a banner | 24 | 0.011 ms |
| A person's cloak and hood, without shapes to bump against | 30 | 0.013 ms |

**Shapes**, for a cloak of 25 joints and 6 of them: 16 to 118 exact tests a step and 115 to 145 comparisons of boxes, the most with the wind from behind, when it lies on the legs (counted, 12 s each of 11 cases). Testing every bone against every shape in every round took 900. What that is in time: not measured yet (`Animation.ChainJointOnShapes`).

**Linked chains take more** than that, for their threads and six rounds a step: 0.39 µs a joint and step for a banner (`Animation.ChainJointInWind`), 0.43 µs for a cloak that the wind presses on six shapes (`Animation.ChainJointOnShapes`), on the same core [M, 2026-12-31].

**The sample's banner** in wind, its bending and its shadow included, on an AMD integrated GPU (RDNA 2) at Low, 1280 × 720, from the tower's foot, with and without it by turns, three rounds of 8 s in one launch [M, 2026-12-30]: −0.002, +0.059 and +0.059 ms on a GPU Frame of 17.3 ms at the median, up to +0.12 at p95. The main thread took 0.03 to 0.06 ms more, before the slanting threads and with three rounds a step instead of six.

## Linked chains

`ChainPlan.IsLinked` makes chains side by side one piece of cloth, as they are listed:

- **Threads across,** from each joint to the one beside it, may slacken but not stretch: by half their length for a cloak that falls in folds, by a tenth for a banner with a rod in its hem (`ChainPlan.Slack`). A step ties them and straightens the chains by turns, six times, from the one side and from the other; the bones' lengths have the last word. Three times let threads stretch by 9% in a storm of 25 m/s along the cloth, six by less than 5%.
- **Spare cloth:** `ChainPlan.Fullness` lets them go farther apart than at rest, as folds open. 0 by default, for cloth that hangs flat; 0.15 for a [cloak](cloaks.md).
- **Slanting threads** too, from each joint to the one above the one beside, 2% longer than at rest at most. Without them nothing kept the cloth square: in gusts a banner leaned over sideways like a rack of loose slats, up to nearly level (seen in a clip, 2026-12-30; no still showed it).
- **The air pushes by how squarely the cloth faces it,** worked out from the joints around. Of what blows along it only 4% counts. So a banner edge-on to the wind hangs and flutters, and one that faces it lifts.

Four loose chains in one wind open like a curtain; that is why this came with the banner and not only with the cloak.

## Shapes to bump against

`ChainPlan.Shapes` are capsules on bones of the same body, by name (`ChainShape`): thighs under a cloak, a hip beside a lantern. They work for any chain on any body. None by default, and then a chain takes the same steps and gives the same bits as before there were any.

```csharp
Shapes = [new ChainShape("leftUpperLeg", From: Vector3.Zero, To: new Vector3(0, -0.4f, 0), FromRadius: 0.15f, ToRadius: 0.16f)]
```

- **The search comes first.** Boxes about whole chains are held against boxes about shapes, then single bones; only what is left takes the exact test, the nearest places of two lines. So a chain at the back never meets the front of a calf.
- **Pushed twice a step,** in the second and the fifth of its six rounds, so that the threads have a round left each time to pull even again. In the last two rounds, at the same price, threads were stretched by 16%.
- **A bone is pushed, not a joint:** both its ends by their share, so no leg slips through between two joints.
- **Shapes are met as they will be a step on.** What is drawn of a chain is a step old, and the body is drawn as it is now. In a sharp turn at a run a knee goes by 5 cm in a step, and a cloak's edge was drawn 2.6 cm inside the thigh that had pushed it out in full; now by 0.2 cm at most. Each chain counts from where it will hang then: in a turn a shoulder goes 1 cm farther in a step than the body does.
- **A push leaves no speed behind.** What lies on a shape goes along with it and slides on it, slowed by a tenth a step. With the speed left in, cloth hopped on a leg.
- **Shapes move evenly within a Frame,** as what a chain hangs on does: at 30 Frames a second a thigh doesn't jump into the cloth.
- **Where a chain hangs nearer to a shape than its `Radius`,** its first bone keeps only as far as it hangs, and a push does less the nearer it is to there. Pushed out all the way, the cloak's top flew 2 cm to and fro from Frame to Frame. Hang a chain where no shape comes: a lantern on a belt 6 cm above the hip joint hung inside the thigh whenever a sharp turn threw it up.
- **Few and large ones.** Between two that overlap a joint has nowhere to go.
- **For a cloak** they are measured from the clothes beneath: [cloaks.md](cloaks.md).

## Things beside the body

`ChainPlan.Things` says how many capsules on no bone the chains may meet, and `SwingingChains.SetThing` where each is: the plank somebody in a cloak sits on. None by default, at no cost. A plank is a few rods side by side, so near that no chain slips between; the ground a ball of 25 m right under it, flat to within a centimetre.

## Far off

A body too small on the screen to see it doesn't need to swing. `ChainPlan.SwitchScreenHeight` says from which size on, as a share of the screen's height like a Detail Level's, and the game says how large the body is (`SwingingChains.ScreenHeight`), as it alone knows its cameras. 0, the default: chains swing however far off.

- **Not frozen in the middle of a swing:** within 0.8 s they go over to their pose, slowly at both ends of the way, while they swing on beneath. Then a Frame costs nothing. Back near, they begin at their pose, and the swing comes in by the same way.
- **Not to and fro:** they start again at 1.25 times the size they stop at.
- **First seen far off,** or after a `Reset`, a body is as it should be, without a way there.
- **How large:** on a horse in the usual wind of 7 m/s the change is hard to see at 5% of the screen's height, 25 m at a field of view of 65°. In a storm of 14 m/s the tail hangs half a metre aside, and one sees it sink at 10%. A lower Graphics Quality can stop sooner.

## Banners

`BannerGenerator` makes cloth fixed along its top, on a beam, or along its side, on a pole: a banner, a flag, a pennant. A `BannerRecipe` sets size, taper, points, folds, colour, bands with straight or waved edges, and how many strips of bones it has. The result has a mesh, a `Skeleton` and the strips' names, which a `ChainPlan` takes as they are:

```csharp
BannerBundle banner = new BannerGenerator().Generate(recipe, context);
var plan = new ChainPlan { Chains = [.. banner.Strips.Select(strip => new Chain(strip.Bones, strip.Tip))], IsLinked = true, Joint = wool };
```

- **Starting patterns** in `Banners`: plain ones of our own, nobody's arms and no country's flag. A single waved bar on plain cloth, the first draft, is a real family's (the reference photographs show it).
- **A Sheet for every stretch between two bands** ([shapes.md](shapes.md#sheets)), edge to edge with the same columns: a band's edge is sharp at every Detail Level, without a texture of its own.
- **A rod in the hem** is a heavier last joint: seven times the `Mass`, and so a seventh of the `Air`. It keeps a banner straight below, as real ones are.
- **Real wind is too much for a pattern:** at 7 m/s cloth fixed along its top streams nearly level [calc]. The sample hands its banner half of the wind, so that one sees what is on it.
- **In the sample** it hangs with the wall and the tower, red with two lines (maintainer, 2026-12-30), on a mast in the tower's high corner (`HomeBanner`), not on a beam from the wall as first planned: the wall that is left faces away from the start, and there the tower hid it.
- **One side only:** its material is `DoubleSided`, and `Foliage` lets light through it.
- **Folds are modelled,** two or three soft ones that deepen from the fixed edge; the chains bend them along.

**Far away** the sample's banner swings every second Frame from 25 m on, and hangs as it was beyond 90 m, so its shadow rests too. Two Frames of 1/30 s are just the 8 steps chains take at once, so of longer Frames it skips none, or it would swing in slow motion. Below 15 Frames a second all chains do.

## Known limits

- Chains bump against the body they hang on and what they are told of, and not by themselves against walls, the ground, another body or each other. A banner is hung where it has room to swing.
- Shapes can stretch a single thread between linked chains for a moment, by up to 7% as somebody turns right about, where cloth alone gives 5%.
- What is wedged between two shapes in a steady wind never quite rests: a hem between two calves moved by up to 4 mm a Frame. A cloak's third capsule fills that gap.
- Between two chains the cloth itself is tested against nothing: over a thigh it may lie up to 2 cm lower than they do [calc]. So chains hang where something sticks out, and keep some room.
- No chain hangs on another one, and none has branches.
- A rope doesn't wind up: a bone turns the shortest way.
- A bone's mass counts half at either end, so a single short bone swings a little slower than a stick would.

## Tests

`SwingingChainsTests`: a rope of 1 m swings once in 1.67 s, within 5%, at 30, 60 and 240 Frames a second, and as a pendulum with a heavy end; it keeps every bone's length in every Frame, through a pause, a Frame of 2 s, a jump and a turn; with a pull back it comes to its pose and leaves all other bones to the bit; in wind it leans the more the harder it blows, flutters, and comes to rest after; no allocation. `ViewTests` lets a chain come to rest among cached shadows: the same pose to the bit, nothing bent, and its shadow stands still. `ChainShapesTests`: a cloak on a person who runs or stands with the wind behind, turns sharply and turns right about, and a lantern on a belt, stay out of the body, and without shapes don't; a rope that lies on a ball comes to rest and falls once it is gone. Four linked chains stay one piece of cloth in light air and in a storm, from every side. `BannerGeneratorTests` checks any Recipe for size, bones, colours and that its bands meet the cloth. The gusts' property test is in `FoliageWindTests`, and `FoliageTests` asks `WindAt` along a line in a held wind. Costs: `Animation.ChainJointInWind` and `Animation.ChainJointOfTail` in the bench.
