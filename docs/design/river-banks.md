# How a river's banks run

Status: uneven banks built, for all rivers; arms and islands planned · Package: `CaelithasEngine.Procedural` (`Rivers`, `RiverBanks`, `RiverReach`, `RiverStretches`) · Extends [river-network.md](river-network.md)

A river's course and its water come from the ground and the rain. How its banks run beside that course is this page: how much it swells and narrows, and later where it splits. All of it is Gameplay Output. It changes no map and no Bake stage: it is worked out where a river is laid out.

**What a game sets** (`BodyRecipe.Rivers`): `Unevenness`, 1 for rivers as on Earth, 0 for canals with even banks, 3 at most.

## Uneven banks

| Decision | Why |
| --- | --- |
| **The width changes by a fifth of its mean over 30 km in the middle, for rivers of every width,** by a tenth on calm stretches and a third on lively ones | [Measured on Earth's rivers](../research/river-shapes.md#width-along-a-river). With one width from end to end they looked like pipes, the wide ones from orbit most of all |
| **Each bank has waves of its own,** four of them, 24, 8, 3 and 1.6 widths from knot to knot. So a river swells, narrows and leans to one side | Both banks alike would be a string of beads. A shorter wave made round bulbs, as both banks turned aside within one width |
| **A wave's knots are a cell's own numbers,** as bends are: at a node the node's, between two nodes the upper one's. Not a length counted from the mouth | Every region, a client and a server have the same banks without telling each other. A region knows only its piece of a river, and not how far the mouth is |
| **At a node both banks have one number,** and what a reach may be too coarse for is nought there | Two reaches meet to the bit, without a step or a corner |
| **How strong it is changes slowly over the body,** as winding does | Real rivers have calm and lively parts longer than 30 km |
| **At most 1.9 times as wide as usual, or as narrow,** gone over to without a corner | What is near a river is found by how far its water can reach |
| **Where a river is wide it is shallow, where it is narrow it is deep:** width times depth stays | As much water has to pass. A person can wade a river up to 41 m wide where it swells by a quarter, and one of 23 m only where it narrows by a fifth; before it was 31 m, anywhere. So rivers have fords |
| **The valley keeps the usual width** | It is as wide as the river's bends have made it. By the width at each stretch the ground would leap from one to the next |
| **At 0 every bit is as without it** | Tests hold today's hashes for even banks |

**Limits:** nothing finer than some 1.6 widths, so no small bays. A river narrower than 10 m has it too where a game asks for such rivers; Earth's numbers begin at 90 m. A bend isn't wider than the way between two, though many real ones are, by up to a fifth.

What it measured and what it costs: [results](../plans/worlds-results-river-banks.md).
