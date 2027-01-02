# Generated bodies and other worlds in the sample

Status: built (W2c, W2e, W2i, W2f but for its baseline) · Sample: `CaelithasKingdoms.Game` (`Planets`, `OtherWorlds`, `WorldChoice`, `GeneratedBody`, `BodyPlaces`) · Extends [sample-game.md](sample-game.md) and [body-recipes.md](body-recipes.md)

The player's way to other planets, and the run steps for looking at generated bodies and measuring them.

## Planets in the player's menu

"Planets" on the pause Screen opens [`BodyScreen`](body-screen.md), and "Go home" is there while away.

- **Examples (`Planets.Examples`):** Thousand Islands (archipelagos), One Continent (its polar seas are [ice](walkable-ice.md)), Giant Mountains, High Desert, Salt Lakes (dry basins, their salt and lakes), Ice World (a sea and lakes of [ice one walks on](walkable-ice.md)), River Country, Fire Islands (volcano chains, steep volcanoes and old ranges). Each feature the engine gives a body is to stand on one of them, so a later slice adds its own here. **Grey Moon** is as large as the Moon, its ground 4.05 billion years old, with one large young crater pinned.
- **One orbit for all:** they and what the player makes go round where world 5 does, spread along it, with 858 W/m² and days of 25.1 hours. So no two are in one place, all are bright, and any can be asked for from any other. Grey Moon alone turns once in 27.3 days, as the Moon does: the sun hardly moves there during a visit, so its craters keep the low light that shows them.
- **Going there** ends with the way down, 20 s, as a player has no other.
- **Who waits for a planet and picks another** no longer waits for the first.
- **Who is in Settings** isn't taken away from there: the trip begins once they are back on the pause Screen.
- **What can't be made** is a line for the player to read, on the pause Screen too. A run step fails instead.
- **An example may promise something to see,** and the player [lands before it](#where-the-player-lands). Giant Mountains has Seed 8 since 2026-12-28 ([why](../plans/worlds-results-rain.md#the-cubes-edges)); what other docs measured on it before is of Seed 4.

## To another world and back

- **`--world 5`** asks for a rocky body of the home's Star System by its index there. `--world 5:frozen` makes a starting point of [`BodyRecipe`](body-recipes.md#parameters) in its place, and `--world 5:frozen:7` another Seed of it. `5:noise` is `5:temperate` with hills of noise and no river's bed, to measure what rivers cost. Mass and size stay the body's own. It is made from then on, whatever the player does.
- **`--world grey-moon`** asks for a planet of the menu by its name, as if the player had picked it.
- **`--go`** cuts to the orbit of the one asked for last, once its map is laid out and a landing place is found. There, `--stop` takes `land`, `orbit`, `globe` and a place, `at:<latitude>,<longitude>,<azimuth>[,<height>[,<pitch>[,<minutes after sunrise>]]]`, and `--descend <seconds>` goes down, with `,at:…` after the seconds to that place from 400 km above it.
- **`--home`** cuts back to where the player stood.
- **`--tour 4:go,9:down:15,31:home`** does these at their seconds while a `--record` or a `--measure` without segments after it runs. `land` cuts to the ground. `use` is the key for using things, such as the bench at home.
- **`--time hold`** stops Universe Time, so that two runs show a place under the same sun. **`--time 6000`** lets it jump ahead by so many seconds, held or not: 6,000 are five minutes of play.

**Why the home's own Star System:** it has rocky worlds from 6,592 W/m² down to 27, with days of 20.5 hours to locked ones, and they share its sun and stars. Worlds of other stars need a second sun and sky first.

- **The home stays as it is, hidden.** So coming back takes no time: all of it is there in the first second. It costs 316 MB more on the GPU while away. The home's own Frame is the same before and after.
- **Universe Time goes on** for both, and no stop on another world moves it.
- **The last four worlds stay,** so a second visit makes nothing. Two can't be in one place. The main menu gives all up.
- **At home none of them is drawn:** from there the moon is a disc in the sky.
- **A cut goes through black:** the picture falls dark in a quarter of a second, the change is made, and it opens over 0.4 s once the ground is whole, after 2 s at the latest (`Curtain`). In the dark the exposure goes straight to where it belongs, as two worlds may lie 8 EV apart. Without it one saw three empty Frames, then coarse ground for 20, and after a cut to the ground two Frames without its light.
- **No click is lost meanwhile:** there is one wish where to go. A newer one takes its place, and it is read when the picture is black or open again (`Cuts`).

### Its own sky

- **The sun** has the direction, brightness and size its orbit gives it now. Its colour is the home's.
- **The home's stays as it is:** as bright as ours at Earth, though its orbit would give it less than half. So world 5, nearer to the star, has the dimmer sun.
- **Air is the home's,** or none under 0.02 bar. Then the sky is black by day, and in the shade is only what the ground gives back ([an empty Atmosphere](atmosphere-and-sky.md#a-body-without-air)).
- **The exposure may go higher** than at home, up to EV 16, and as much more as the sun is brighter than Earth's. Without air only the brighter half of the picture sets it: shadows are black there, and counted in they turned a grey moon white.
- **No moon, planet or other world stands in the sky** there yet.

### Its ground

By Surface Class ([terrain-classes.md](terrain-classes.md)): `WorldGrounds` says what each class looks like, with three materials for all of them, most in the class's own colour, until every Biome has its own (W7c). The colours are from [measured reflectances](../research/orbit-views.md#reflectances) where those have them; lava, ash, scree and river beds have first guesses [A].

- **A place shows what its planet's name says** (the maintainer). Where a Climate honestly says otherwise the planet's own Recipe answers, never the default table. **Ice World** has a row that keeps ground white which gets no snow at all, nearly half of its land. Its lakes are bare blue ice with fine white cracks (`CrustGround.WaterIce`), its sea and One Continent's greyer ice, a class of its own (`Planets.SeaIce`), both with [patches](ground-patches.md) of snow and beside [photographs](../research/walking-on-ice.md#what-it-looks-like). **Giant Mountains** has much desert in its mountains' rain shadow, 2 to 3 cm a year, so its wish asks for forest or woodland at the foot of a tall wall and takes the best of eight places. Its rock is pale, bare from 30°, and snow clings to it up to 42° where more falls than melts. **Fire Islands** is 27 °C warm instead of 20, or its landing would lie in lasting ice. **Thousand Islands** has woods on all but its flattest ground up to 70° where it is warm and wet, and what is steeper is grey rock with dark streaks, cracks and bushes at its foot: by the default table all from 35° on is bare, and its islands looked like humps of clay. The numbers are assumed, by eye and by measured boxes in two photographs of Ha Long Bay ([1](https://commons.wikimedia.org/wiki/File:Ha_Long_Bay_-_Halong1419.jpg), [2](https://commons.wikimedia.org/wiki/File:Baie_d%27Halong.jpg)): there the rock is twice as bright as the woods [A].
- **The same start gives the same place.** A search takes the sun of the last full quarter hour since the morning began: a tenth of a degree, a second of loading, moved 2 of 8 landings.
- **Snow goes by the Climate, not by height,** so some peaks that were white are bare: One Continent's two at 3,500 m have a mean of +0.7 to +1.5 °C, River Country's +3 to +4.
- **Grey Moon is grey,** as the Moon is in photographs (the maintainer, 2026-12-29). It has two rows of its own, "grey rock" and "grey regolith", so other airless worlds keep their looks. Dust and the colour from afar are grey with it. Rock begins at 45° there, as most walls of its craters are loose ground at some 35°. From Medium up its patches vary by 7% instead of 22%, as they drew a net on those walls.
- **What is one for a whole world** goes by `WorldKind`, from its air and the mean warmth and rain of its land: its stones, how its ground varies from far, and its cliffs where all is frozen or without air.
- **Rock goes by the climate of its place** ([colours](../research/rock-colours.md)): grey in green land, brown in deserts, weathered everywhere but without air (the maintainer, 2026-12-30: yes to five sheets beside photographs). **High Desert, Giant Mountains and Thousand Islands keep the look they were approved with,** by rows of their own (`tan rock`, `plain scree`).

**No visible repeat,** though no grass hides it: from Medium up its ground is read through hexagons, and patches vary it from 128 m on. At Low, without hexagons, the patches begin at 14 to 40 m ([texture-repeat.md](texture-repeat.md)).

### Its stones

Which stones lie on a world follows from what kind of world it is (`WorldKind`, by its air and the mean warmth and rain of its land), by one table: `WorldStones`. Only a warm desert has any, in its ground's colour, as only those are approved. Steppes, cold deserts, frozen worlds and rock without air have none; a row in the table gives a kind its own. A world with a meadow is to have scree and rockfall below its cliffs, in the colour of their rock, once the ground under them turns to gravel (W7b) and they have a texture: strewn over grass they looked foreign. All are starting Recipes of [`StoneRecipe`](body-scatter.md#stones). They come once the exact ground is there.

A Quality sets how far they are shown (`StoneQuality`). Low leaves out those under 0.35 m.

### Where the player lands

At a [Lookout](lookouts.md): `OtherWorlds` lets the engine's `LookoutSearch` find a place with something to see, on the ground the player will stand on.

- **What a planet's name promises is a wish kept with it** (`BodyChoice.Tag`, a `PlanetTag`): Giant Mountains high mountains, Fire Islands a volcano, River Country a large river, Thousand Islands many islands, One Continent a green coast with the sea in view, as its shores reach from ice to ice, Grey Moon a crater from its rim. The others, and other worlds of the Star System, promise nothing special. A planet the player makes from one keeps its wish.
- **The light counts now and in five minutes of play,** in which Universe Time goes on by 100 minutes: so nobody lands where the sun is about to leave.
- **It begins as soon as the planet's map is there,** so that a place is mostly known before the player says go. One found on an earlier visit is looked for again if the sun has left it, or will within five minutes. A running search always ends: at 300x the sun moves 5 degrees in about four seconds, so a place it has left by then is looked for once more, and the second one is taken.
- **The log says whether the promise is kept.**

### How long a player waits

Every `--measure` writes `worlds`: for each world asked for since Play, the seconds from asking until

| Field | Until |
| --- | --- |
| `shapeSeconds`, `coarseMapSeconds` | it can be seen: its first shape, then its coarse map, laid out |
| `landingPlaceSeconds` | the player could go there: a landing place by day is known |
| `arrivedSeconds`, `landedSeconds` | the player sees it, after the black, and stands on its ground, with any descent over |
| `groundSeconds` | the ground 2 km around them is exact and drawn, with nothing still to come, for three Frames in a row |

- **`curtainSeconds`** is what the picture took to close and open on the way there, 0.65 s and a Frame or so. Without it the player would have landed that much sooner. The black in between isn't in it: that is waiting for the ground to stream in.
- **`groundAfterLandingSeconds`** is the wait after the landing alone. −1 stands for what hasn't come.
- **`stages`** has what ran in this wait, of the `bakeStages` the body's Bake has on its two maps: each stage's time, whether it came from the cache, and its longest stretch without a pause. The Bake's activity is in every Frame's `generationTeam` ([sample-measuring.md](sample-measuring.md#one-window---measure)).
- **`again`** marks a second visit: the world was still one of the last four. Its `stages` are empty unless its maps were let go.
- **`--world hash:1` to `hash:6`** asks for the worlds of the [exit criterion](../plans/worlds.md#exit-criterion) (`HashedWorlds`). The hash of the build's commit is the Seed of a row of Star Systems, whose rocky bodies are gone through in order: 1 to 5 are the first [Earthlike](planet-runtime.md#which-bodies) ones, 6 is the first other one; bodies locked to their star or with odd seasons are neither. No flag of the game changes them, and the log names the commit and each Seed. Changes not committed yet don't count, so measure a commit.

### What a change costs

The slowest Frame of each cut, and the GPU's memory, 1280 × 720, two ways there and back in one launch each. The log has the same numbers for every trip.

| | There | Back | Memory at home, away |
| --- | --- | --- | --- |
| AMD integrated GPU (RDNA 2), Low | 30, 29 ms | 34, 49 ms | 763, 1,079 MiB |
| RTX 5090, High | 29, 17 ms | 17, 17 ms | 1,487, 1,803 MiB |

The most is waiting for the GPU to go idle before a terrain's memory is freed, 45 ms at worst.

**The first trip after a new driver or shader** has no long Frame either: the pipelines for ground that changes, and for ground by its class, are made beside the game, and the player goes once they and the world are there. A trip asked for right after the start waits for them. Measured to Thousand Islands with shaders no driver had seen (three launches each): they were there 4.2 to 4.4 s after the first Frame on the RTX 5090 at High and 6.1 to 7.6 s on the AMD GPU at Low, and the longest Frame on the way took 54 to 65 ms. Made in the first Frame that needs them, those by class left the picture dark for some 10 to 15 s ([terrain-classes.md](terrain-classes.md)).

## A generated body in the home's place

`--body <seed>` puts the morning on a generated body of that Seed, for looking only: no forest, no grass, no clouds, nothing placed ([coarse-ground.md](coarse-ground.md)). Play waits until its coarse map is made.

- **`--body 47:shape`** begins in orbit with the first shape, and shows how the map takes its place.
- **`--body 47:fresh`** makes its exact ground anew in every run, and logs how far each change moved it in the picture.
- **`--ground hold` and `--ground go`** hold exact ground back and let it come.
- **`--body 47:noise`** has hills of noise and no river's bed (`BodyRecipe.Valleys` 0): the same places without what water made of them.
- **`--body 47:lakes`** has water in its lakes, as much as its rain and its air leave there ([`Lakes.Natural`](lakes.md)).
- **`--body giant-mountains`** is an example of the planet menu by its name, as large as the home. Such a body is drawn without its Surface Classes, so it shows a planet's shape and neither its look nor its cost: go there with `--go` for those.
- **Its stops** are `coast`, `inland`, `belt` (low land before the steepest mountain front), `volcano` (12 km from a steep one that stands free), `river`, `brook` and `valley` (on a bank, looking along the water), `orbit` and `globe` (from 7,000 km), found by fixed rules (`BodyPlaces`; a world without a sea starts `coast` at a fixed place) at 150 minutes after sunrise there, `globe` near noon. The three at rivers need the ground to have them, so `--settle` comes first. `at:<latitude>,<longitude>,<azimuth>[,<height>[,<pitch>[,<minutes after sunrise>]]]` is any place, and the log says where a stop is.
