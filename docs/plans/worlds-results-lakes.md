# Worlds results: lakes

What W5g of the [Worlds phase](worlds.md) built and measured. The design is in [lakes.md](../design/lakes.md), the brief in [worlds-slices-later.md](worlds-slices-later.md#rivers-and-lakes), sources in [the research](../research/lakes.md).

## First part: how full a lake is

`LakeStage` works out where water stands on the coarse map, for a body that asks for it (`Lakes.Natural`). **No body changes:** it isn't one of a Bake's stages yet, and unless asked for every hollow stays full.

**What nine bodies come to,** coarse maps of 256², worked out before the stage was made of it, with the same sums. Percent of land:

| Body | Every hollow full | Lakes that run over | Water in dry basins | Bed for 3 times the water | Land that drains inland | Dry basins: all, with less water than a cell |
| --- | --- | --- | --- | --- | --- | --- |
| Like Earth, Seed 1 | 3.0 | 0.9 | 0.24 | 0.7 | 18 | 177, 145 |
| Seed 47 | 1.7 | 1.4 | 0.12 | 0.3 | 2 | 42, 21 |
| Seed 338112 | 1.6 | 0.9 | 0.20 | 0.6 | 7 | 65, 37 |
| Seed 47, a quarter of the rain | 3.0 | 1.3 | 0.16 | 0.4 | 18 | 243, 204 |
| Seed 47, 20% sea, 27 °C | 4.1 | 1.8 | 0.35 | 1.1 | 27 | 656, 576 |
| Seed 47, no sea, 0.3 m of rain | 13.0 | 0.8 | 2.3 | 6.8 | 100 | 1,068, 659 |
| Seed 47, 3 m of rain | 1.5 | 1.5 | 0.01 | 0.03 | 0.1 | 2, 0 |
| `Frozen`, Seed 47 | 10.7 | 10.7 | 0 | 0 | 0 | 0 |

- **Near Earth without fitting:** 1.1 to 1.6% of land under water on the three like Earth, where Earth has 1.8, and 2 to 18% that drains inland, where Earth has about 20.
- **The ninth body has no rain.** There the trial left 34 full lakes in frozen country, where the air takes nothing. So a lake that gets no water is dry.
- **Routed one to seven times,** four on the bodies like Earth, and no basin was left out of balance.

**Not measured yet:** the stage's time.

## Second part: lakes in the ground

`LakeStage` is one of a Bake's stages, and the lakes every region holds shape the ground, its rivers, its liquid and its classes ([lakes.md](../design/lakes.md#lakes-in-the-ground)). **No body changes unless it asks:** its layers, its ground and its keys stay to the bit.

**What tests found that trials on paper hadn't:**

- **A shore 8.5 m under water:** a lake 300 m lower near by had a small say in the ground. Where one has water, no other has any now.
- **A wall 54 m high in a small moon's lake,** at one of 60,000 places: a dry basin's bed reached up to a full lake, and each had its own level. A bed's cells of 10 km beside another lake hold no water now.
- **Amounts out of whole numbers** past 40.7 m of water a year over a whole body. A cell gives or loses 40 m at most.
- **A steep volcano of the usual width in a lake is an island 30 km wide.** One 12 km wide stands in the water with all of its shape.

**Rivers and lakes:** on a full map (256², like Earth) over 100 large rivers come into a lake or leave one, and at most one in 50 has a step at the shore. On maps of 64² only 13 to 18 do, too few to go by.

**Drawing** has no new shader and no new pass, but a body with lakes has water in more Nodes. No planet of the sample's menu asks for lakes, so nothing a player sees costs more. That cost is measured when the first of them does, together with water by quarters ([#614](https://github.com/ShyRed/CaelithasEngine/issues/614)): water's two passes are the dear part on an AMD integrated GPU (RDNA 2).

### What it costs

Nothing else running, 2 Generation threads, without the Asset Cache, Seed 1 (2026-12-30, a desktop with an RTX 5090; no GPU in use). One launch each of the final code with the balance on, and one without:

| Body | Lakes | Whole Bake | `LakeStage`, both maps | Heap at its peak | Heap after |
| --- | --- | --- | --- | --- | --- |
| Home's size (6,915 km) | full, as today | 5.98 s | 1 ms | +244 MB | +91 MB |
| | balance on | 6.06 s | 0.16 s | +282 MB | +93 MB |
| Small moon (398 km) | full, as today | 6.18 s | 1 ms | +244 MB | +101 MB |
| | balance on | 6.36 s | 0.09 s | +264 MB | +102 MB |

- **Time:** the stage takes 2.6% of the Bake on the home's size and 1.5% on the moon. The whole Bake varied by more than that from launch to launch: 6.02 to 6.14 s and 6.25 to 6.36 s over three with the balance on. A body that doesn't ask pays 1 ms at most.
- **Memory:** 38 and 20 MB more at the peak. It was 67 and 24 MB until the balance borrowed its arrays from the run (`GenContext.Rent`) instead of making new ones each round.
- **Laying the lakes out** for exact ground takes 34 ms on one thread and 2.6 MB. The first way took 344 and 202 ms, as it went up all levels of Nodes from each cell.

**Not measured:** a Surface Chunk's time beside a lake.

### What it looks like

Two lakes in dry basins and one without water, on the body of Seed 5 (`--body 5:lakes`), at eye height, 300 m, 1 km and 1.7 km, at High and Low. Not yet held against photographs.

- **Shores have bays, spits and shallows where the land has hills,** and are one long curve where it is flat. The ground rises by 1 to 2 m in the first 200 m and 3 to 15 m in the first kilometre. High and Low have the same shore.
- **A dry basin hardly shows:** its bed is one coarse cell, 40 km, about 100 m deep, and has no salt flat yet.
- **A lake's dry rim doesn't show:** a `--body` run draws the home's ground everywhere, whatever the Climate.
