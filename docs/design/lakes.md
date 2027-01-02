# Lakes, dry basins and salt flats

Status: the balance (W5g, first part) and water and shores of the lakes every region holds (second part) built, for bodies that ask for them; a region's small lakes (third part) and the flat beds of dry basins built too; steep shores and ice of a season designed ([plan](../plans/worlds-slices-later.md#rivers-and-lakes)) · Package: `CaelithasEngine.Procedural` (`Lakes`, `LakeStage`, `LakeBalance`, `LakeReach`, `DryBasins`, `LakeField`, `Lake`), `CaelithasEngine.Universe` (`LiquidSample.IsLake`, `FrozenShare`, `LakeBed`, `SurfaceClass.LakeBed`) · Extends [planet-drainage.md](planet-drainage.md)

Standing water on a generated body: how much each hollow holds, and how the ground lies around it. All of it is Gameplay Output.

## How full a lake is

`body-lakes` (`LakeStage`, `LakeBalance`) comes after the [drainage](planet-drainage.md). It reads heights, rain, runoff and temperatures, and says where water stands, **for a body that asks for it** (`Lakes.Natural`); unless asked for every hollow is full, as before. It gives layer `lake-level`, and `downstream`, `drained` and `lake` once more where they change. Sources: [the research](../research/lakes.md); what nine bodies come to: [results](../plans/worlds-results-lakes.md).

| Decision | Why |
| --- | --- |
| **A lake rises until as much leaves as comes.** Over its sill goes what is left after the air took its part | So a river below a lake carries less, and in dry country none comes out |
| **A basin that doesn't run over is an end of rivers,** its lowest cell, as the sea is. Its water stands where `area · (evaporation − rain)` is what comes | The Caspian's own numbers give its size to a hundredth |
| **Judged from the sources down, then routed again,** until nothing more closes, ten times at most | Hollows lie in hollows, and behind a full one smaller ones show only once it has shrunk. Four routings on Earthlike bodies |
| **None stands over the lowest way out of its basin.** Water may still come once a basin is judged closed, as the ground is routed again. If it then can't lose all of it up to that way, it runs over there after all, without another routing (`LakeBalance`) | It filled the land its water comes from up to the highest summit: [a lake of 5,050,000 km² at 5,697 m](../plans/worlds-results-lakes.md#lakes-that-stood-over-their-way-out) |
| **Open water loses 1.3 times what wet ground does** | Fitted to the Caspian alone. Too little for Lake Eyre, 1.7 m a year against 2.5, too much for the Dead Sea, 1.9 against 1.1, as salt slows it |
| **A dry basin has a bed:** as far as three times today's water would reach. `lake` holds the bed, `lake-level` today's water | Salt flats are the floors of lakes of wetter times. The three is assumed (`Lakes.WetTimes`) |
| **A stage of its own,** not a part of `body-drainage` | Erosion's key holds that one's version, so every body would be worn anew. Left out, every hollow is full |
| Where the balance is asked for, no runoff means no lake, and the ways stay as they are | Else frozen hollows, where the air takes nothing, would count as full |

