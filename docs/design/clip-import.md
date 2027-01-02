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
| `bones` | A bone map by name: `vrm`, `unreal`, `mixamo`, `tospine`, `biovision`, or `same` for a file whose bones have our names, with `_` for a space. Without it the one that fits the most bones |
| `body` | Who moves, if it isn't a person: which bone is the `hips`, and the `legs`, each by its bones from the hip to the foot, a left and a right one first. `low`: how far a foot that stands may be above where it lies, in hip heights, 0.055 without it; a traced one stands exactly, so the horse has 0.002 |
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
| A body that is no person brings its stance along | How the legs of whoever was recorded stand goes into the clip (`ClipFile.Stance`); every other bone turns from how it lies at rest. A person's clip has none and is the same bytes as before | People agree on a stance, animals don't. So a hind, whose legs are longer below and bent otherwise, takes the horse's steps with her own neck and back |
| No lengths | Places in hip heights | One clip for tall and short |
| Who lies | Hips that face more than 50 degrees down or up have no facing: they go the way the head points, or the feet of who lies on their back | A swimmer's hips sway about level and would turn round with each stroke |
| Way of the root | Hips and facing evened out: over the whole of a loop, over half a second otherwise | The gait or the game moves the body; the clip says only how it sways about that |
| On the spot | The ground's speed is read off the lowest foot | Many libraries keep the body in place |
| Footfalls | A foot stands where ankle or toes are low **and** nearly still over the ground, against the body's speed | By height alone the first recording failed: real feet float and slide by some millimetres |
| Same bytes everywhere | Doubles and `DetMath` only, checked by the analyzer | `Cook --check` compares hashes between machines; `Quaternion.Slerp` and the C runtime's `sin` differ |
| Turns | 16 bits a number, 8 bytes a bone and key, 30 keys a second; 90 for a body that is no person, whose footfalls are also looked for four times as closely | A stride of 22 bones is about 6 KB [calc]; a finger's width off at arm's length would be 1,000 times coarser |
| Strangers' files | Every count is checked against the bytes there are before anything is allocated; damage gives a reason | Nightly fuzz target `bvh`, and `glb` for the other |

**It plays from any key and carries its way, speed, turning, footfalls and tags,** so a search over many clips can come later without another format. What a gait does with them is piece 3's.

## In the sample

`people/walk.clips` and `people/run.clips`: one stride each of somebody who walks at 1.39 and runs at 3.19 m/s at their own easy pace, from Riglet and others 2024 (CC0). The traveller goes by them ([sample-player.md](sample-player.md#from-behind)). The data set is markers and segment axes in C3D, turned into `.glb` by a tool outside the repository. The knuckles in it are set on the data set's own axes of the hand, as it has no finger joints: 9 cm from the wrist and 2.2 cm apart, which only the direction of matters. Where the palms then face is where the markers on wrist and hand have them, to within 5 degrees: inward and a little back, as with the 30 people of the set on average (0.27 to 0.41 back of a direction of length 1 as they walk) [M].

`people/jump.clips`: a push off the ground, a fall and a hard landing, from Quaternius' Universal Animation Library (CC0). Of the library's file only the skeleton and these three movements are here.

`people/swim.clips`: a stroke of breaststroke and treading water, from the same library. Both are made about the water's surface, but what is cooked counts from the lowest foot, so who plays them says how deep the hips are (`SwimPlan`).

`animals/horse-walk.clips`, `horse-trot.clips` and `horse-canter.clips`: one stride each of a horse, traced by us from plates 574, 596 and 615 of Eadweard Muybridge's *Animal Locomotion* (1887, public domain) with tools outside the repository, and solved for the bones of `AnimalPlan.BlackForestHorse`. What is not on the plates:

- **Times are set** from published strides ([horse-and-riding.md](../research/horse-and-riding.md)), as the plates don't say theirs: 1.15, 0.68 and 0.59 s, so 1.3, 3.3 and 4.3 m/s for a horse of 1.5 m.
- **The trot is shortened.** On the plate a fast one goes 2.7 of its heights a stride; its angles are scaled down to 1.5.
- **Roll, turn and sway** of the pelvis are usual sizes, not traced [A], and the head's nod in the walk is that of a filmed horse, as Hansel on the plate lowers his by 16 cm once.
- **The walk has four even beats.** Hansel on the plate lands a fore hoof 0.41 of a stride after the hind one of its side, so nearly two at once, crosswise as in a trot, and steps onto it. Horses do so after a quarter: his forelegs, and what the withers do, come that much sooner here.
- **A leg is set on its hoof last.** Each joint smoothed by itself, a hoof that stands crept by up to 6 cm; the driver holds it still, and pulled open a knee that already folded.
- **Still off:** in the walk the hock's angle is 10 to 13 degrees too small. Most of that is in the stifle, which the thigh hides: with hip and stifle set higher, hock to hoof stay where they are, the walk is half as far off, but the trot 22 degrees instead of 12. In the trot the tips of fore hooves lift by 8 cm, those of hind ones by 19.

## Licences

`Cook` refuses a source whose Provenance entry names no licence. CC BY asks whoever passes a clip on, changed or not, to name author and licence and to say that it was changed: cooking is a change, so its entry has `"modified": true`.

## Known limits

- **Whose feet they are has to be said** for a body that is no person (`body`). Which leg is a left one isn't guessed from bones.
- **A loop's length is rounded to whole keys** once it is a `Clip`: at most 2 % off for a stride. Played by the stride it doesn't matter.
- **Up is +Y.** A file with another axis up is refused with that reason.
- **Fingers** come only from files that have them. Knuckles with nothing behind them say where a palm faces and don't enter the clip. Without knuckles a hand goes on straight from the arm, and its palm is taken to face down with the arm held out: give a recording knuckles if its people stood otherwise.
- **A model's own rest** must be a stance: some exporters write the first moment of a movement instead. `rest` helps.
