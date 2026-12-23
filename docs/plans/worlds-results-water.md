# Worlds results: water

What the water lane of the [Worlds phase](worlds.md) built and measured, from W1b on. The slices are in [worlds-sessions-base.md](worlds-sessions-base.md#w1-liquid-and-the-sea).

## W1b. The sea, drawn

**Built** ([water.md](../design/water.md#drawing-the-sea), research [sea-drawing.md](../research/sea-drawing.md)):

- The terrain's Nodes are drawn a second time, lifted to the liquid's level with the ground's morph, opaque and in the depth pre-pass. It follows any level and any `LiquidKind`, and a body without liquid draws none. This closes [#356](https://github.com/ShyRed/CaelithasEngine/issues/356): a Node has bounds for its liquid, and selection judges it by what shows.
- Photoreal reflects the sky with its clouds, colours the water by depth over the known floor, and breaks the sun's path into glints. Anime draws three flat tones, hard foam and hard sparkles.
- The sample has `--stop coast`. The walker stands on the higher of ground and sea until M4 has swimming.

**The look** took two rounds. The first left Photoreal's open sea dark and violet and its glints streaked. The causes: the reflected sky was one share of cloud for every height, about 20% too dark, and its clouds lacked the blue air in front of them; the ripples were 16 endless waves that drew a grid; and TAA took the water for still. Water at the horizon went from 0.31 of the sky above it to 0.37. `LiquidKind.Water`'s back-scatter is an art choice, a coast's water at six times a clear open sea's.

**Measured** on a laptop RTX 3070 (115 W): High, 67% to 1920 × 1080, TAA, SDR, uncapped, still camera, 12 s windows. Water is the two pre-pass parts and the shading together.

| Water, p50 | Photoreal | Anime |
| --- | --- | --- |
| `coast` | 0.61 ms | 0.61 to 0.62 ms |
| Open sea, `coast` 300 m further on, facing 40° | 0.80 ms | 0.80 ms |
| `edge`, no water in sight | 0.033 ms | – |

- **`coast`, p95, against 1.0 ms:** it depends on the counting. From each Frame's sum, in one Photoreal run of 2,744 Frames, it is 0.68 ms, and 0.1% of the Frames took more than 1.0 ms. In the standard reports, both presets, the parts' own p95 add up to 1.1 to 1.4 ms. The difference is a pulse of about 0.5 ms that falls on whichever pass is running, also on the base; its cause is unexplained ([#366](https://github.com/ShyRed/CaelithasEngine/issues/366)).
- **A View without water** paid 0.19 ms at first. The horizon test took the lowest sea floor for the ball that hides things, so the sea drew up to 1,000 km away with the horizon at 60 km. Testing the sea's thin sheet against the sea itself also took 0.2 ms off `coast`.
- **Against the base** the GPU Frame at `edge` is 0.11 to 0.14 ms slower at p50. The water is 0.033 ms of it. `GrassDraw` is 0.045 ms slower, on a world without a sea too, and the rest is close to the noise ([#366](https://github.com/ShyRed/CaelithasEngine/issues/366)). That is over the 0.05 ms the slice allowed; the maintainer accepted it, with the unexplained part as a follow-up.
- **The shoreline** in a 12 s walk along the beach (Anime, 360 Frames, 25 rows): each Frame it lies 0.13 px off the smooth path between its neighbours (median of the rows), 0.28 px in the worst Frame. `MotionTests` holds the drawn crossing within a pixel of its CPU twin while Nodes morph.

**Left:**

- The horizon under a cloudless sky is darker than in photographs ([#362](https://github.com/ShyRed/CaelithasEngine/issues/362)).
- The sky's harmonics lack the air in front of clouds, so they light the ground too warm ([#363](https://github.com/ShyRed/CaelithasEngine/issues/363)).
- FSR may smear the glints ([#364](https://github.com/ShyRed/CaelithasEngine/issues/364)).
- Single clouds in the reflection, shadows on the sea floor, waves that run up the beach and sand that darkens when wet ([#367](https://github.com/ShyRed/CaelithasEngine/issues/367)).
