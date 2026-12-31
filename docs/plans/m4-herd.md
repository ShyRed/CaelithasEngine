# B6: a herd that grazes, keeps together and flees

Status: **accepted** on 2026-12-30, parts 1 to 5 built · Slice B6 of [M4](m4-bodies-in-motion.md). Design: [herds.md](../design/herds.md). [M] measured, [calc] reckoned, [A] judgement.

**At the end:** eight hinds graze in the meadow, heads down, a step at a time. Now and then one looks up. They drift on together. When you come nearer heads go up and they walk off; run at them and they trot away, stop at a distance, look back and graze again.

## Decisions of the maintainer (2026-12-30)

- **As shy as in a park:** heads up at 25 m, walking off at 15 m, fleeing at 8 m, or at 20 m if the player runs. Four numbers a game sets; a wild herd is other numbers.
- **Eight, at every Graphics Quality:** the Authority moves them.
- **Trot first.** A gallop needs a back that bends, so it comes with the horse.

## Parts

| # | What | Proves |
| --- | --- | --- |
| 1 | Herd and Steering in Gameplay, a Reach in Animation, eight hinds that graze. Built | Stone walkers that keep together, in the sample; a market place in the tests; a Reach on a hind, a crane and a hand |
| 2 | Shying: looking up, walking off, hurrying off. Built | You walk up to them, then run; sheep that mind a dog and no people, in the tests |
| 3 | A second gait and going over from one to the other, for two legs as well as four: they trot away. Built | The same, faster |
| 4 | Movements at rest: a flick of the tail, an ear that turns, as data for any body with named bones (maintainer, 2026-12-30). Built | They do it while they stand and graze; a stone walker that lifts an arm, in the tests |
| 5 | A person's run, and a foot that lands closer under the body downhill; first an upright walk (maintainer, 2026-12-30). Built | A person |
| 6 | Hinds that differ a little in size, girth and coat; a pale patch on the rump and a tail that stands out from it, reddish with a darker line. Built | A herd, not eight copies |

## Budget

At Low on an AMD integrated GPU, 1280 × 720: at most 0.5 ms on the GPU and 0.2 ms on the main thread for all eight. They take 0.11 to 0.15 ms and 0.1 ms, grazing or fleeing ([creatures.md](../design/creatures.md#what-they-cost)) [M]. So one shape for several far bodies and fewer poses for far ones stay designs, until a game wants a hundred.