**A coarse cell is larger than most such lakes,** 1,500 km² on Earth, where the Dead Sea has 600. So here the level is only about right, and [finer ground](#how-far-a-lake-reaches) says how high the water stands. With less than a tenth of a cell of 10 km the bed is dry, and rivers end on it.

**What a game sets** (`Lakes`): `Evaporation`, 0 for lakes that are all full (the default), 1 for the Climate's, 100 for hardly any water, and `WetTimes`. `BodyRecipe.Lakes` holds them.

## How far a lake reaches

The map says where a lake is, about how high, and what comes to it. Where [a body's waters are laid out](planet-drainage.md#waters-every-region-holds) `LakeReach` finds its shore on cells of 10 km, for a body whose ground has water in its lakes. What it changed on four planets: [results](../plans/worlds-results-lake-shores.md).

| Decision | Why |
| --- | --- |
| **A lake covers all ground lower than its water that hangs together with it,** in whichever of the map's cells that lies | Kept to its own cells, half of all shores ran along their borders, in steps of 39 km, and a third had lower ground right behind them |
| **One that runs over keeps its level. One without a way out keeps its area,** by what comes to it and what the air takes: the lowest cells it can reach are filled. So does one that would lose more than comes | A lake that loses its water to the air has the size at which as much leaves as comes. A larger one would have to be fed |
| **None stands over its lowest way out:** to the sea, to water that stands lower, or to land lower than its own floor from which the map's rivers don't come back. It stands at that gap, and what the air doesn't take goes on through it (`HeldWaters.NextOf`) | The map's cells don't know the gap. No water is lost there: the ways are turned round to it. A dam to keep it in is what no ground has |
| **Where the gap lies under the sea's level the lake is a bay,** and its rivers end in it | At a gap 12 m below the sea a lake can't stand beside the sea |
| **Lakes are filled down the rivers, from the sources.** A lake whose way down leads into another one's hollow has no water of its own there, and its water goes on into that one | What comes to a lake is known only once those above have lost theirs. The order is the map's, so nothing depends on threads |
| **A dry cell stays between two waters.** One that stopped at a neighbour's water, or at what the map kept for it, is filled again if that turns out smaller | Else a straight shore is left where the other one would have been |
| **Not one search with the sea's** (`SeaReach`) | The sea's level is given, and finished ground says how far it gets. A lake's level is what is looked for |

## Lakes in the ground

`LakeField` says which lakes have a say at a place, and takes the ground and the rivers there over into them. **For a body that asks for it** (`Lakes.HaveWater`, part of `Lakes.Natural`); unless asked for a hollow is dry ground and every bit is as before.

| Decision | Why |
| --- | --- |
| **A lake is a level and the cells of 10 km it covers,** whoever says which | The coarse map's lakes and [a region's](#small-lakes) today; a crater's floor or a dam's lake need no other code |
| **Its shore is a line of the smooth weights of its cells** (`BodyField.CellsAt`), at 0.42 | Smooth over the grid, and all regions find the same. Under a half, so that cells touching at a corner are one water |
| **It works before the hills are made:** smooth ground goes under the level inside and over it outside, and back to its own within half a cell more | Then `RiverField` makes hills on it as anywhere. Beside a fifth of large lakes the ground lay over 100 m below the water |
| **Hills are as high near a shore as the smooth ground stands over the level,** some 17 m at the line itself | Bays and islands, but where the water's level ends no gully lies below it |
| **Only a lake's own rivers take its level:** one that ends in it has come down to it at the shore, one that leaves it goes down from there, both evenly over their last or first reach (`RiverReach.InLakes`) | Both only ever fall. By nearness alone, as it was first, a river that merely passed was drawn down and rose again behind, by up to 388 m |
| **A river that passes keeps its level, and the land beside it its height,** but for the last kilometre to a shore, where one that is lower is lifted | Else it would run on a dam. Inside a lake every river's bed goes under the floor, so no bank stands out |
| **A lake gives way to a stranger's river** that comes to its shore over 5 m lower or higher: the cells right there hold no water (`LakeField.GivenUp`) | Over a gorge it would have run out long ago. By the rivers' real course and by the lakes as they were, so it doesn't matter which river comes first |
| **Two lakes near one place share the say,** but where one has water it alone | At a shore 8 m of it lay under water when a lake 300 m lower had 3% of the say |
| **Two lakes never touch:** a cell of 10 km of a dry basin's bed beside another lake holds no water (`HeldWaters.MayBeWet`) | A bed reaches up to full lakes and to the divide. Water at 66 m lay beside water at 132 m, with a wall between |
| **What stands on the ground stands on a lake's ground:** a steep volcano rises out of the water with all of its shape | No rule for its foot, and `Bounds` add up |
| **A lake's level counts for all liquid there,** also below the sea's | `LiquidSample.IsLake` says so; the class `lake` goes by it |
| **`LiquidSample.FrozenShare`:** for how much of the year its air is below 0 °C | It says nothing of today, as a Surface knows no season. Ice that lasts all year is ground, for a body that asks for it ([walkable-ice.md](walkable-ice.md)) |

**`Bounds`** are the old ones joined with what lakes may do: 80 m over the highest level near, 80 m under the lowest, by the body's size. **The stated error** grows at Nodes with a lake alone (`NodeError`), by how far their ground lies off its level.

## Small lakes

The hollows of a Bake Region's solve, of four cells of 10 km and more (`RegionRivers`), under the same balance and with the same shores.

| Decision | Why |
| --- | --- |
| **The balance comes last in a solve,** once its heights are finished: it only says where water ends and how much goes on | By itself it changes no height, though with less water in the large rivers a region's ground differs a little. A body that doesn't ask keeps its solves to the bit |
| **A lake has one home,** the region its first cell or its end lies in. That solve gives its level and its cells to every region | Near the limit two solves may judge one lake differently |
| **It reaches 40 cells beyond its home at most,** or it is none | So far a Node waits for solves. A longer one would come after ground was called exact |
| **Until its home is there** its cells count as unknown | A part of a lake would stand behind a dam |
| **Its water is in coarse Nodes too,** which leave small rivers out | From afar a lake would go out |

## Dry beds

As far as `Lakes.WetTimes` as much water reached, the floor of a basin that doesn't run over is flat, of [salt and mud](body-surface-classes.md). It is laid as a lake is, in a field of its own beside the lakes' (`LakeField.Beds`), and lakes lie in it.

| Decision | Why |
| --- | --- |
| **The floor stands half a metre over today's water,** or over where the rivers end if there is none, level to a third of a metre. A lake's shore in it is a gentle slope | On photographs such floors are level to the horizon. A lake that rises by half a metre covers all of it, as they do after rain |
| **Its cells are found as a lake's are** (`LakeReach.LayBeds`): from all of its water outwards the lowest ground that hangs together, until so much more water would be lost, 60 m over today's at most, and over 0 m for none that lies below that. What a lake keeps from a river its bed keeps too | One rule for every shore. While it took the lowest cells within the map's of 39 km, salt ended there in right angles. A floor under the sea's level right beside the sea would let that in |
| **The ground in a bed isn't shaped, only filled up** (`LakeField.FilledOf`): it comes down by as much as water has fallen since, and what then lies under the floor is floor. So salt and water end where the finished ground crosses their level, within a cell of the edge that the cells give | It had been levelled by cells, and with it went all that makes a shore: each ran in rounded steps of 10 km. Now it has the ground's own bays, tongues and islands. Farther inside no hill counts, as in any lake |
| **A bed has a level as a lake has,** just under its floor, and its ground is salt or mud below the sea's level too, on the map as well | The Dead Sea's shore and Death Valley lie below it. All ground there without a level of its own is drawn as sea, and has the sea's floor |
| **What hangs together below 0 m has one water** (`LowGround`). A basin that the sea reaches is sea: it has no bed and no lake, and its rivers end at 0 m. All low ground about another is dry, on to where the land stands 40 m over the sea all round | The map has land between, but its cells are 39 km wide, and the ground dips below 0 m there. A bed's own level ended some kilometres off, and from inside the sea hung in the air over its bank. The 40 m are for what regions still take away |
| **A river has come down at the bed's edge,** and crosses the floor at the level it ends at | Laid by the ground from before, it ran over the flat on a dam |
| **From the edge the land rises as it does without the bed,** and in the first cell no less than at a lake | The fans of gravel that rivers leave around such basins |
| **A lake in a bed is a tenth as deep as others** | Water that spreads over a level floor is shallow |
| **No small lake and no small bed lies in one of the body's beds,** nor does a bed's cell touch another lake or bed | Each has a floor or water of its own height, and a wall would stand between |
| **`LiquidSample.LakeBed`** says how far inside a bed a place is, for any lake: under a full one's water it is that lake's floor | So reeds, mud or clear shallows can ask for it as salt does. The ground's class asks it only for a table with such a row |

**Limits:** nothing smaller than four cells is a lake, so no ponds and no mountain lakes of a few kilometres. No water in lakes of a body with `Valleys` at 0. Low ground inland without a basin near it is drawn as sea, as a pond at 0 m. A hollow right at the edge of dry low ground, deeper than was known when that was laid, holds a pond whose water sinks by some metres towards one shore. A shore up to 3 m over a lake has the class `river bank`. A lake of one or two cells of 10 km is smaller than its cells. Where the land beside a bed is very steep, over 50 m in a cell, its edge still follows the cells, in straight stretches of some kilometres. So does the shore of some lakes that run over, with square corners: which cells are wet is decided on coarse ground at the middle of each cell of 10 km, and there the finished ground differs from that by a cell or two. The rule of the beds moves a shore by less than a cell, so it hardly helps; the cells would have to be found on finer ground.

## Sources

[lakes.md](../research/lakes.md) · [erosion-and-hydrology.md](../research/erosion-and-hydrology.md) · [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)
