# Standing

Status: built (2026-12-31), the guard by the ruined tower in the sample · Package: `CaelithasEngine.Animation` · Code: `RestPlan`, `RestMovements`, `RestBreath`, `RestWeight`; the sample's `TowerGuard`

What a body does that stays where it is: it breathes, shifts its weight from leg to leg, looks round now and then, and at whoever comes near. All of it is a `RestPlan` laid over the pose that a gait leaves, as the hinds' ears and tails are ([herds.md](herds.md)). Breath and weight are optional parts of it: a hind's plan has neither, and nothing changes for her.

```csharp
var plan = new RestPlan { Breath = new RestBreath(), Weight = new RestWeight { Every = (18, 50) }, Movements = [new([HumanoidBones.Neck], glances, Every: (5, 14)) { Hold = (1, 3) }] };
var rest = new RestMovements(guard.Skeleton, guard.Names, plan, seed);
// Each Frame:
gait.Advance(ground, new CreatureMotion(place, heading, Speed: 0, LookAt: visitor), seconds);
var often = visitor is null ? 1 : 0;
rest.Stand(gait.Pose, seconds, often);     // the breath and the weight, before anything reaches for something
rest.Apply(gait.Pose, seconds, often);     // the glances
```

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| In code, not from a clip | Numbers and a Seed | It fits every body, never repeats, and two guards never move alike |
| Feet | The gait's, on any ground | Nothing slides. `RestWeight.Feet` sets them further apart for a body that never walks |
| The weight | The hips go to one side and tilt; the leg that carries is straight, the other bends; back and neck lean against it | That is what one sees of a standing person from afar |
| Upright | The hips come up until the leg that carries is as straight as at rest | A gait stops with bent knees, by 35 degrees on a slope of 17% |
| A call of its own | `Stand` comes right after the gait, before a `Reach`; `Apply` with the movements after it | It moves hips and chest, and would pull a hand off what it holds |
| Not a layer | `PoseLayers` refuses body and legs, and stays so | Whoever moves hips has to bend the legs again under feet that stay |
| A breath | The chest turns back about its lowest joint by a few millimetres, the shoulders rise, neck and arms turn back again | The head doesn't nod |
| Somebody comes | `often: 0`: the weight goes onto both legs, `Stop` breaks a glance off and none begins, and the gait's `LookAt` turns the head | One looks up straight, not from one hip |
| A walk | `IsStanding = false`: within half a second the hips are the gait's again | So a traveller can take the same plan, and stands about once they stop |

## Where the numbers come from

| Number | Measured on people | Default |
| --- | --- | --- |
| Breaths a minute | 14.6 ± 3.7 lying, 15.4 ± 3.6 sitting ([Kaneko and Horie 2012](https://pubmed.ncbi.nlm.nih.gov/22348414/)) | 15 |
| How far the chest rises | 3 to 5 mm up and forward ([Chest wall motion during tidal breathing, 1997](https://journals.physiology.org/doi/full/10.1152/jappl.1997.83.5.1531)) | 4 mm |
| Shifts of the weight to a side | Every 199 ± 148 s, by 22 ± 38 mm; smaller fidgets every 49 ± 16 s ([Duarte and Zatsiorsky 1999](https://doi.org/10.1123/mcj.3.1.12)) | Every 18 to 50 s, the hips by 19 to 32 mm |
| Sway between them, tilt of the hips | – | 3 to 5 mm, 3 degrees, set by eye |

Shifts come more often than on people: who passes a guard sees them for half a minute, and would see a statue. A game that wants the measured rate sets `Every`. Only abstracts and excerpts of these papers were read.

## Tests

`RestMovementsTests`, on a guard, a small restless person and stone walkers on two and six legs on a hill: feet that never move, hips over both sides as often as planned, no jerk, a level head, both legs once somebody comes, the gait's hips for a walk; and the breath's rate and height.

## Limits

- Weight on legs of two bones only, for now: a deer, whose legs have three, stands by its gait.
- Eyes don't lead the head; nobody wears an open face yet.
- The feet stay for good: nobody takes a small step to ease a leg.
