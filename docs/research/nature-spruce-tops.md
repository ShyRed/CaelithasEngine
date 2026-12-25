# Spruce tops: research and Reference Set for #275

Date: 2026-12-25. Status: measured, and built for the spruce's top ([#275](https://github.com/ShyRed/CaelithasEngine/issues/275)). Tags as in [README.md](README.md): [V] verified in the source we read, [S] secondary, [M] unchecked, an estimate, [calc] our arithmetic, [A] our assessment.

The spruces of the sample's forest read as lumps on a pole from 100 m on. The species' architecture is in [nature-species-architecture.md](nature-species-architecture.md), the photographs in [nature-species-reference.md](nature-species-reference.md) and [nature-forest-context.md](nature-forest-context.md); all are CC0 and none is new.

## 1. How wide a spruce's top is

Foliage against the sky, measured on the photographs by a brightness threshold: the outline's width in each twentieth of the tree's height below the tip, over the height. The tree's height in the picture is itself an estimate where the foot is hidden, so each number is good to about a quarter [M].

| Crown | 0 to 5% | 5 to 10% | 10 to 15% | 15 to 20% | 20 to 25% |
| --- | --- | --- | --- | --- | --- |
| Stand, `spruce_crownstand_AnRo0002-3` | 0.05 | 0.18 | 0.26 | 0.30 | 0.33 |
| Stand, `spruce_crownstand_AnRo0002-5` | 0.10 | 0.20 | 0.22 | 0.26 | 0.28 |
| Edge, `forest-edge_meadow-spruce_Ballapete`, left | 0.03 | 0.10 | 0.16 | 0.18 | 0.19 |
| Edge, the same, middle | 0.06 | 0.13 | 0.18 | 0.19 | 0.20 |
| Edge, the same, right | 0.02 | 0.09 | 0.13 | 0.16 | 0.17 |
| Open, `spruce_crownopen_Gb892` | 0.04 | 0.10 | 0.15 | 0.19 | 0.22 |
| Open, `spruce_crownopen_AnRo0002` | 0.02 | 0.08 | 0.15 | 0.19 | 0.20 |

- **A shoulder, not a cone:** the outline widens fast over the first 15% and slowly after it. A straight cone as wide as these at 20 to 25% would be only about two thirds as wide as they are at 5 to 10% [calc].
- **Dense:** foliage fills 0.69 to 1.0 of the edge crowns' outline and 0.52 to 0.87 of the open ones' [M]. Sky shows between whorls only in the top few metres.
- **No bare stretch:** in no crown does the outline narrow again below the tip.
- `spruce_crownopen_Wcarter` is left out: a birch and a wire cross its top.

## 2. What ours did

The same measure on Level 0 meshes, four Seeds each, Tree Generator Version 6:

| Crown | 0 to 5% | 5 to 10% | 10 to 15% | 15 to 20% | 20 to 25% | 25 to 30% |
| --- | --- | --- | --- | --- | --- | --- |
| Open | 0.01 | 0.03 | 0.04 | 0.01 | 0.01 | 0.07 |
| Edge | 0.02 | 0.05 | 0.06 | 0.02 | 0.01 | 0.04 |
| Interior | 0.03 | 0.06 | 0.09 | 0.10 | 0.11 | 0.12 |

- **Open and edge: a bare pole under a tuft.** No limb was left on the trunk between 75% and 85% of the height. A whorl's limbs are short while they are young and stand in the shade of the whorls just above, so their light per internode falls under `ShedThreshold`, and a shed limb never comes back. By the time the crown above has moved on, the whorl is gone. The approved N7b Contact Sheet shows it too.
- **Interior: whole but slim.** The crown's envelope was a straight cone, and the limbs' short internodes (0.3 of a step) fell behind the leader.
- **Not the cause:** the leaf cards' count or size, or the distance between whorls, as the issue supposed.

## 3. The rule [A]

Three fields of the `TreeRecipe`, set for the spruce only; at their defaults a tree grows as before.

| Field | Spruce | What it does |
| --- | --- | --- |
| `KeptTop` | 0.4 | No limb on the trunk is shed in the top 40% of the height, and its needles count in full |
| `TopVigour` | 1.6 | Limbs and twigs there grow internodes 1.6 times as long, fading to 1 over as much height below |
| `Shoulder` | 2.3 | The conical envelope's top half is fuller than a straight cone |

Real spruces hold their needles for years in the shade of the whorls above, so a young whorl is not lost for being dark for a season [A].

Tried and dropped: a hard end of the vigour, which gave stand-grown trees an umbrella on a pole; `KeptTop` 0.3, which left a thin stretch in open trees; `TopVigour` 1.75 with a smaller shoulder, which left a sparse one.

## 4. Targets and their checks

| Target | Range | Checked by |
| --- | --- | --- |
| Leaves' span in each twentieth of the height from 10% to 30% below the tip, open, edge and interior | at least 0.09 H; 0.13 to 0.33 H for the outline in the photographs [M] | tree crown property rows |
| Interior live crown ratio and crown radius | unchanged: 0.62 to 0.75 [V], at least 0.08 H [M] | the same rows |
| Branch angles, lengths and widths by order | unchanged, `SpruceTargets` | branch target rows |
| Spire from 100 to 300 m | as the edge and stand photographs | sheet, maintainer |
