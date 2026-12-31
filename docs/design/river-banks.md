# How a river's banks run

Status: uneven banks built, for all rivers, and side arms with islands, for large ones · Package: `CaelithasEngine.Procedural` (`Rivers`, `RiverBanks`, `RiverArm`, `RiverArms`, `RiverReach`, `RiverNetwork`, `RiverStretches`) · Extends [river-network.md](river-network.md)

A river's course and its water come from the ground and the rain. How its banks run beside that course is this page: how much it swells and narrows, and where it splits. All of it is Gameplay Output. It changes no map and no Bake stage: it is worked out where a river is laid out.

**What a game sets** (`BodyRecipe.Rivers`):

| | Default | |
| --- | --- | --- |
| `Unevenness` | 1, as on Earth | 0 for even banks, 3 at most |
| `Arms`: how readily large rivers split | 1, where the rule below asks for it | 0 for never, 3 at most |
| `GrainSize`: what they carry, in millimetres | 0.3, sand | 20 for gravel, which only steep and strong rivers split over |

## Uneven banks

| Decision | Why |
| --- | --- |
| **The width changes by a fifth of its mean over 30 km in the middle, for rivers of every width,** by a tenth on calm stretches and a third on lively ones | [Measured on Earth's rivers](../research/river-shapes.md#width-along-a-river). With one width from end to end they looked like pipes, the wide ones from orbit most of all |
| **Each bank has waves of its own,** four of them, 24, 8, 3 and 1.6 widths from knot to knot. So a river swells, narrows and leans to one side | Both banks alike would be a string of beads. A shorter wave made round bulbs, as both banks turned aside within one width |
| **A wave's knots are a cell's own numbers,** as bends are: at a node the node's, between two nodes the upper one's. Not a length counted from the mouth | Every region, a client and a server have the same banks without telling each other. A region knows only its piece of a river, and not how far the mouth is |
| **At a node both banks have one number,** and what a reach may be too coarse for is nought there | Two reaches meet to the bit, without a step or a corner |
| **How strong it is changes slowly over the body,** as winding does | Real rivers have calm and lively parts longer than 30 km |
| **At most 1.9 times as wide as usual, or as narrow,** gone over to without a corner | What is near a river is found by how far its water can reach, by stretch: from the waves there, not from the most there can be |
| **Where a river is wide it is shallow, where it is narrow it is deep:** width times depth stays | As much water has to pass. A person can wade a river up to 41 m wide where it swells by a quarter, and one of 23 m only where it narrows by a fifth; before it was 31 m, anywhere. So rivers have fords |
| **The valley keeps the usual width** | It is as wide as the river's bends have made it. By the width at each stretch the ground would leap from one to the next |
| **At 0 every bit is as without it** | Tests hold today's hashes for even banks |

## Side arms and islands

| Decision | Why |
| --- | --- |
| **An arm is a river of its own that leaves a reach and comes back to it** (`RiverNetwork.Arm`). An island isn't made: it is the land that is left between | An arm joins at both ends as any side river does, so waters, beds and banks go over into each other without a rule for it |
| **Stream power against grain says which rivers split:** `ρ g √Q S / 4.7` for sand, `/ 3` for gravel, from `285 · D^0.42` W/m² on, and as often as they do at most from `900 · D^0.42` on. From 8,000 m³/s on size alone does it, in full from 17,000 | [Kleinhans and van den Berg's limits](../research/river-shapes.md#when-a-river-splits), and that the largest rivers of Earth nearly all split. The rule puts the Paraná where it belongs |
| **The slope is the map's, over some 400 km** (`HeldWaters.SlopeOf`) | A river's own level is flat below any low place it has passed, on two thirds of wide rivers' length |
| **At most one arm at a place,** each 1.9 to 9 widths long: two of three short, the others as long as there is room for | Islands on the Paraná are 0.3 to 6.5 km long. More side by side are left for later |
| **Calm and lively parts take turns** (`RiverShape.LivelyAt`), over some 50 km. From arm to arm there is a gap of its own, hardly any in a lively part | One arm to every place that had room, all of nearly one length, looked like a chain from orbit |
| **The island is chosen first,** 2.4 to 4.1 times as long as wide beside a wide arm and 5.4 to 9.2 times beside the thinnest, and the arm goes as far aside as that asks for. The main arm gives way to the other side | With a loop beside a river that takes no notice, or with a thin arm far aside, it looked like a handle |
| **An arm takes 4 to 50% of the water** and has the width for it, 0.2 of the main one's to all of it, most of them thin. The main one has the rest | Together they are wider than one river, as at Goya |
| **None where it might run into something:** near a lake, the sea or a large river that isn't a side river of its own, on a river's first and last reaches, and where the island would be narrower than the river's bends swing | An arm has to come back to its river. Side rivers end at an arm as they do at the river (`RiverEnds`) |
| **Drawn as side rivers are on their last way, all along** | A sample holds a river of each kind, so from afar both stay whole ([water.md](water.md#rivers-the-grid-is-too-coarse-for)) |

**Limits:** an arm stays within one reach of some 10 km, so rivers over 2 km have fewer islands than real ones. None of rivers narrower than a large one. Islands have no shape of their own but what the two arms leave. A river over 4,096 m, as one of 2.7 km may swell to, is drawn that wide from afar. Nothing finer than some 1.6 widths, so no small bays. A river narrower than 10 m has it too where a game asks for such rivers; Earth's numbers begin at 90 m. A bend isn't wider than the way between two, though many real ones are, by up to a fifth.

What it measured and what it costs: [results](../plans/worlds-results-river-banks.md).
