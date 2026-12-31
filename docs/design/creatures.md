# Creatures

Status: the stone walker is built (M4 slice B2), and animals from a body plan with their coats (B5); people come later ([research](../research/creature-generators.md)) · Packages: `CaelithasEngine.Procedural` (`Creatures`), `CaelithasEngine.Animation`, `CaelithasEngine.Core` (`Snapshots<T>`)

How creatures are made and walk, and how an entity gets from the Authority's Tick into a Frame. Clips, blending and skinning are in [animation.md](animation.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| First creature | A walker of 12 to 20 loose stones on 2, 4 or 6 legs | Rigid pieces need no skinning: moved meshes already have motion vectors and shadows |
| Stones | Recipes for the `RockGenerator`, at most eight different ones a walker; mirrored legs share theirs. Boulders for hips, chest and limbs, Slabs for back, feet and head. Of a few candidates it takes one that nearly fills its box, and fits limbs to where the rock really ends. A trunk stone also has to reach every leg that hangs on it, and a slab or a foot with a hole over or under it closes up | The rocks' own look, and little memory. A fracture may take 40% off a side, and what hangs there would float |
| Joints | A narrow open line at knees and elbows; hips, shoulders and neck are sockets, sunk into the trunk | Stones that overlap everywhere melt into a clay figure; a hip at the trunk's edge tears open in a wide step |
| Gameplay Output | Bones, gait, mass and which stone hangs where: exact, with golden hashes | Whoever hosts the creature and whoever draws it make the same body from a Recipe |
| Look | Poses, foot places, bob and lean | Gameplay reads none of it, so nobody sends it |
| Size and speed | Speed from Froude's number (0.06), stride by Alexander's fit | Large things walk slowly for their size; that is most of what makes them look heavy |
| Feet | Stride by distance walked; a foot that is down keeps its place on the body in doubles | Feet that slide are the first thing one sees |

## What a game can change

- **By the Recipe:** Seed, 2, 4 or 6 legs, the hips' height, gravity, the pace for its size, and how round, rough and broken its round and its flat stones are (`StoneLook`), within limits at which a test holds the joints closed.
- **By its own code:** a `StoneWalker` of its own arrangement of rocks on bones. The stones' Material, moss and tint, how many there are and where they go, all of it the sample's. `Skeleton`, `Gait` and `GaitDriver` know nothing of stones: a body of a game's own, up to 64 bones and 1 to 8 legs of two or three bones each, walks and stands by them, and `Pose.Place` puts any mesh on a bone.
- **An animal:** all of it, by its Body Plan (below).
- **Not yet:** a Stone Walker's proportions, the number and size of its stones, its head, other numbers of legs. They are fixed in `StoneWalkerGenerator`.

## Animals

An `AnimalPlan` is one kind of animal as numbers alone: parts with their cross-sections as a side view shows them, joints, which parts are legs, mass and gait. Another kind is another plan, not other code: the tests hold a lean one on long legs (`AnimalPlan.RedDeerHind`) and a barrel on short ones without shoulder blades to the same rules. All lengths are shares of the shoulder height, so a Recipe sets size, girth, how much single ones differ, and gravity.

