# Herds and steering

Plan: [m4-herd.md](../plans/m4-herd.md) · Status: steering, herds, shying, the reach that brings a muzzle to the grass and the hinds' trot built (M4 slice B6) · Packages: `CaelithasEngine.Gameplay` (`Movement`), `CaelithasEngine.Animation` (`Reach`)

How some bodies move over open ground, do a few things in turn and keep together. Deer that graze are one use; people on a market place and stone walkers in company are others. How a body is made and walks is in [creatures.md](creatures.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Optional | A game makes a `Herd` and ticks it itself. No Feature brings one, and `UseGameDefaults()` doesn't | It has game rules. Without one nothing is paid for |
| What members do | Habits: a name, how long, how often, how fast. What a habit looks like is up to who draws it | "Graze" means nothing to a herd of people. The head that goes down is the client's |
| Who leads | Nobody. Each goes by its nearest neighbours, two by default | Red deer do what their nearest two do more than what the third or any other does (99 deer in one park, [Rands and others 2014](https://peerj.com/articles/344/)) |
| Keeping together | Farther than `Far` from one of those neighbours it leaves everything and goes after them. Where it sets out to by itself leans back towards the middle of all, the more the farther out | The nearest two alone let a herd break into threes that drift apart |
| Way finding | The open way nearest to the wanted one (`Steering`), no path search | Cheap and exact. Good for a meadow; a village needs paths |
| Exactness | Exact arithmetic, all see where the others were a Tick ago | Every machine moves them alike ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)), in any order |
| What travels | `HerdMember`: a number, movement state, which habit | Poses never do |

[S]: from a search excerpt, [A]: our judgement, [M]: measured by us.

## Steering

`IOpenGround` says how far every place is from the nearest thing one can't walk through; a game fills it from what it has, as the sample's `WalkerGround` does from trees, rocks, the wall, slopes and water. Its places are metres on a `FlatMap` around a middle.

`Steering` is a ground and a `SteeringPlan`: the room a body takes, its walking speed, how quickly it starts, stops and turns. It keeps nothing of anybody.

- **`OpenWay`** takes the open way nearest to a wanted one, out of 17, looking 1, 2.5 and 4 m ahead. With none it turns on the spot.
- **`Step`** moves on by one Tick, never faster than it can stop in the open ground ahead, worked out along the bend it walks. So nothing turns or stops with a jerk.
- **Others** are kept clear of, with the way they still need to stop: along the way they go, if the game says which (`Other.Way`), and then each is judged by itself; else all around them, which leaves no room beside somebody fast.
- **Faster than a walk** it looks half as far again as it needs to stop, and brakes along the first way that is open of straight on and round to either side.
- **Limits:** a dead end deeper than 4 m holds it, and so does a fence with the rest of the herd on its other side.

## Herds

`HerdPlan` is data: the habits, how many neighbours count, how near and how far they keep, and how far they go from home.

- **A habit** lasts a drawn time. When it ends, the next is drawn by `Weight`, and more often if neighbours do it already (`Catching`): that makes one who walks on take those beside her along. One with a `Pace` goes a drawn number of `Metres`, about the way it faces.
- **Too near** (`Near`): the next thing it does takes it away from there.
- **Facing:** who stands faces as they came, or their nearest neighbour, as people do who talk.
- **Bodies differ:** each member has a `SteeringPlan` of its own.

**Shying** (`HerdPlan.Shy`) is a list, one entry for each kind of thing that frightens them; without one nothing does. The game says each Tick who of them is where and how fast (`Frightening`), by a number it looked up once.

- **Three steps,** each with a distance and a habit of its own: it notices, leaves, flees. From something fast it flees farther off.
- **It takes a moment** to see it, each its own, and one whose neighbour goes away goes too: so a fright runs through the herd.
- **All go one way:** away from what frightens them as seen from the middle of the herd, and drawing together. Each by its own way away they scattered.
- **Then** they stop where they feel safe, look back, and are themselves again after a while. Who stays where they are is no news any more; two metres nearer is.
- **What has come between** one and the others is gone round.
- **Only for them:** side by side they leave each other room only along the way they run, and one that stands too near to a stone finds its way out. A calm herd steers without any of that.

| | Hinds, the player | Sheep, a dog, in the tests |
| --- | --- | --- |
| Notices | 25 m | 30 m |
| Leaves | 15 m | never |
| Flees | 8 m, or 20 m from one who runs | 15 m |
| Feels safe | 32 m | 25 m |

The hinds' numbers are those of a park (maintainer, 2026-12-30). Wild red deer run from a walker off the paths at about 128 m ([Stay on trails, 2018](https://doi.org/10.2981/wlb.00403)) [S], and nobody would ever see one near by.

**Members come and go** at any time:

| What happens | The game calls |
| --- | --- |
| Born, bought, let go again | `Add`, with where it is and how it goes. It gets a new number |
| Shot, caught, tamed for good | `Remove`. If it is still around, it is one of the `others` |
| Ridden, led on a rope, thrown about by physics | `Lead` each Tick with where it is; the others keep clear of it and still go by it. `Release` when that is over |

**How many:** meant for up to about a hundred in one herd. Each looks at all others for its nearest, but steers only round those it could reach. A Tick takes 0.23 µs a member with 8 of them and 0.44 with 100, so 1.9 and 44 µs a Tick; while they flee 0.40 and 0.51, so 3.2 and 51 µs. Nothing comes from the heap (`Gameplay.HerdMember` in the bench, desktop processor) [M] (2026-12-31).

**Held against unlike uses**

| | Hinds in the sample | Stone walkers together, there too | Market place, in the tests | Sheep before a dog, in the tests |
| --- | --- | --- | --- | --- |
| Habits | graze, step on, look up, walk on | stand, plod on | talk, stroll | graze, step, look up |
| Facing | as they came | each other | each other | as they came |
| Neighbours, `Near`, `Far` | 2, 3.2 m, 10 m | 2, 3 m, 14 m | 1, 0.9 m, 2 m | 5, 1.2 m, 6 m |
| What they still lack | a gallop: it needs a back that bends | – | places to go to, such as a stall; paths | – |

## Grazing, and other reaches

A `Reach` bends a few bones so that their end gets to a place: a muzzle to the grass, a palm to a door, a crane's hook to its load. It goes over the pose after the gait and the layers, and before [chains](swinging-chains.md).

- **`ReachPlan`** names the first and the last bone, the point that gets there, which way its front is and which way the bones between bend out.
- Two bones bend as an arm does, more share the bend evenly. A place out of reach is pointed at.
- **`Go`** takes a place and, if wanted, a facing with a share of its own; it may be called each Frame with a place that moves. Beginning, ending and changing go on from the speed there is.
- Several may be on one body, each with bones of its own. A leg is refused: feet would leave the ground.

The sample's hinds use it (`Grazing`): while the habit is "graze" or "step on" the muzzle is in the grass 0.75 to 0.9 of her height ahead, head upright, and bites 54 times a minute, a few times at each tuft. **The place follows from the neck, not the neck from the place:** `Reach.Stretched` says where the muzzle gets to at the grass's height with the neck nearly straight from withers to nape, as on photographs, and how she tilts her head makes it nearer or farther. A place chosen first, 0.74 to 0.82 ahead, folded the neck by up to 70 degrees in its middle, more where the ground rises. Their shoulders don't come down as real ones do, so on bare ground the muzzle would end a hand's breadth above it.

**The sample's horse** grazes by the same parts and other numbers (`GrazingPlan.Horse`, `WalkerHerds.Horses`, `Resting.Horse`), one by default in sight of the tower, up to four with `--horses`. It is the home's second horse, darker and a little smaller than the one that waits saddled, with its mane to the other side (`HorseKind`; the maintainer: "Two horses", 2027-01-01), and wears no tack. It knows people: it looks up at who comes within 7 m and goes on eating, and never flees.

| What | Found | Its |
| --- | --- | --- |
| Pose | Muzzle 0.27 of the shoulder height ahead of the fore hoof, neck straight from withers to nape, head upright ([photograph](https://commons.wikimedia.org/wiki/File:Haflinger_horse_on_pasture_in_the_Netherlands.jpg)) | The same pose; the muzzle stays 0.13 over the ground, as the withers don't come down |
| Bites | 31 a minute on bahiagrass ([2020](https://pmc.ncbi.nlm.nih.gov/articles/PMC7702629/)), 9 to 57 in all studies ([2025](https://doi.org/10.3390/ani15152273)) | 36 |
| Head up | Alert for about a tenth of the day in a zoo's Przewalski horses ([2025](https://pmc.ncbi.nlm.nih.gov/articles/PMC11718881/)); how often between bites nobody has counted | 12% of the time |
| Ears, tail | | Set by eye [A] |

## At rest

While they stand or graze, their ears turn and their tails flick (`Resting` in the sample, a `RestPlan`, [animation.md](animation.md#clips-and-layers-as-built)). Often while they graze, less while they look up and listen, never while they flee. Tail and ears are pulled back firmly (`AnimalLoose`: 6 swings a second, drag 15), or a flick would swing on for seconds. What it costs can't be told from grazing without it ([creatures.md](creatures.md#what-they-cost)).

| What | Seen in films | Theirs |
| --- | --- | --- |
| One ear turns by itself | By 60 to 90 degrees in 0.4 to 0.6 s, stays 0.5 s to several, comes back slower: a mule deer that eats, every 2 to 4 s. A red deer's as fast ([1](https://commons.wikimedia.org/wiki/File:Mule_Deer_foraging_at_Okanagan_Mountain_Provincial_Park.webm), [2](https://commons.wikimedia.org/wiki/File:2023-02-17_ZOO_LJUBLJANA_-_Cervus_elaphus.webm)) | 46 or 75 degrees in 0.5 s, tipping back by 11 to 29, stays 0.4 to 3 s, 0.7 s back, each ear every 3 to 9 s |
| Ears while the head is up | Still for 5 s | 0.4 times as often |
| The tail flicks | Not once in 25 s. Antelopes among flies: mostly 4 to 50 times in 3 min ([Mooring et al. 2007](https://blumsteinlab.eeb.ucla.edu/wp-content/uploads/sites/104/2017/08/Mooring_etal_2007.pdf)) | Once in 9 to 30 s; how far and how fast is set by eye [A] |

## The hinds' trot

They flee at 2.6 times their walk, 3.1 to 3.3 m/s by size, so a runner at 3 m/s doesn't catch them. What the legs do is the `GaitDriver`'s ([gaits.md](gaits.md#from-one-gait-into-another)): the plan of the red deer has a second gait, a trot from 2 m/s on.

| What | Published | Hers |
| --- | --- | --- |
| Where a walk becomes a trot | At a Froude number of about 0.5 in many animals [A] | 0.5: 2.0 m/s; back at 1.7 |
| Fastest trot, for 93 kg | 4.1 m/s, 2.1 strides a second, a foot down for 0.41 of a stride ([Heglund and Taylor 1988](https://www.originalwisdom.com/wp-content/uploads/2026/11/1988_Heglund_and_Taylor_speed-stride-frequency-and-energy-cost-per-stride.pdf), [Biewener 1983](http://biomimetic.pbworks.com/f/Allometry+of+quadrupedal+locomotion+theBiewener.pdf)) [S] | 1.8 strides a second at 3.3 m/s, 0.42 |

`--scare 75:24` in a run frightens them from a place that far from the start in place of the player, so that one can look at them from the side.

## The hinds' numbers

| What | Published | In the sample |
| --- | --- | --- |
| How many have their heads up | 14%, with dogs about 34% ([Wildlife Biology 2008](https://bioone.org/journals/wildlife-biology/volume-14/issue-1/0909-6396(2008)14%5B81:RDCEVB%5D2.0.CO;2/Red-deer-Cervus-elephus-vigilance-behaviour-differs-with-habitat-and/10.2981/0909-6396(2008)14%5B81:RDCEVB%5D2.0.CO;2.full)) [S] | 17% over ten minutes; a test holds it to 10 to 20% |
| Whom they go by | The nearest two ([PeerJ 2:e344](https://peerj.com/articles/344/)) | The same |
| Bites a minute | 48 on pasture ([NZ J. Agric. Res. 1993](https://www.tandfonline.com/doi/abs/10.1080/00288233.1993.10417761)); 33 on poor to 56 on good grass ([review](https://www.deernz.org/assets/Deer-Hub/Feeding/HITDIP-SGP_2.1.5-and-SGP_2.1.6-Forages-for-Deer-A-Review-Nov-2013-1.pdf)) [S] | 54 |
| How far apart they graze, for how long one looks up, how fast they go while grazing | Not found | 3 to 10 m, 4 to 10 s, a step or two every few seconds [A] |

What is marked [S] is known from search excerpts alone: the publishers' pages couldn't be opened (2026-12-30).

## Tests

`HerdTests`: a herd shies from what it should and from nothing else, touches nothing on its way and calms down; three unlike herds on a stony field for ten minutes each touch nothing, keep together, do all their habits, and do the same again. `WalkerTests` holds the sample's two herds to that on the real meadow, and the hinds to 10 to 20% heads up. `ReachTests`: a muzzle on a walking hind, a crane of four parts and a hand on a door. `RestMovementsTests`: a hind and a stone walker for ten minutes each.
