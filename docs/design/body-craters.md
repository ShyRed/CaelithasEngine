# Craters of a body

Status: built on the ground (W3c, first part) · Package: `CaelithasEngine.Procedural` (`Landforms`, `CraterShape`; internal `CraterField`, `CraterGround`) · Split out of [body-landforms.md](body-landforms.md), whose rules hold here

## What a game sets

`Landforms.ResurfacingAge`, in millions of years, says how many craters there are and how worn. `Landforms.Craters` (`CraterShape`) sets their amount, wear and sizes, and a pin of kind `Crater` places one. [Numbers](../research/craters.md).

| Decision | Why |
| --- | --- |
| One number to begin with: how long the ground has kept its craters | It gives the counts of the Moon's plains and highlands, how worn craters are, and which are gone |
| Every crater that could ever have fallen has its own number, width and age (`CraterField`). It is there if the ground is older than it and it hasn't worn away | Older ground has the same craters and more of them. No cap on their number is needed: they last as long as their size does, and two published measures of that agree |
| None is listed. Those of each doubling of width lie in cubes of space around the body, thrown onto it | There are billions on a moon. So there are no seams, and any part can be asked for by itself |
| A younger one clears away what older ones of its size and smaller made; on a much larger one it only lies | Then nothing asks how high the ground stood when one fell, and the order they are found in doesn't matter |
| They stand on the ground alone, not in the coarse map | Only rain, rivers and a sea read the map. Another shape bakes nothing again. So a body with a sea or rain has none for now, and its check says so (`BodyConstraint.Landforms`): rivers would run through them, and water would stand on slopes |
| Each thread keeps the lists of small blocks of ground it used last (`CraterGround`) | A place then looks at the few craters near it. The lists save time and change nothing |
| A grid shows none narrower than three of its steps, all from six on, and no rim sharper than it can hold. The level things are placed on shows all as they are | As for steep volcanoes: else rims show as teeth |
| Air fills them with dust and stops the smallest | An old world with air has flat, low ones, a bare one keeps its bowls |

