# Worlds results: the River Network

What W5d of the [Worlds phase](worlds.md) built and measured. The design is in [river-network.md](../design/river-network.md), the brief in [worlds-slices-later.md](worlds-slices-later.md#rivers-and-lakes), the Reference Set in [river-shapes.md](../research/river-shapes.md).

**So far: a body's large rivers.** The smaller ones of each region follow.

## Against the brief

| Done when | Result |
| --- | --- |
| Every river reaches a sea or a lake | @DRY@ |
| Discharge adds up at each junction | In whole units, and where a river leaves a coarse cell it is the coarse map's to the unit (test) |
| Widths and bends lie in the Reference Set's range | Yes, [below](#winding) |
| Each tier stays within the sizes | 1.0 to 1.4 MB a body, 4.9 MB with 5 m of rain, of 5 MB |
| The level never rises | At any place of any reach (test) |

## Winding

Measured as the dataset was: Seeds 1, 7, 47 and 338112 with Earth's settings, large rivers from source to mouth, length over straight distance:

@TABLE@

## Cost

| | |
| --- | --- |
| Once a body, after its waters are laid out | @MS@ ms on one thread, in one piece |
| With 5 m of rain | 20 ms |
| A reach and one place on it | some 450 ns |

## What the first tries got wrong

| | |
| --- | --- |
| Bed plus depth as the level, as planned | Water would have stood over its banks: ground beside a held river is kept above the held level and no higher |
| Bends worked out for the winding of a plain sine | Bends that lean are longer, and rivers wound twice as far as on Earth |
| Each cell's winding by its own hash | On Earth a stretch resembles the next one |
| A river that finds only another's bed counted there as well | Then that river lets out less than it takes in. It now ends there and adds nothing: 17 to 33 steps a body |

## Limits

- **Beside a lake that stands higher than its banks** a river is raised to the lake's level: 11 to 111 nodes a body, by up to 57 to 189 m. The water stands above the ground there until lakes get their shores (W5g).
- **Hairpins:** where a river turns back over the cell beside it, up to two places a body, its curve has a sharp tip.
- **No river has arms,** and rivers over 1.2 km have no bends of their own.
- **Under 90 m there are no numbers.** Such rivers wind as those of 90 to 150 m.
