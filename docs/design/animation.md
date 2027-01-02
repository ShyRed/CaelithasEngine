# Animation

Status: gaits, IK of two and three bones and foot placement for rigid creatures built (`GaitDriver`, M4 slice B2, [creatures.md](creatures.md)); meshes that bend built ([posed-meshes.md](posed-meshes.md), B4); clips written in code, clips cooked from files ([clip-import.md](clip-import.md)) and layers over a pose built (`Clip`, `PoseLayers`, B8); what hangs and swings built ([swinging-chains.md](swinging-chains.md), B12's first part); who stands about built ([standing.md](standing.md), B8); limbs that reach for a place built (`Reach`, [herds.md](herds.md#grazing-and-other-reaches), B6); states of a whole body built ([body-states.md](body-states.md), B8); who slides or swims built ([slides-and-swimming.md](slides-and-swimming.md)); who sits built ([seats.md](seats.md), B9); the rest designed · Packages: `CaelithasEngine.Animation` (headless), GPU skinning in `CaelithasEngine.Rendering`

Animation moves skeletons: characters, **Mounts**, generated creatures, NPCs, and the wheels, rotors and control surfaces of **Vehicles**. It plays clips, blends them, bends limbs with IK, and walks generated creatures with a gait that fits their body. Poses are cheap enough to run for crowds, and the **Authority** can compute them without a GPU, so lag-compensated hits use real hitbox poses.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Package | New headless `CaelithasEngine.Animation` (Core, Universe, Procedural data types); Rendering depends on it | The Authority needs poses; rendering must not own them |
| Formats | glTF skins and clips via the engine's glTF reader in `Cook` ([gltf-import.md](gltf-import.md)), baked to a compressed clip in the **Asset Cache** | One import path |
| Runtime | Pose jobs on `Frame` (client) and `Simulation` (Authority, hit poses only); SoA, zero allocation | [threading.md](threading.md) |
| Graphs | Blend trees and a small code-first state machine | No visual graph |
| IK | Two-bone, FABRIK (CCD fallback), look-at, foot placement | Humanoids and 2 to 8+ legs |
| Locomotion | Procedural gait from the Generator's `Gait`; people by clips on that gait's clock ([gaits.md](gaits.md#going-by-clips)) | A seed makes a body with no clips; people look best as recorded |
| Vehicles | Parts driven by pure functions of physics state | Visual only |
| Network | Derived from movement state; only Montage ids replicate | Bandwidth, one source of truth |
| Detail Levels | Update rate by screen size; Impostors static; optional vertex animation textures | Thousands of animated things |

## Goals and non-goals

- Goals: one pose model for people, creatures and machines; Authority-side hit poses without a GPU; about 100 animated characters per View in a few ms of worker time (to measure).
- Non-goals: a visual graph editor, motion matching, a limp body that keeps its balance or fights back ([below](#bodies-that-fall-limp)), cloth that folds and single hairs (tails, manes and banners are [chains of bones](swinging-chains.md)), facial capture.

## Design

### Package and data flow

`CaelithasEngine.Animation` holds `Clip`, `Pose`, blend nodes, state machines, IK, gait and vehicle drivers, and never touches the GPU. `Skeleton` and `Gait` are plain data types in Procedural, which creature Generators return and Animation consumes: one skeleton type for generated and imported bodies. Foot placement samples the Surface today; with characters in Physics it queries that directly (Animation → Procedural, Physics in [architecture.md](architecture.md)), so `UseAnimation()` needs no wiring.

Per frame: movement state (speed, turn, grounded, Seat, Montage ids) is the input; the `Frame` scheduler evaluates poses in parallel batches; model-space bone matrices go into the **Extract** and Rendering skins on the GPU ([rendering.md](rendering.md)). The Authority runs the same code on `Simulation`, only for entities with bone-bound hit shapes and only when a hit test or history needs them.

### Clips and layers, as built

```csharp
var carry = new ClipDraft("carry a torch", seconds: 1).Turn(HumanoidBones.RightUpperArm, 0, raised).Turn(HumanoidBones.RightLowerArm, 0, bent).Build();
var layers = new PoseLayers(walker.Skeleton, walker.Names);
layers.Add(HumanoidBones.RightUpperArm).Play(carry);

// Each Frame, after the gait:
driver.Advance(ground, motion, seconds);
layers.Apply(driver.Pose, seconds);
```

- **A clip holds turns, no lengths:** each bone's turn from rest, seen from the bone it hangs on, 30 keys a second. So one fits a tall body and a short one.
- **Bones by name** (`BoneNames`): a body built like a person uses VRM 1.0's names (`HumanoidBones`), and a clip leaves out what a body lacks. A Stone Walker on two legs has them, so a person's clip moves it too.
- **Layers** go over a pose in the order they were added. What none moves stays to the bit as the gait had it. A layer can't move the body or a leg: the feet would leave the ground. That is for a state.
- **Changes never jump:** a layer goes on from the turn and speed its bones have and lets the difference die out (inertialization), so only the new clip is worked out meanwhile.
- **By itself, now and then:** a `RestPlan` lists movements of a body at rest: which bones, a few clips of which one is drawn each time, how long between, how long it stays, how long back. `RestMovements` plays them for one body, each at times of its own from the body's Seed. How restless it is now is the game's to say each Frame (`often`), and 0 begins nothing new. An ear that turns, a flick of the tail, a person who scratches the head; the sample's are in [herds.md](herds.md#at-rest).
- **From files:** `Clip.From` fits a cooked clip to a body ([clip-import.md](clip-import.md)).
- **By the stride:** `StrideClips` are a walk and a run that a `GaitDriver` goes by ([gaits.md](gaits.md#going-by-clips)).
- **The whole body,** hips and legs too, one state at a time with rules for the change: `BodyStates` ([body-states.md](body-states.md)).
- **Not yet:** events.

### Clips and runtime model

- Import: built, for glTF and BVH ([clip-import.md](clip-import.md)). Later clips carry named events (footstep, hit window) that fire once per crossing, also across loops and jumps.
- Root motion is a separate track, per clip "apply" or "ignore". In networked play it feeds the movement step as a desired delta, so prediction can replay it.
- Skeletons hold up to 256 bones (default cap 128 characters, 64 creatures), parents before children: evaluation is one linear pass. `Pose` is SoA; each worker owns a pose arena reset per frame, with no heap allocation after warm-up.
- Budget (default, to measure): 25 bones, 3 layers, one IK pair under 20 microseconds per character on one core.

### Blending, layers and state machines

- Nodes: `Clip`, `Blend1D` (speed), `Blend2D` (direction), `Additive`, `Layer` (bone mask, weight), `Mirror`. Transitions cross-fade, with an inertialising option.
- A `HandPose` (built) says how fingers are held, from straight ones, so that it looks alike on any body: relaxed, loose fist, a grip square to the hand, one round a pole that lies slantwise in it ([staffs.md](staffs.md#in-a-hand)), or a game's own. Two in one `Clip` give the way between.
- Layers use named bone masks (upper body, arms, head). Montages are one-shot clips on a layer with blend in and out; the machine resumes after.
- State machines are code-first ([body-states.md](body-states.md)). More than about 12 states means split into layers.

### IK

| Solver | Use |
| --- | --- |
| Two-bone | Arms and legs with two segments; pole vector |
| `Reach` (built) | A muzzle to the grass, a hand to a door, a crane's hook: two bones as an arm, more in an even arc ([herds.md](herds.md#grazing-and-other-reaches)) |
| FABRIK, CCD fallback | Spines, tails, tentacles, legs with three or more segments |
| Look-at | Head, eyes, turrets; angle limits |
| `FeetOnGround` (built) | Any pose made for level ground, on the ground that is there ([below](#feet-under-any-pose)) |

Later foot probes go through a Physics ray query, for steps and floors that are no Surface. Entities beyond 25 m skip IK. Order: animation, root and pelvis, limbs, look-at.

### Feet under any pose

`FeetOnGround` takes a pose that stands on a level floor and puts its feet on the real ground: somebody who sits by the road or waves on a slope, by a clip. A `GaitDriver` places its feet itself; both bend legs by the same code (`LegIk`).

- **On level ground nothing changes,** to the bit, however straight or lifted a leg is in the pose.
- **Each foot** goes up or down by what the ground does under it, tilted as the ground is. One that is lifted stays as high over the ground as it was over the floor.
- **A leg that is too short lifts its heel first,** by 2 cm for a grown person, which nobody sees. Hooves and stones have none.
- **Only the rest lowers the body,** by what the feet asked for within about a stride, over a spring. Lowered at once by whichever leg was straight, hips bobbed three times as far as they were recorded, which looked abrupt while the feet were perfect.
- **It never tilts a trunk.** On four legs whoever makes the pose has to, or two legs hang over a slope.
- **It goes after** all that moves hips or legs, and before an arm's `Reach` and what swings.

### Procedural locomotion for generated creatures

A creature's Generator returns its gaits, and a `GaitDriver` walks it by them over any ground, on two to eight legs, from standing to a run, without a clip: [gaits.md](gaits.md).

### Bodies that fall limp

Planned as slice B11 of [M4](../plans/m4-bodies-in-motion.md), not built. A game may hand a body to physics: an animal that dies, somebody who is knocked over. Its bones fall from the pose they are in, with the speed they have, bend as far as their joints allow and come to rest on the ground, on stones and on walls.

- **Optional.** Nothing falls unless the game asks, and a game that never asks pays nothing. What makes a body fall, and what follows from it, is a rule of the game's: in a peaceful one nobody does.
- **For any `Skeleton`:** a Stone Walker, a deer, a person, a game's own. Mass, colliders and the limits of its joints are data beside it, from the Generator or the game, not code for each kind of body.
- **There and back.** Animation gives the pose and takes it back, so somebody may stand up again: from how they lie into a clip or a gait.
- **Jolt's own ragdolls** do the work, which BRUTAL's binding has. `PhysicsScene` moves only Characters and what a game moves so far, and never runs Jolt's own step. B11 brings that step, which carts and boats need too.
- **What lies still sleeps.** How many may fall at once is a setting, with a number of its own at Low; what it costs is to be measured first.
- **Network:** that a body falls, and from which push, is replicated, not its bones. Each client lets it fall by itself, so two of them may see it lie a little differently.

### Vehicles and machines

`WheelDriver`, `RotorDriver`, `ControlSurfaceDriver` and `TrackDriver` are pure functions of replicated Vehicle state (wheel spin, suspension travel, throttle, deflection) and the render clock, so remote Vehicles need no extra data. Fast rotors blend to a blur proxy. Gear and doors are two-state machines with an Montage id.

### Speech and faces (optional)

If Speech carries timing ([audio.md](audio.md#speech)), a `VisemeTrack` maps phonemes to 8 visemes and drives blend shapes or the jaw; without timing, amplitude drives the jaw. Off by default; never runs on a Dedicated Server.

### Detail Levels

| Level | Condition (default, to measure) | Update |
| --- | --- | --- |
| Full | Larger than about 10% of screen height | Every frame, IK on |
| Half | 3% to 10% | Every 2nd frame, IK off past 25 m, interpolated between updates |
| Quarter | 1% to 3% | Every 4th frame, fewer bones (rig Detail Level), no IK |
| Frozen | Smaller than 1% or outside every View | Pose held; time still advances so phase is right on return |
| Impostor | Impostor Detail Level | Does not animate; the baked Impostor is static ([rendering.md](rendering-scene.md#detail-levels-and-impostors)) |

The level is chosen from the largest screen size across all **Views** (splitscreen and VR eyes included), with hysteresis, and updates are staggered by entity id. Optional vertex animation textures bake a gait cycle for far herds: the GPU samples it per instance with a phase offset, so a draw costs no CPU pose work.

### Networking

- Not replicated: poses, bones, gait phase, IK. Replicated: explicit Montage ids (e.g. "reload", "mount") with a start time on the shared clock, on `Events`; a late joiner gets the active Montage and its offset.
- Remote entities animate from the interpolated state at the render clock ([networking.md](networking.md#interpolation-and-extrapolation)), so feet and Vehicles match drawn positions.
- Hitbox poses: the Authority evaluates only entities with bone-bound hit shapes at tick rate from the same replicated inputs, and stores bone transforms in the 500 ms history ([networking.md](networking.md#lag-compensation)). Client poses never decide a hit.

### Rendering side

A compute pass bends each posed mesh once a Frame (4 weights) into ordinary vertices, which shadows, depth and colour share: [posed-meshes.md](posed-meshes.md). `MeshInstance.SetPose` takes a `Pose`'s bones; only a pose that changed is bent again.

## API sketch

```csharp
var machine = new AnimMachine<Move>("locomotion")        // Move: game-defined parameter struct
    .State("idle", clips["idle"])
    .State("run", new Blend1D(p => p.Speed, (0f, clips["walk"]), (6f, clips["run"])))
    .Transition("idle", "run", when: p => p.Speed > 0.2f, fade: 0.15f)
    .Transition("run", "idle", when: p => p.Speed < 0.1f, fade: 0.2f);

var rig = world.Spawn(skeleton)
    .WithLayers(machine,
                Layer.Upper(masks.UpperBody),            // actions play here
                new FootPlacement(feet: ["foot.L", "foot.R"]),
                new LookAt("head", limit: 70f));

rig.Play(Montage.Named("reload"));                         // replicated as an Montage id

// Generated creature: gait comes from the Generator output
var horse = creatureGenerator.Generate(recipe);
world.Spawn(horse.Mesh, horse.Rig)
     .WithGait(horse.Gait, ik: IkSolver.Fabrik);          // speed-matched, 2 to 8+ legs

app.UseAnimation(a => a.IkDistance = 25f);
```

## Gotchas we design around

- Foot sliding: gait advances by distance, not time, and leads the clips a body goes by.
- IK popping on stairs: smooth targets, clamp the pelvis offset, hold the foot in stance.
- Root motion fights prediction: it is a movement input and never moves a transform.
- Riders and passengers follow the Vehicle or Mount pose on the same render clock, or they judder.

## Debug Views and tests

- **Debug Views**: skeleton draw (bones, axes, names), pose timings per entity and per job batch, IK targets and ground probe hits, gait phase per leg, Detail Level colouring and update rates, hitbox poses (Authority versus client), bone count and skinning cost, active Montages.
- Tests: golden pose hashes; blend identity (weight 0 and 1); stance feet have zero ground speed for 2, 4, 6 and 8 legs over a seed range; allocation tests for pose evaluation and state machines; lag-compensated hit on a moving character; Dedicated Server run with no rendering; benchmark of 100 and 1000 characters.

## Open questions

- Port ozz-animation (BSD-style, proven runtime and offline) or write our own? Spike: port the sampling core and compare cost and size.
- ACL (Animation Compression Library, MIT) versus our own quantiser: compare size and decode time on 50 clips; licence and AOT fit.
- How many Authority-side animated entities fit the tick budget (to measure)?
- Vertex animation textures: at what vertex and frame count does memory beat CPU poses?

## Sources

- [procedural.md](procedural.md), [physics.md](physics.md), [networking.md](networking.md), [rendering.md](rendering.md), [architecture.md](architecture.md).
- ozz-animation, ACL and glTF 2.0 specification (primary sources, to verify licences and details before adoption).
