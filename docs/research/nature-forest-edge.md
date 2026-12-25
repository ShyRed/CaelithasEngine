# The forest's edge: Reference Set and rule for #274

Date: 2026-12-25. Status: measured, and built for the sample at Medium and up; Low keeps its gap ([#274](https://github.com/ShyRed/CaelithasEngine/issues/274)). Tags as in [README.md](README.md): [V] verified in the source we read, [S] secondary, [M] unchecked, an estimate, [calc] our arithmetic, [A] our assessment.

A band of bare trunks showed under the canopy along the sample's meadow. What an edge is made of is in [forest-sample.md](forest-sample.md) sections 2 and 5; the photographs are listed in [nature-forest-context.md](nature-forest-context.md) section 4. None is new.

## 1. How much of the wall's foot is leaves

The share of lit foliage (green pixels brighter than a third of the wall's middle) in each tenth of the forest wall's height, from the ground line to the canopy line, both traced by hand [M]:

| Picture | Lowest tenth | Second | Third | Upper seven, mean |
| --- | --- | --- | --- | --- |
| `forest-edge_broadleaf-wall_Ballapete` | 0.31 | 0.48 | 0.55 | 0.70 |
| `forest-edge_meadow-edge_Jebulon`, left | 0.58 | 0.66 | 0.70 | 0.68 |
| `forest-edge_meadow-edge_Jebulon`, right | 0.40 | 0.48 | 0.56 | 0.81 |
| `forest-edge_meadow-spruce_Ballapete` | 0.76 | 0.83 | 0.90 | 0.75 |
| The sample before, High in a cloud's shadow | 0.41 | 0.24 | 0.70 | 0.89 |
| The sample before, High in the sun | 0.23 | 0.12 | 0.49 | 0.69 |
| The sample before, Low | 0.38 | 0.30 | 0.72 | 0.80 |
| The sample now, High in a cloud's shadow | 0.87 | 0.77 | 0.82 | 0.90 |
| The sample now, High in the sun | 0.72 | 0.59 | 0.55 | 0.69 |
| The sample now, Low | 0.38 | 0.29 | 0.64 | 0.80 |

- **The gap was the foot only.** From the third tenth up, the sample had as many lit leaves as the photographs.
- **By eye**, bare trunks filled the lowest quarter to third of our wall and at most a twentieth in the photographs [M].
- The measure compares pictures of one light and one place. It cannot tell a shrub from a low limb.

## 2. What an edge is made of

- Alpine guidance puts a herb fringe of 5 to 10 m, a shrub belt of 5 to 10 m and a mantle of 10 to 20 m before the closed stand [S]. The sample's earlier target was one bush per 12 m² of belt, about 80 per 100 m of edge, and young trees of 6 to 12 m ([forest-sample.md](forest-sample.md)) [A].
- Edge spruces and beeches keep live limbs down to 0 to 2 m on the open side, in five of five photographs [M].
- Beech and spruce grow up in shade; birch does not [M].

## 3. The rule the sample uses [A]

| Part | What stands there | Count at High |
| --- | --- | --- |
| Edge beeches | Their crown starts at 0.1 of the height, not 0.18. The spruce's starts at 0.05 by itself, the birch keeps 0.22 | the same trees |
| Young beeches | An edge beech at 0.45 to 0.7 of its size, 5.4 to 8.4 m, from 4 m before the tree line to 8 m behind it | about 20 per 100 m |
| Tall shrubs | The shrubs at 1.3 to 2.4 of their size, 1.8 to 3.4 m, from 5 m before the line to 7 m behind it | about 120 per 100 m |

- **No new mesh:** each extra tree variant costs a cold start about 1.4 s ([#273](https://github.com/ShyRed/CaelithasEngine/issues/273)), and the scales above still look right from the meadow. Close up, a shrub's leaves are up to 2.4 times too large.
- **No young spruce:** an edge spruce at half its size is a bare pole with a tip. A real one needs a Recipe and a variant of its own ([#456](https://github.com/ShyRed/CaelithasEngine/issues/456)).
- **No young birch:** besides its need for light, a small tree is drawn as an Impostor sooner, and a birch's is much paler than its mesh in shade.
- **The birch's crown stays:** the same leaves over a longer crown left flat fans at its top, worst at Low.
- **None at Low:** the shrubs and young trees took its fast turn from 32.6 to 33.0 ms p95 of 33.3. The lower beech crowns alone close nothing there: with the birches' lowered too, the second tenth had 0.55.
- **Fewer at Medium:** both layers are so dense that their count follows their spacing, so a lower density spaces them wider.

## 4. Targets and their checks

| Target | Range | Checked by |
| --- | --- | --- |
| Lit foliage in the wall's second tenth from the `edge` stop, High | 0.48 to 0.83, the photographs' [M] | sheet, maintainer |
| Young beeches and tall shrubs in a disc of 30 m on the edge | 6 to 25, and 40 to 120 | sample forest test |
| Young beeches' height | 5 to 9 m | the same |
| Neither inside the forest nor on the start's meadow | none | the same |
