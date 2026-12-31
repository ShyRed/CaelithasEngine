# Clip import

Status: built (M4 slice B8, piece 1 of [people by clips](../plans/m4-people-clips.md)) · Tool: `tools/CaelithasEngine.Cook` (`CaelithasEngine.Cook.Clips`; not shipped), format: `ClipFile` in `CaelithasEngine.Core`, fitting: `Clip.From` in `CaelithasEngine.Animation`

How movements that others recorded or animated become Clips a game can play on any body. [asset-cook.md](asset-cook.md) has `Cook` itself, [animation.md](animation.md) what plays a Clip.

## What a game writes

Beside `library.glb` or `walk.bvh`, a file `people/moves.clips`:

```json
{
  "source": "library.glb",
  "clips": {
    "walk": { "movement": "Walk_Loop", "loop": true, "tags": ["ground"] },
    "wave": { "movement": "Wave", "start": 0.4, "end": 1.9 }
  }
}
```

It cooks into `people/moves.walk.clip` and `people/moves.wave.clip`. Then, once for each body:

```csharp
if (ClipFile.TryRead(bytes, out var file, out var problem))
{
    layers.Add(HumanoidBones.RightUpperArm, HumanoidBones.RightLowerArm).Play(Clip.From(file, "wave", person.Skeleton, person.Names));
}
```

| Field | Meaning |
| --- | --- |
| `source` | A `.glb` with animations, or a `.bvh` |
| `bones` | A bone map by name: `vrm`, `unreal`, `mixamo`, `tospine`, `biovision`. Without it the one that fits the most bones |
| `boneMap` | A game's own: for each of our names the file's, such as `"hips": "Bip01"` |
| `rest` | Another file with the same bones in whose first moment the body stands, for a recording whose own rest is no stance |
| `scale` | Metres in one of the file's units. Without it 1, or 0.01 where the hips would be more than 10 m up |
| `movement`, `start`, `end`, `tags` | Of each clip: which movement, from and to which second, words to look it up by |
| `loop` | It begins again at its end. What is left between the two is spread over it; more than 50 degrees at a bone is refused |
| `stride` | Looks for the best single stride between start and end and makes a loop of it |
| `speed` | Metres a second, for a walk on the spot whose own feet don't tell |

## Decisions

| Topic | Decision | Why |
| --- | --- | --- |
| Which files | `.glb` and `.bvh`. FBX goes through Blender first | glTF is what tools export, BVH what recordings are passed on in; FBX needs a closed SDK |
| A list beside the file | `.clips`, read by the `clip` importer; the file of movements is its dependency and cooks into nothing itself | One file holds dozens of movements and a figure for show; a Pack gets only what is asked for |
| One stance | Every bone's turn is from a stance with arms held out (`HumanoidStance`), in the body's own axes. The way a bone points at rest is turned onto it at both ends, by one rule (`HumanoidStance.TurnsFrom`) | Files disagree on rest, on bones' own axes and on names. So any file fits any body, and nothing is worked out for pairs |
| A bone goes on from the one it hangs on | From where that has been turned to, then the shortest way | Each by itself, the shortest way, a forearm that is bent at rest rolled about its own length: 14 degrees on our bodies, 22 on somebody recorded with bent elbows [M] |
| Palms by the knuckles | Index and middle finger's first joints say where a palm faces at rest. The forearm goes half of that way with its hand | No direction of an arm tells it. Taken as "down when the arm is out", the sample's palms were 40 and 54 degrees too far ahead in a walk [M] |
| No lengths | Places in hip heights | One clip for tall and short |
| Way of the root | Hips and facing evened out: over the whole of a loop, over half a second otherwise | The gait or the game moves the body; the clip says only how it sways about that |
| On the spot | The ground's speed is read off the lowest foot | Many libraries keep the body in place |
| Footfalls | A foot stands where ankle or toes are low **and** nearly still over the ground, against the body's speed | By height alone the first recording failed: real feet float and slide by some millimetres |
| Same bytes everywhere | Doubles and `DetMath` only, checked by the analyzer | `Cook --check` compares hashes between machines; `Quaternion.Slerp` and the C runtime's `sin` differ |
| Turns | 16 bits a number, 8 bytes a bone and key, 30 keys a second | A stride of 22 bones is about 6 KB [calc]; a finger's width off at arm's length would be 1,000 times coarser |
| Strangers' files | Every count is checked against the bytes there are before anything is allocated; damage gives a reason | Nightly fuzz target `bvh`, and `glb` for the other |

**It plays from any key and carries its way, speed, turning, footfalls and tags,** so a search over many clips can come later without another format. What a gait does with them is piece 3's.

## In the sample

`people/walk.clips` and `people/run.clips`: one stride each of somebody who walks at 1.39 and runs at 3.19 m/s at their own easy pace, from Riglet and others 2024 (CC0). The traveller goes by them ([sample-player.md](sample-player.md#from-behind)). The data set is markers and segment axes in C3D, turned into `.glb` by a tool outside the repository. The knuckles in it are set on the data set's own axes of the hand, as it has no finger joints: 9 cm from the wrist and 2.2 cm apart, which only the direction of matters. Where the palms then face is where the markers on wrist and hand have them, to within 5 degrees: inward and a little back, as with the 30 people of the set on average (0.27 to 0.41 back of a direction of length 1 as they walk) [M].

`people/jump.clips`: a push off the ground, a fall and a hard landing, from Quaternius' Universal Animation Library (CC0). Of the library's file only the skeleton and these three movements are here.

## Licences

`Cook` refuses a source whose Provenance entry names no licence. CC BY asks whoever passes a clip on, changed or not, to name author and licence and to say that it was changed: cooking is a change, so its entry has `"modified": true`.

## Known limits

- **Feet are found for people only,** by the names of the two feet. Another body's clip has no footfalls.
- **A loop's length is rounded to whole keys** once it is a `Clip`: at most 2 % off for a stride. Played by the stride it doesn't matter.
- **Up is +Y.** A file with another axis up is refused with that reason.
- **Fingers** come only from files that have them. Knuckles with nothing behind them say where a palm faces and don't enter the clip. Without knuckles a hand goes on straight from the arm, and its palm is taken to face down with the arm held out: give a recording knuckles if its people stood otherwise.
- **A model's own rest** must be a stance: some exporters write the first moment of a movement instead. `rest` helps.