- **What hangs loose** is a part's `Loose`: how fast it comes back to its place and how fast a swing dies out. The hind's tail and ears have it; by default a part is stiff. `ChainPlan.Of(animal)` makes a Chain Plan of it ([swinging-chains.md](swinging-chains.md)), which goes over the gait's pose last. For looks alone: bones, gait and colliders don't know of it.
- **Two Generators, one Recipe.** `AnimalGenerator` makes bones, names, gait and what others run into in microseconds: Gameplay Output, with golden hashes. `AnimalMeshGenerator` makes the Posed Mesh in four Detail Levels in 1.6 to 3 s of a worker: look only, so an Authority never waits for it.
- **The mesh** is one closed surface, a Loft a part, blended where they meet ([shapes.md](shapes.md)). Legs grow out of the trunk without a seam, which tubes pushed into one another don't.
- **Bone Weights are worked out, not painted:** which part made a place and how far along it that is say which bones it hangs on. Where a part grows out of another, the one below gives way, or the trunk would hold half of a thigh back. A part of a pair has no say beyond the middle of the body, or the trunk between two legs would join each to the other's bones.
- **A coat is data too** (`AnimalCoat`): one colour and zones on the plan's parts, each from where to where along and around it. It is look only, so it isn't in the `AnimalRecipe` but beside it, in the `AnimalMeshRecipe`. It becomes vertex colours, a few centimetres fine on a deer. What is finer comes from the material: `MaterialTemplate.Fur` is a grey to multiply it by. A small thing with a colour of its own, such as an eye, is a part of the plan without a joint.
- **One differs from the next** by the Seed: height by up to 6% either way (`AnimalRecipe.Variety`), girth by 14% (`GirthVariety`), and the coat in brightness and between the coat's own colours and another end (`AnimalCoat.Other`), redder to greyer for a hind. That spreads their weights by 12 to 14% about the mean, as measured herds' ([Mesola, 76 kg, SD 10.5](https://www.tandfonline.com/doi/pdf/10.1080/11250003.2014.895432)) [S]; a test holds it.
- **Hair lies along each part:** the mesh's texture coordinates run from a part's first Station to its last and around it (`MeshBundle.WithUvsAlong`), so the fur's texture goes down the legs and along neck and back. At least nine tenths of the skin show it at half to twice its size, at the two finer Detail Levels. Where two parts meet it breaks off and turns within one triangle: not seen from 3 m, and there to be found from nearer. `AnimalCoat.MetresPerTile` sets the size, 0 leaves the coordinates out.
- **The weight is checked:** without 2 cm of coat a plan's body holds as many litres as it has kilograms, 15% less to 10% more. A side view alone doesn't show it: the first hind fitted three photographs and held 167 litres.

What to keep to in a plan:

- **End a trunk bluntly,** at nearly its full height, and let its round end close it. A trunk that tapers to a point looks nearer to the neck around it than it is, and the blend swells to a collar there.
- **Begin a leg small and deep** inside the trunk. A leg ends flat at both ends, so a wide beginning shows as a shelf over the thigh.
- **Reach** is how far a joint pulls the surface around it along: 0.15 to 0.2 of the height at a hip, or the flank folds sharply before the thigh.

The red deer's summer coat is set by photographs, none of them calibrated, so only relations count: red : green : blue of the back 0.54 : 0.27 : 0.19 and 0.56 : 0.27 : 0.17, the neck 1.15 to 1.26 times as bright as the back and greyer, brightness within the back varying by 41 to 54%, and the back 0.6 and 0.95 times as bright as green grass beside it.

## The walk

`GaitDriver` turns where a creature is and how fast it goes into a `Pose`. It holds one phase, moved on by the distance walked and by the way the feet travel in a turn.

- **A step** begins when the leg's share of the stride says so, and only if the foot stands badly. So a creature that stops squares up its feet and then stands still, and one that turns on the spot steps round, by the same rule.
- **Out of turn** a foot steps only when it is left behind: farther from its rest place than a stance ever takes it, by a quarter more. The first stride after a rest begins at half its length, as all feet stand side by side then and the last to step would be left far behind by a whole one. In turn or out of it, it waits while as many feet are in the air as the gait ever has: a walker on two legs that stops at once has one foot left behind on either side, and would hang over the ground.
- **A foot in the air** aims at where it has to stand for the hip to pass over it in the middle of its stance, worked out anew each Frame from speed and turn.
- **The body** rides at the feet's mean height, tilted as the ground under them is. It dips a little when a foot lands and leans over the feet that stand, a little before they do. Legs reach their feet over a whole stance on the flat. On a slope the body sinks for one that won't, a third of a second ahead and softly, because a body that drops and springs back at each step looks light; the foot never leaves its place.
- **Legs of three bones** (`Leg.Cannon`), such as a deer's hind leg with its hock or an insect's with the knee in the air, reach a foot in many ways. `ThreeBoneIk` takes one: knee and hock bend against each other and fold by the same angle from rest, much as tendons couple them in a horse. So one number decides, it has a closed form, and at rest the leg stands as its Skeleton does. A leg whose two joints bend the same way is refused.
- **Two legs** say nothing of the slope ahead, so the body leans into it instead of tilting with it.

The ground is the Surface's own (`ISurface.Sample`), exact ground only, once a Frame for each foot in the air. Ground that changes, by a step of a Bake or by digging, is another Surface: the feet that are down then go straight onto it at once. At home it can't happen: the sample's walkers stand on the home's first ground, so `--ground swing`, which raises and sinks it, isn't supported with them.

## Where they go

In the sample `WalkerSystem` moves them in the Tick, with exact arithmetic ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)). How they get over the ground is the engine's `Steering`, and hinds are a `Herd`: [herds.md](herds.md). What a stone walker by itself does:

- **The ground** is looked at once, in the first Tick: `WalkerGround` keeps for every square metre within 60 m how far it is from trees, rocks, the field wall, the model before the start, steep ground and water, from the authoritative Scatter at full density. After that a look is four array reads.
- **A goal** within 40 m, then a rest, then the next. There is no path search.
- **The player** is looked at once from 12 m, for ten seconds; then it walks on, and its head follows them. It goes round them and stops before them, unless `WalkerRules.StopsForPlayer` is off (`--walkers 3:push`): then it walks on, and it is their body that gives way.
- **What stops people** is `StoneWalker.Physics`: the outline of trunk and head from above, with upright sides from 0.3 of the hips' height up. The stones' own shape would be wrong: on four legs the chest is widest above a person's head, so it would press them down instead of aside.

