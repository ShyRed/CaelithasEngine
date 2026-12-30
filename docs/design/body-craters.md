# Craters of a body

Status: built on the ground (W3c, first part) · Package: `CaelithasEngine.Procedural` (`Landforms`, `CraterShape`; internal `CraterField`, `CraterGround`) · Split out of [body-landforms.md](body-landforms.md), whose rules hold here

## What a game sets

`Landforms.ResurfacingAge`, in millions of years, says how many craters there are and how worn. `Landforms.Craters` (`CraterShape`) sets their amount, wear and sizes, and a pin of kind `Crater` places one. [Numbers](../research/craters.md). The [planet screen](body-screen.md) has rows for the age, number, wear and roughness, and the sample shows them on [Grey Moon](sample-worlds.md#planets-in-the-players-menu).

| Decision | Why |
| --- | --- |
| One number to begin with: how long the ground has kept its craters | It gives the counts of the Moon's plains and highlands, how worn craters are, and which are gone |
| Every crater that could ever have fallen has its own number, width and age (`CraterField`). It is there if the ground is older than it and it hasn't worn away | Older ground has the same craters and more of them. No cap on their number is needed: they last as long as their size does, and two published measures of that agree |
| None is listed. Those of each doubling of width lie in cubes of space around the body, thrown onto it | There are billions on a moon. So there are no seams, and any part can be asked for by itself |
| A younger one clears away what older ones of its size and smaller made; on a much larger one it only lies | Then nothing asks how high the ground stood when one fell, and the order they are found in doesn't matter |
| They stand on the ground alone, not in the coarse map | Only rain, rivers and a sea read the map. Another shape bakes nothing again, but on a body so small that its hills have to make room for its largest craters. So a body with a sea or rain has none for now, and its check says so (`BodyConstraint.Landforms`): rivers would run through them, and water would stand on slopes |
| Each thread keeps the lists of small blocks of ground it used last (`CraterGround`), two rows of 16 a level | A place then looks at the few craters near it. The lists save time and change nothing. All threads of the game together keep some 14 MiB; eight rows took 50 |
| A grid shows none narrower than three of its steps, all from six on, and no rim sharper than it can hold. The level things are placed on shows all as they are | As for steep volcanoes: else rims show as teeth |
| Air fills them with dust and stops the smallest | An old world with air has flat, low ones, a bare one keeps its bowls |

## Large ones: terraces, bays and peaks

From some 20 km on the Moon, and from smaller ones where gravity is stronger, a young crater's wall has slid down in blocks. It comes in slowly up to 60 km and goes with age as the rest does.

| Decision | Why |
| --- | --- |
| Two to four steps on the wall, each a tread and a face, taller towards the rim | As in Copernicus. More make a staircase |
| The noise that bends the rim shifts them along the wall and leaves stretches without any; a finer one adds a little | Without a shift they ran round as rings, like the seats of a stadium. With the finer one alone they wound like worms |
| The rim runs in and out by up to a tenth of the way to it | Real ones have bays and capes where blocks have gone |
| The peak is a massif, held up in the middle, with crests where the lower of two noises changes from one to the other | One smooth cone looked like a swelling. Ridges where one noise passes 0 close into loops: the hills stood in a ring around nothing |
| They melt away before the grid is too coarse for a step's face, and the peaks into one | Else the sunlit wall showed rows of dots from afar |
| Slumped blocks and hummocks lie on all of it (`CraterShape.Roughness`, `CraterRoughness`): ridges of eight sizes, 5 km to 85 m on the Moon, most on the peaks, then the wall, in patches on the floor | In photographs every slope of Copernicus is broken. Smooth ones looked like dough from 20 km and nearer |
| On a coarse grid ridges are rounder, and none begins on fewer than four steps | Else lit slopes looked like combs from afar |
| Each size wears at its own pace, the small ones first | An old crater turns smooth by itself, so a game sets the age and not a look |
| All large craters over a place share the eight noises, asked for at once (`EightNoises`) | One lookup, however many lie over each other |
| Their sum has a soft limit, and no place is rougher than the roughest part | Bounds have to hold for all: eight worst cases together would be kilometres that never occur |
| Only a place within 1.8 ways to the rim of such a crater asks for the noises | All other ground pays nothing |
| In rough large craters a Surface Chunk may take 1.9 times plain ground, over such a moon 1.75; elsewhere 1.5 | The look costs that much, and a moon has no plants or rivers. Rim and peaks still miss the bar for landings ([numbers](../plans/worlds-results-craters.md#time-and-a-bar-that-rim-and-peaks-miss)) |

## What the ground says of itself

- **Bounds** look one by one at craters as wide as the Node or wider, and leave room for all narrower ones. Air-tight in 14 million sampled heights on bodies of 300 and 1,737 km, and 8 to 10 times as wide as what is there.
- **The Level Error** (`CraterGround.ErrorOn`) is the deepest crater a grid doesn't show, or the rim that lies between two of its points. It is put together with the hills' as the root of both squares, as both are seldom missed most at one place. It never says less than 2 mm: a young rim is sharper than any grid, and points some cm apart miss it by about one.
- **`ISurface.FitsGrid`** is true, so Low draws such ground with all its points ([terrain-morph.md](terrain-morph.md)).

- **Cost** ([results](../plans/worlds-results-craters.md)): without rough large ones a Surface Chunk takes 1.2 to 1.5 times that of plain ground on the oldest ground, 1.5 being the bar for the mean of a level. A moon's whole Frame at Low takes 1.8 to 1.9 ms more on an AMD integrated GPU (RDNA 2).

## Hills between them

Craters alone leave the ground between them level, so a moon needs hills too. They are the body's own, by `BodyRecipe.Relief`: the heights of a body don't shrink with it, so at 1 a body as small as the Moon has hills that hide its craters. With 0.3 to 0.5 slopes are the Moon's ([results](../plans/worlds-results-craters.md)).

## Next

Large ones in the coarse map, for bodies with rain or a sea.

## Limits

- **Basins over 200 km** have no ring in place of their peak yet.
- **None is narrower than 25 m,** so the ground is smooth at eye height. Smaller ones and stones are the ground's material and Scatter.
- **From orbit** a grid shows none narrower than three of its steps, but all hills, so those show more there than they should.
- **Rays, bright spots and dark plains** are W3d's. With the sun high the Moon shows nothing else.
- **Small craters lie evenly,** not in clusters around large young ones.
