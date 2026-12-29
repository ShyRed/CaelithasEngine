# Lakes, dry basins and salt flats

Status: the balance built (W5g, first part), not one of a Bake's stages yet; water in the ground, shores, salt flats and ice designed ([plan](../plans/worlds-slices-later.md#rivers-and-lakes)) · Package: `CaelithasEngine.Procedural` (`Lakes`, `LakeStage`, `LakeBalance`, `Lake`) · Extends [planet-drainage.md](planet-drainage.md)

Standing water on a generated body: how much each hollow holds. All of it is Gameplay Output.

## How full a lake is

`body-lakes` (`LakeStage`, `LakeBalance`) comes after the [drainage](planet-drainage.md). It reads heights, rain, runoff and temperatures, and says where water stands, **for a body that asks for it** (`Lakes.Natural`); unless asked for every hollow is full, as before. It gives layer `lake-level`, and `downstream`, `drained` and `lake` once more where they change. Sources: [the research](../research/lakes.md); what nine bodies come to: [results](../plans/worlds-results-lakes.md). **Built, but not one of a Bake's stages yet:** what holds a body's waters still takes every end of a river for a sea.

| Decision | Why |
| --- | --- |
| **A lake rises until as much leaves as comes.** Over its sill goes what is left after the air took its part | So a river below a lake carries less, and in dry country none comes out |
| **A basin that doesn't run over is an end of rivers,** its lowest cell, as the sea is. Its water stands where `area · (evaporation − rain)` is what comes | The Caspian's own numbers give its size to a hundredth |
| **Judged from the sources down, then routed again,** until nothing more closes, ten times at most | Hollows lie in hollows, and behind a full one smaller ones show only once it has shrunk. Four routings on Earthlike bodies |
| **Open water loses 1.3 times what wet ground does** | Fitted to the Caspian alone. Too little for Lake Eyre, 1.7 m a year against 2.5, too much for the Dead Sea, 1.9 against 1.1, as salt slows it |
| **A dry basin has a bed:** as far as three times today's water would reach. `lake` holds the bed, `lake-level` today's water | Salt flats are the floors of lakes of wetter times. The three is assumed (`Lakes.WetTimes`) |
| **A stage of its own,** not a part of `body-drainage` | Erosion's key holds that one's version, so every body would be worn anew. Left out, every hollow is full |
| Where the balance is asked for, no runoff means no lake, and the ways stay as they are | Else frozen hollows, where the air takes nothing, would count as full |

**A coarse cell is larger than most such lakes,** 1,500 km² on Earth, where the Dead Sea has 600. So here the level is only about right, and the water's true extent follows on finer cells.

**What a game sets** (`Lakes`): `Evaporation`, 0 for lakes that are all full (the default), 1 for the Climate's, 100 for hardly any water, and `WetTimes`. It joins `BodyRecipe` with the stage.

## Sources

[lakes.md](../research/lakes.md) · [erosion-and-hydrology.md](../research/erosion-and-hydrology.md) · [ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)