- **Each leaves the other room to stop.** A hind walks more than twice as fast as stone, so who looks for room counts how far the other still comes.

Started without any flag the sample has three stone walkers and a herd of eight red deer hinds that graze; `--walkers` and `--hinds` pick how many, 10 of stone and 12 hinds at most. `--walkers 5:together` has the stone walkers keep each other company, as a herd too. `--hinds 8:165:24:12` has the hinds belong 24 m from the start at 165° and stay within 12 m of there. The hinds shy from the player ([herds.md](herds.md#herds)). Any other command line has none, so runs that measure, capture or test stay as they were, and a game without walkers hosts no Authority.

## From Tick to picture

Until M5's Transport exists ([ADR 0004](../adr/0004-single-player-is-an-in-process-authority.md)):

- **What travels** is what [networking.md](networking.md#interpolation-and-extrapolation) would send: an id and movement state, never bones or a gait's phase.
- **`Snapshots<T>`** holds the last eight sets of rows with the time their Tick fell due. One thread writes, one reads, neither waits.
- **The picture shows the world two Ticks ago** (67 ms), blended between the two sets around that moment. Two are enough for a Tick that starts late on Windows' 15.6 ms timer. When nothing newer has come, the newest holds.
- **State that begins anew** is written with another epoch, as the walkers' is with each Play. Nothing is blended over that, and the client draws nothing until the rows are its own morning's; else they would fly from where the last one ended to where this one begins.
- **Creatures keep their own time** in their rows. It stands still while the game is paused, so feet stop with the body.
- **The client tells the Authority of the player** through the same type, one row each Frame.
- **A recording** steps the clock, and each Frame waits for its Ticks ([app-host.md](app-host.md#the-authority-and-tick-systems)), so a clip is the same each time from its first stepped Frame on. What came before runs by the wall clock: where the walkers are when the recording starts differs from run to run.

## What they cost

A herd of eight red deer hinds that graze ([herds.md](herds.md)), on an AMD integrated GPU at Low, 1280 × 720, shown and hidden by turns in one launch, three rounds of 5 s each: the median of the rounds' differences and their spread, in ms [M] (2026-12-30). A Tick of the herd isn't in the difference, as it goes on unseen; it takes 1.9 µs, and 3.2 while they flee.

| Seen from | GPU without them, median | With them | At the 95th percentile | Main thread |
| --- | --- | --- | --- | --- |
| About 12 m | 22.79 | +0.11 (0.07 to 0.16) | +0.17 (−0.04 to 0.25) | +0.10 (0 to 0.10) |
| About 40 m | 22.95 | +0.15 (0.13 to 0.16) | +0.25 (0.09 to 0.27) | +0.08 (0.08 to 0.11) |

Fleeing at a trot costs no more than grazing, as far as this tells them apart. The same setting, two launches each of one round of 4 s, the hinds first in one and last in the other: what comes first in a launch is dearer by up to 0.1 ms, so only the mean of both counts [M] (2026-12-31). In the second launch the measured seconds were the end of their flight.

| Eight hinds | GPU, median: mean (each launch) | Main thread |
| --- | --- | --- |
| Graze | +0.11 (0.19, 0.03) | +0.10 (0.09, 0.10) |
| Graze, ears and tails moving by themselves | +0.11 (0.22, −0.01) | +0.12 (0.13, 0.10) |
| Flee | +0.11 (0.12, 0.10) | +0.11 (0.13, 0.09) |

GPU ms a Frame that stone walkers add, with against without in one launch, the player standing, each round of 10 s by itself (2026-12-29). The walkers roam on between rounds, so they differ [M]:

| | Low, AMD integrated GPU, 1280 × 720 | Main thread |
| --- | --- | --- |
| Three on the meadow, looking towards the forest | 0.22, 0.28, 0.38 on 24.7 | +0.3 to 0.4 |
| Three put into the forest, where they never go | 0.49, 0.66, 0.80 on 26.9 | +0.3 to 0.4 |
| One, there | 0.14, 0.29 | +0.2 |
| Ten, there | −0.20, 0.22: they hide grass and trees | +0.6 to 0.7 |

Measured before [Still Maps](still-maps.md), which take off most of it: it was the shadow maps, redrawn where they move, 0.3 to 0.9 ms for three. What a walker hides comes off again. Close by, 7 to 16 m from the player, spike 1 of [M4](../plans/m4-bodies-in-motion.md#spikes) measured 0.7 ms for three in the meadow. At High on the RTX 5090 neither three nor ten could be told from none, with the memory clock jumping meanwhile; the main thread takes 0.5 ms more for three and 0.8 for ten.
