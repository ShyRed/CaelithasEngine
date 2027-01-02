# Body States

Status: built (`BodyStates`, `GaitDriver.GoOnFrom`, M4 slice B8 piece 4, [plan](../plans/m4-people-clips.md)) · Package: `CaelithasEngine.Animation` · Part of [animation.md](animation.md)

What a whole body does, one thing at a time: go by its gait, fall, land, sit, stand open as a door does. A [Pose Layer](animation.md#clips-and-layers-as-built) moves an arm over that; a state has all of the body, hips and legs too.

```csharp
var states = new BodyStates<Walker>(human.Skeleton, human.Names);
var goes = states.Add("goes");                                    // no clip: the pose is the gait's
var falls = states.Add("falls", fall);
var lands = states.Add("lands", land, standsOnGround: true);
goes.To(falls, static (in Walker now) => !now.IsGrounded, fade: 0.15);
falls.To(lands, static (in Walker now) => now.IsGrounded, fade: 0.2);
lands.To(goes);                                                   // once its clip has ended
```

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Rules | Static lambdas over a struct of the game's own | No names looked up, nothing allocated, and the engine knows no rule of a game |
| Without rules | `Go` changes the state from outside | A server's word, a cut scene, a game with a machine of its own |
| A state without a clip | Takes the pose it is given and leaves it as it is, to the bit | A gait, or anything a game makes, is a state like any other |
| A pose worked out each Frame | `AddPosed`, for who slides or swims ([slides-and-swimming.md](slides-and-swimming.md)) or whatever a game works out. `TakesPose` is false then, and whoever makes the pose writes all of it before `Apply` | A gait goes on by itself from the pose there is; this is a whole pose from elsewhere, which a change has to lead into |
| Changes | The new movement at once, and over it what is left of the way from the old one (inertialization) | One movement is worked out at a time, and two that don't fit are never mixed |
| Feet | Go over as places, the leg bent after them | Turned joint by joint, a foot that lands would go through the ground |
| Height | What the game has in the air and the gait on the ground differs; the body goes on from where it was | A landing at 3 m/s would jump by 5 cm |
| Way ahead | Not carried over | Both states move with the game's body |
| A loop | Begins where its feet are most like the body's, as seen from its hips | The less there is to go over, the less feet slide |
| `Play` | A clip once with the whole body, over the state it is in; a change of state ends it | Somebody who bows and falls while doing it falls |

## Back to the gait

A gait remembers where its feet stand. After a fall that is metres behind, so whoever goes back to it says so: `driver.GoOnFrom(driver.Pose)` in the Frame in which `HasChanged` and `TakesPose` hold. Feet near the ground stay where they are, and a body that moves goes on in the middle of the stride whose feet are most like its own, not with a first step from standing. A body that stands puts its feet side by side at once, unless it is told to leave them for a while (`stays`): somebody who comes up from a landing would lift a foot out of a crouch.

## Order in a Frame

States' `Advance`, the gait if the pose is taken from it, or else `Pose.PutAt`; states' `Apply`; then layers, `Reach` and what swings. `Apply` puts the feet of a state that stands on the real ground itself (`FeetOnGround`), as that has to go over, too.

## Limits

- One state at a time. What moves by itself beside it, such as an arm, is a layer.
- `Clip.From` fits turns and hips to a body, not its feet: one whose legs differ much from the recorded person's stands some centimetres off a level floor in a clip.
- No clips for starts, stops and turns, and no search for the best one yet ([plan](../plans/m4-people-clips.md)).
- States aren't replicated. They follow from what is: on the ground or not, a **Seat**, a **Montage**.
