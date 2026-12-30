# Cloaks

Status: built; a traveller in the sample wears one (M4 slice B12, second part), in one plain colour · Packages: `CaelithasEngine.Procedural` (`Humans/`: `Cloak`, `CloakGenerator`), `CaelithasEngine.Animation` (`ChainPlan.Of`)

A cloak is held at the throat, lies on the shoulders and hangs free from there. It is a **Garment** that swings, on **Linked Chains** ([swinging-chains.md](swinging-chains.md)) with bones of its own, and it keeps off the body with [shapes](swinging-chains.md#shapes-to-bump-against).

## What a game does

```csharp
CloakBundle cloak = new CloakGenerator().Generate(new CloakRecipe(new HumanMeshRecipe(person, look), Cloak.Traveller), context);
var driver = new GaitDriver(cloak.Skeleton, human.Gait);
var hangs = new SwingingChains(cloak.Skeleton, cloak.Names, ChainPlan.Of(cloak), seed);

// Each Frame, last of all; the person's own mesh takes its own bones, which are the first.
hangs.Apply(driver.Pose, gravity, wind, seconds);
body.SetPose(driver.Pose.Bones[..human.Skeleton.Bones.Length]);
cloth.SetPose(driver.Pose.Bones);
```

A game sets length, flare, folds, colours and where the strips hang (`Cloak`). Unlike uses: the traveller's to the knee, open over the right arm; a short cape, open alike on both sides (`CloakTests`).

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| A Generator of its own | It takes the person and what they wear, and gives a mesh, a Skeleton and capsules. The person's mesh and bones stay as they are | Who wears none pays nothing, and the bones of a person are Gameplay Output |
| Laid over what is there | From the neck outwards in every direction, over whatever lies there and never back in; from below the shoulders freely down | It fits every body and all clothes beneath, without a list or typed numbers |
| Capsules | Measured from the same clothes: a trunk, one between the legs as deep as the skirt, thighs, calves and arms: eight | The skirt fills the gap between two thighs, and a cloak would sink into it |
| Seven strips of five bones | Not evenly spread: one hangs where each elbow swings back | Between two strips cloth is tested against nothing. Evenly spread, the left sleeve came through at every step |
| One capsule for an arm | From the shoulder to 0.8 of the forearm, 2 cm thicker below | An arm that swings back is nearly straight. Ending at mid-forearm the hand came through, reaching to the hand the elbow did |
| Open over the right arm | The right edge hangs at 1.5 radians from the back | A raised torch arm comes out through the opening. A hole is worse than an open side |
| Front edges | 1.6 times as heavy, as by a braid, and pulled back a little all the way down | Without it an edge thrown behind the arm in a sharp turn stayed there |
| 3.5 cm of room, `Slack` 0.2 | Between cloth and capsules; how much closer strips may come | With 1.5 cm the hem got 2 cm in; with a `Slack` of 0.5 a cloak fell together to half its width |

**In the sample** the cloak takes half of the wind, as the banner does. A Scripted Run leaves it off with `--cloak off`.

## Cost

About 160 exact tests a step at most and 180 to 190 comparisons of boxes, for 35 joints and 8 shapes (counted, 2026-12-30). What that is in time: not measured yet. The mesh has 5,700 triangles near by, then 1,800, 600 and 200. Making it takes 1.5 to 2 s of a worker, most of it for the person's mesh, which it makes a second time to measure it.

## Known limits

- **Folds begin at the waist.** On the photographs they begin right below the shoulders and are deeper.
- **One plain colour,** no weave. Wool comes with the clothes beneath.
- **In quarter turns at a run** the hem's front corner gets up to 1.8 cm into the thigh for a few Frames.
- **It goes through walls,** and the ground if it is long enough.
- **Nothing lies on an arm that lifts it:** cloth can't be thrown over an arm or a shoulder.
- **Sitting and riding** haven't been tried.

## Tests

`CloakTests` (`Slow`): the real sleeves against the real cloth, on a broad man who walks and runs and on a slim woman in a short cape: nothing comes out. `ChainShapesTests`: the traveller's cloak with the wind behind at 60 and 30 Frames a second, in quarter turns, turning right about and standing in wind stays out of the body by its capsules, and without them it doesn't.
