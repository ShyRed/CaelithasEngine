# Clay vessels

Status: jugs, bowls and pots built (2026-12-30), a jug by the tower's fire in the sample · Package: `CaelithasEngine.Procedural` (`Vessels/`) · Code: `VesselRecipe`, `VesselGenerator`; the sample's `HomeTowerPlace.Vessel`

What a potter turns on a wheel: a jug, a bowl, a storage pot. A game gives the outer line, the wall, handles and colours; `VesselRecipe.Jug` and `Bowl` are starting points.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Form | A line of heights and radii that flows, as a potter draws it; handles that leave the wall, rise and come back | One Recipe for everything turned |
| Made with | The [shape tools](shapes.md): a Loft for the body, one for each handle, and the hollow cut out last, a wall's thickness inside | Handles flow into the wall, and what reaches inside goes with the hollow |
| A real hollow | One sees into it, and it weighs what its wall weighs, 1,900 kg/m³ | A lid of black would show from above |
| Uneven | The finished mesh is moved by a slow noise and pushed in at one place; both sides of the wall go alike. Noise in the Shape itself would make the wall thick and thin | No old jug is truly round, and none stands on a crooked foot: nothing moves where it stands |
| Colour | Vertex colours for what is larger than a few millimetres, clay and a pale bloom, times one map for the rest | Any clay without a map of its own |
| The map | `MaterialTemplate.Clay`, by box coordinates: lines from the wheel run round the vessel from every side | No seams, and no coordinates to unwrap |
| Collider | One convex hull, exact, so a hand can't reach in | Nothing lies in a vessel yet |

## The look

From the Reference Set `objects/jug` in the reference library, two jugs above all: the form of 1915.305 (a ring foot, widest low down, a narrow neck, a handle above the rim, a dent) and the clay of 1977.180.

| | Photograph | Ours, High |
| --- | --- | --- |
| Clay, red : green : blue | 2.8 : 1 : 0.4 | 2.8 : 1 : 0.5 |
| Pale bloom | 2.0 : 1 : 0.6 | 2.1 : 1 : 0.6 |
| Brightness within 8 mm varies by | 11 to 22% | 7 to 11% |

Evenly spread specks met the last number and looked like a trout. What varies on a real jug is a pale skin, worn off in ragged patches of every size, more in some places than in others.

## Arrival

One rung, as [wood](wood.md): a jug takes about a second of a worker. It appears once its mesh and map are there.

## Tests

`VesselGeneratorTests`: a jug, a bowl and a pot with two handles are closed at every level, hollow and level on the ground, with pinned mass and hull; a dent leaves the wall as thick as it was. `HomeTowerTests`: the sample's jug touches no stone.

## Limits

- No glaze, no painting, no scratched ornament, no spout.
- Nothing can be put into one or poured out, and none breaks.
- At Low, without ambient occlusion, a foot hardly darkens the ground.
