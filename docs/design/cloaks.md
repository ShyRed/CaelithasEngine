# Cloaks

Status: built; a traveller in the sample wears one, of wool (M4 slice B12, second part) · Packages: `CaelithasEngine.Procedural` (`Humans/`: `Cloak`, `CloakGenerator`), `CaelithasEngine.Animation` (`ChainPlan.Of`)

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
| Capsules | Measured from the same clothes: a trunk, one between the legs as deep as the skirt, thighs, calves, upper arms and forearms: ten | The skirt fills the gap between two thighs, and a cloak would sink into it |
| The trunk's capsule on the chest | Not on the lowest bone of the back | The strips hang on the chest. On a recorded run the back twists, and the capsule stayed behind: the top of a strip was 1.4 cm inside it, on a third of the Frames |
| Seven strips of five bones | Not evenly spread: one hangs where each elbow swings back | Between two strips cloth is tested against nothing. Evenly spread, the left sleeve came through at every step |
| Two capsules for an arm | 2 cm thicker at the elbow; the upper one as wide as 97 % of what hangs on it | A runner's arm is bent. One straight capsule went on past the elbow and threw the cloth up behind the back. At 90 % the edge of a hood's cape came out behind the shoulder at a run in wind |
| Where it begins to hang | 8 cm above the shoulder joint behind and before an arm, 3 cm above it beside it | An arm that swings sweeps through what lies below its joint. All at the joint, elbows came through; all 8 cm above, the cloth slid off the shoulders |
| Spare cloth (`ChainPlan.Fullness`) | Strips may go 15 % farther apart than at rest | Folds are width that doesn't show, and they open when an elbow pushes. Cut flat, the cloth was taut over the left elbow of a runner, which came out by 3 cm at every stride; the right side is open and gives |
| Open over the right arm | The right edge hangs at 1.5 radians from the back | A raised torch arm comes out through the opening. A hole is worse than an open side |
| Folds are valleys | Each a narrow valley between broad panels, with a place, a beginning, a depth and a slant of its own. How deep, how many, from where and how wide is the cloth's setting (`Folds`, `FoldCount`, `FoldsFrom`, `FoldWidth`) | So they are in photographs of heavy cloth cut full: they begin right below the shoulders at uneven heights and widen evenly to the hem. A sum of waves that grew from the waist looked like a curtain |
| Coarse levels | Normals by their quads (`Sheet.HasQuadNormals`), and the third level late: at Low from about 6.5 m, farther than a camera stands behind its player | Normals from inside a fold that a coarse quad cuts across looked away from the eye: pale lines, most of all at Low. The third level has three columns a fold, which leaves little of one |
| Its texture lies as it is cut | From a flat part of a ring, in tiles as large as on the clothes (`HumanMeshGenerator.TileMetres`) | Threads that ran round a narrow collar and a wide hem were squeezed on the shoulders and looked wrinkled |
| Front edges | 1.6 times as heavy, as by a braid, and pulled back a little all the way down | Without it an edge thrown behind the arm in a sharp turn stayed there |
| 3.5 cm of room, `Slack` 0.2 | Between cloth and capsules; how much closer strips may come | With 1.5 cm the hem got 2 cm in; with a `Slack` of 0.5 a cloak fell together to half its width |

**In the sample** it is of the same wool as the clothes beneath (`MaterialTemplate.Wool`), and both share its textures on the GPU. It takes half of the wind, as the banner does. A Scripted Run leaves it off with `--cloak off`.

## Cost

About 190 exact tests a step at most and 230 to 260 comparisons of boxes, for 35 joints and 10 shapes (counted, 2026-12-30). In time, before it had narrow folds and wool, on somebody who stands in the meadow in the wind, 3 m from the camera, on an AMD integrated GPU (RDNA 2) at Low, 1280 × 720, with and without it by turns, three rounds of 8 s in one launch [M, 2026-12-31]: −0.25, −0.42 and −0.04 ms of a GPU Frame of 25 ms, −0.09, −0.12 and +0.03 ms of the main thread. So it costs less than these scatter; it hides about as much grass as it takes to draw. Its chains take 0.43 µs a joint and step on one core of the desktop (`Animation.ChainJointOnShapes`, 25 joints and 6 shapes), so about 0.03 ms a Frame at 60 a second for 35 joints [calc]. Not measured: somebody who runs, and more than one cloak. The mesh has 6,400 triangles near by, then 2,200, 700 and 200: narrow folds take more columns. **Folds and wool** haven't been timed, as they are too little to show there: from 3 m Low draws the second level, 2,200 triangles in place of 600 before, and the cloak covers 28,700 of 921,600 pixels (counted), so about 7,200 are shaded at half the Render Scale. Three textures on those are at most about 0.03 ms on that GPU, reading each of them 8 times over at a slant [calc]; the cloak as a whole scatters by 0.4. Making it takes 1.5 to 2 s of a worker, most of it for the person's mesh, which it makes a second time to measure it.

## Known limits

- **Folds are part of its shape at rest.** They swing with the chains, but none comes or goes as the cloth moves.
- **Pale edges on steep folds** where they are seen at a slant: wool mirrors some 9 % of the sky there, and only 2 % seen straight on [calc]. Without ambient occlusion, as at Low, they show inside the cloak too.
- **It goes through walls,** and the ground if it is long enough, unless it is told of them ([things beside the body](swinging-chains.md#things-beside-the-body)).
- **Nothing lies on an arm that lifts it:** cloth can't be thrown over an arm or a shoulder.
- **Riding** hasn't been tried. On a bench it lies on the plank and the ground behind it, once it is told of both.

## Tests

`CloakTests` (`Slow`): the real clothes against the real cloth, by the recorded strides at 1.4, 2.2, 3.0 and 3.5 m/s: on a broad man, on a slim woman in a short cape, over a hood, with elbows held back, ahead or up with a torch, and on a runner in a headwind. Nothing comes out, and shoulders and arms stay covered. `ChainShapesTests`: the traveller's cloak with the wind behind at 60 and 30 Frames a second, in quarter turns at 60 and 90, turning right about and standing in wind stays out of the body by its capsules, and without them it doesn't.
