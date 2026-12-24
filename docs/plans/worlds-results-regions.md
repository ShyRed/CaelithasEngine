# Worlds results: fine ground, region by region

What the spike W0b of the [Worlds phase](worlds.md) measured. Its brief is in [worlds-sessions-base.md](worlds-sessions-base.md#w0b-can-a-region-be-baked-alone), the decision in [ADR 0032](../adr/0032-fine-ground-is-made-region-by-region.md).

**The question:** can the ground around a landing place be made fine from the coarse map alone, always with the same bits, and without visible edges?

**The answer: yes, if neighbouring regions are mixed where they meet.** The bits are equal in every order, a landing takes 1.87 s at worst of its 6 s, and in the review's blind look the pictures with edges couldn't be told from those without. That look was by an AI session; the maintainer then saw no line either. Four limits are missed; each has an issue and a slice below.

**The maintainer's answer** (2026-12-24): "1. Cannot see a line that doesn't belong. 2. A. 3. Looks good. 4. Is ok."

They looked at four sheets, which don't say which picture is which:

1. From orbit, a picture where four regions meet beside one without an edge, for mountains and for lowland: no line seen.
2. Inside a region, which ground they would rather land on: A, the ground with the coarse-slopes rule **off**, as chosen here.
3. Rivers and the planted lake across four regions: fine.
4. The change from coarse to fine ground on the way down: acceptable.

They knew that a yes fixes this way of making detailed ground, and that it is hard to change later because every saved place depends on it.

## What was chosen

- **Squares** of 32 × 32 coarse cells, 384 a body, with fine cells of about 10 km on an Earth-size body.
- **Each region is solved with a margin** of 12 coarse cells (48 fine rows) around it, from the coarse map alone.
- **Within 16 rows of an edge the solves are mixed:** the height is their weighted mean. The weights depend only on where regions lie, and sum to one everywhere, also where three or four regions meet. No region reads a neighbour's finished ground.
- **Rivers from 100 m** keep the coarse map's course and level in every solve, and so do lakes and the sea, so the mixing can't move them.
- **100 steps of erosion, with the fine cell's own water.** The rule that every fine cell erodes with a coarse cell's water is off.

## What was rejected

| Way | What happened |
| --- | --- |
| **The design's way:** fine changes fade out towards the edge, where the ground is the coarse map's (with the coarse-slopes rule) | Ground inside a region keeps 40 to 43% of the slope of a fine map of the whole body. The review's look found a dull region and a line of ridges along its edge. Contrast at the edge also fails on two of seven bodies |
| **The same without the coarse-slopes rule** | Contrast passes on all seven bodies, yet from orbit the review's look found a smooth cross about 40 km wide where four regions meet. Roughness by row then showed it: half of the edges are 27 to 33% too smooth |
| **Regions along watersheds** | Contrast fails on three of seven bodies, with no cure found |
| **A mix over 8 rows** | Edges pass, but hollows pass their limit on four of seven bodies, against two with 16 rows |

## Edges

Nine bodies: Seeds 1 to 8 with 70% sea, and Seed 1 without a sea. Seeds 7 and 8 were first run when the rules were fixed. The numbers compare the ground at an edge with the same cells in a control whose regions are shifted, so no edge is near. The control shares no solve with the ground it judges.

Limits, set beforehand: half of the edges under 15%, 90% under 30%.

| Measure | Worst body, half / 90% | Chance, far from any edge | Verdict |
| --- | --- | --- | --- |
| Contrast of the shading | 0.0 / 5.0% | 0.0 / 1.1% | Pass |
| Roughness, worst four rows | 1.0 / 5.6% | 0.0 / 3.8% | Pass |
| Step across the edge, Seed 2 | 0.9 / 31.8% | 0.3 / **46.5%** | **Over the limit**, but no worse than chance |
| Step across the edge, the other eight | 0.7 / 13.8% | 0.0 / 25.7% | Pass |

**What the measures can see.** Contrast passes a smooth band that is seen in the picture, so roughness by row was added. Roughness passes a hard cut, so the step was added: how much the change from one side to the other differs from the same two cells in the control. On purpose broken, Seed 1:

| Fault | Roughness, half / 90% | Step, half / 90% | Hollows, 95% under |
| --- | --- | --- | --- |
| None | 0.0 / 1.6% | 0.0 / 11.2% | 45 m |
| Hard cut, full margin | 0.0 / 1.6% | 0.2 / **42.3%** | **77 m** |
| Margin of 4 rows, mixed | 11.2 / 18.3% | **48.8 / 86.1%** | **229 m** |
| Margin of 4 rows, hard cut | 4.2 / 8.6% | **86.1 / 206.3%** | **262 m** |
| The design's way without the coarse-slopes rule | **32.8 / 44.4%** | **91.8 / 96.7%** | – |

At the very place where the cross was seen, the rejected way has roughness 27.7 / 45.4% and a step of 92 / 101%; the mix has 0.8 / 3.1% and 0.7 / 5.8%.

With a full margin most edges agree even without mixing, since erosion wears away what the start left. The mix is for the rest.

## The same bits in any order

37 of 37 checks at full length on Seed 1: five places with nine regions each, among them a cube edge and a cube corner, in six orders on 4 threads and two on 1. Two fresh processes gave equal hashes on Seeds 1 and 2. Deliberate faults were caught: a region that favours its own solve, one that starts from a finished neighbour, and one with its own rain. Windows only; W2a's golden hashes bring Linux.

A planted lake 200 km wide, across four regions, keeps one level, and no dry ground beside it lies below that.

## What a landing needs

One region in the middle of a square, two near an edge, up to four at a corner. Erosion only, 10 km cells, on 4 threads with the rest of the pool busy (synthetic load), as NativeAOT on a laptop RTX 3070 (115 W). Worst runs:

| Place | Solves | Time | Bar |
| --- | --- | --- | --- |
| Middle | 1 | 1.53 s | 6 s |
| Edge | 2 | 1.69 s | 6 s |
| Corner | 4 | 1.87 s | 6 s |

A solve allocates 20 MB in the spike. River Network, lakes and Surface Classes come on top.

**Cells of 5 km** were timed only for the design's way, whose margin is smaller: 3.49 s a region on one thread, against 0.60 s at 10 km.

## Limits missed

| What | Measured | Limit | Who |
| --- | --- | --- | --- |
| Flow of rivers of 100 to 300 m at an edge | 61 to 83% within 0.8 to 1.25 of the coarse map's; from 300 m up 94 to 100% | 90% | W5d, [#385](https://github.com/ShyRed/CaelithasEngine/issues/385) |
| Peaks in deserts above the coarse map | 3.1 to 7.7 km at most | 1.4 km ([Earth](../research/real-land.md#peaks-above-the-coarse-map-386), measured a little differently: 2.7 km at most) | W5c, [#386](https://github.com/ShyRed/CaelithasEngine/issues/386) |
| Hollows that the mixing makes | On three of nine bodies 95% are under 62, 119 and 147 m; at most 0.18% of the mixed cells | 50 m | W5c and W5d, [#387](https://github.com/ShyRed/CaelithasEngine/issues/387) |
| Step across an edge, Seed 2 | 31.8% (90% of edges) | 30% | Nobody: chance alone gives 46.5% there |

**Not a missed limit, but open:** finished ground no longer meets the coarse map's height at an edge ([#388](https://github.com/ShyRed/CaelithasEngine/issues/388), W2e).

## Fine against coarse ground

The two differ by 16 to 39 m in the middle and by 204 to 431 m for 95% of the cells. At the `orbit` view's 640 m a pixel from 400 km up, 2 pixels are 431 m from about 135 km away [calc]. So the change from coarse to fine should be over before a player is that low. Desert peaks show from any orbit until they are mended.

**Which ground is right**, answered since by [measured land](../research/real-land.md#the-answer-to-389) ([#389](https://github.com/ShyRed/CaelithasEngine/issues/389)). Mean slopes inside regions are 0.4 to 0.9%, 106 to 121% of those in W0a's fine map of the whole body. Earth's land has 0.85% on the same cells, half of its regions 0.30 to 1.20%. So the steeper ground lies in Earth's range, rather low in it, and 40% of it would be too flat for a whole body. All of this holds for the spike's hardness of 3, which W5b sets against the targets there.

## The code

`spikes/w-region-bake/`, in double with `DetMath`'s arithmetic, built on W0a's `spikes/w-bake-cost/`. Both are deleted; commit 3dda4ee is the last that has them.
