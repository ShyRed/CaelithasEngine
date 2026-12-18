# Self-organising growth: the Palubicki model for N7a's broadleaves

Date: 2026-12-18. Research for slice N7a, which replaces space colonisation for broadleaves, building on [visual-foundation-generators.md](visual-foundation-generators.md) section 1 and [flora-generators.md](flora-generators.md). Tags as in [README.md](README.md): [V] read this session in the primary source, [S] secondary or search summary, [M] unchecked, [calc] our arithmetic, [A] our assessment.

Primary source: Palubicki, Horel, Longay, Runions, Lane, Měch and Prusinkiewicz 2009, "Self-organizing tree models for image synthesis", ACM TOG 28(3) ([PDF](https://wp.faculty.wmi.amu.edu.pl/Self-organizing_tree_models_for_image_synthesis.pdf)). "Paper" below means it. Section numbers are its own.

**What the paper does not give** [V]: values for a, b and C; the phyllotaxis and branching angles; the shedding threshold; the tropism weights; and any parameter table. Its Table 1 lists only run times. Every default in "For us" is our own.

## 1. One iteration (paper Fig. 3, sections 4.1 to 4.5)

Each iteration is one growth step. The order is [V]:

1. Calculate the local environment of every bud: light exposure Q and optimal direction V.
2. Determine bud fate: how much resource each bud gets.
3. Append new shoots.
4. Shed branches.
5. Update branch width.

Terms [V, section 3]: a **metamer** is an internode with its leaf and axillary bud. The main trunk has order 0. A lateral bud on an axis of order n starts an axis of order n+1. Growth is **proleptic** (a bud rests until next season) or **sylleptic** (a bud grows in the same season).

## 2. Light by shadow propagation (section 4.1)

All [V].

- Space is a voxel grid. Each voxel (i, j, k) holds a shadow value s, set to 0 at the start of each iteration. j is up.
- A bud in voxel (I, J, K) shades the voxels (I ± p, J − q, K ± p) for q = 0, 1, …, q_max and p = 0, 1, …, q. This is a pyramid, widening downward (Fig. 5).
- Each affected voxel gets **Δs = a · b^(−q)**, with a > 0 and b > 1 user-defined.
- Light exposure of a bud B in voxel (i, j, k): **Q = max(C − s + a, 0)**. C is "a constant representing full exposure". The +a cancels the bud's own shadow at q = 0, so a bud nobody shades has Q = C.
- Optimal direction V: either the **negative gradient of s**, or the neighbouring voxel with the lowest s inside the bud's perception volume (the paper offers both and does not say which it used).
- Values [V, section 6]: grid about 200 × 200 × 200 for big trees, **cell edge about one internode length**, **q_max 4 to 8 layers**. a, b and C are not stated.
- Reading note [A]: the text gives the pyramid's cell offsets as (±p, −q, ±p) with p ≤ q. We read it as the filled pyramid, every offset with |dx| ≤ q and |dz| ≤ q, since Fig. 5 draws a solid one. Check against Fig. 5 before relying on it.

The paper's other light model is space colonisation (Q = 1 or 0, V = the normalised sum of unit vectors to the bud's markers; perception angle θ about 90°, occupancy radius ρ = 2 internodes, perception distance r = 4 to 6 internodes) [V]. It is about three times slower at similar tree sizes [V, section 6]. Its binary Q "would cause branches to be shed immediately after they stop growing", so shedding suits shadow propagation [V, section 4.4].

TreeSketch (Longay et al. 2012) restates it with a "vigor" signal and a voxel edge equal to the bud's perception radius [S] ([page](https://algorithmicbotany.org/papers/TreeSketch.SBM2012.html)). Its UI names are apical dominance, bud light sensitivity, branch drop threshold and gravimorphism [S] (search summary). The TreeSketch PDF and Palubicki's thesis could not be fetched here, so their numbers are [M].

## 3. Bud fate: extended Borchert–Honda (section 4.2)

All [V].

- **Pass 1, basipetal.** Q flows from the tips to the base. Each internode stores the sum of Q of everything above it. At a branching point the main axis holds Q_m and the lateral Q_l, and Q = Q_m + Q_l.
- **Base resource.** v_base = α · Q_base. α is a coefficient of proportionality. Fig. 7 uses **α = 2**.
- **Pass 2, acropetal.** At a branching point with incoming resource v:
  - **v_m = v · λ·Q_m / (λ·Q_m + (1 − λ)·Q_l)**
  - **v_l = v · (1 − λ)·Q_l / (λ·Q_m + (1 − λ)·Q_l)**
- λ ∈ [0, 1]. λ > 0.5 favours the main axis, 0.5 is neutral, λ < 0.5 favours the lateral.
- **Metamers.** n = ⌊v⌋ metamers from a bud. Their internode length is **l = v / n**.
- **Range of λ** [V, Fig. 7]: 0.46 to 0.54 in steps of 0.02 moves the form from decurrent to excurrent. No per-species table.

Consequences [calc]: with n = ⌊v⌋, l = v/n lies in [1, 1 + 1/n), so l is in units of a base internode length, and a bud with v < 1 makes no metamer. The paper does not say whether the fraction is carried over [M].

## 4. Priority model (section 4.2), alternative

[V] It works on whole axes, not single branching points.

1. Light and bud counts flow basipetally. Each axis stores the average light of each supported branch (total light divided by its bud count).
2. Branches are sorted by that average into a priority list. Single buds count as one-metamer branches. **Apical control is simulated by putting the terminal bud first, whatever its light.**
3. v_i = v · Q_i·w_i / Σ_j(Q_j·w_j), with weights w_1 … w_N from a piecewise-linear function (Fig. 8c) of list position.
4. v_base = α · Q_base as before.

Fig. 9 uses w_max = 1, w_min = 0.006 and a break parameter κ = 0.5 or 0.35 (smaller is more excurrent) [V]. The exact piecewise shape (Fig. 8c) is [M]. Removing apical control at different ages gives different forms; removing it early in the trunk turns an excurrent young tree into a decurrent old one (Figs. 10, 11) [V]. We keep BH, and copy the priority model's idea as a λ that falls with age [A].

## 5. New shoot direction (section 4.3)

[V] A new metamer's direction is the weighted sum of three vectors:

- the **default direction** (terminal buds keep their supporting internode's direction; lateral buds use phyllotaxis and the branching angle to the parent);
- the **optimal direction V**, weight **ξ**;
- the **tropism vector** (gravity-up or down), weight **η**.

Normalise the sum. Fig. 12: upward η with small ξ gives upright growth; downward η spreads branches; strong downward η with strong ξ gives gnarled decurrent forms. Changing η over time (Fig. 13, drooping late) or with branch order (Fig. 20, centre) gives more forms [V]. The paper gives no η, ξ values, branching angle or divergence angle [V]. The default weight on the previous direction is 1 in the usual reading [A].

## 6. Shedding (section 4.4)

[V] After Takenaka 1994 and Měch and Prusinkiewicz 1996: the total light a branch gathers is compared with its size in internodes. If the ratio falls below a threshold, the branch is a liability and is shed. The paper says shedding "is the key to the formation of tall boles" (Fig. 14). The threshold value and the exact evaluation point beyond step 4 of section 1 are not given [M]. Branch light here is the basipetal sum from section 3 [A]. Shed branches should be removed before width is updated.

## 7. Branch width (section 4.5)

[V] Pipe model (Shinozaki 1964): d^n = d_1^n + d_2^n at each branching point, d for the internode below, d_1 and d_2 above. **n is "usually between 2 and 3"** (after Macdonald 1983). Each leaf starts a base diameter. **Width is not reduced when branches are shed**, so a tree needs a memory of past leaves and branches [V]. The pipe rule replaces our Weber–Penn ratio power for these trees [A].

## 8. Examples and cost (sections 6, 7; Table 1)

[V] On a 2.4 GHz Pentium 4:

| Figure | Steps | Internodes | Time |
| --- | ---: | ---: | ---: |
| 10 left | 106 | 700,000 | 82 s |
| 10 centre | 90 | 642,000 | 60 s |
| 10 right | 68 | 225,000 | 21 s |

Trees run from about 1,000 metamers (young, Fig. 14) to 700,000. [calc] That is 8.5k internodes a second, about 117 µs each, on the old CPU, with iterations averaging 6.6k internodes.

## 9. Weber and Penn rules worth keeping on top

[V, read in an earlier session; the PDF was not reachable again here] ([paper](https://www.cs.duke.edu/courses/fall02/cps124/resources/p119-weber.pdf), [our write-up](flora-generators.md)):

- **Rotation** near 137.5° to 140° between children on a parent (Fibonacci phyllotaxis).
- **Down angle** (branch angle from the parent) shrinks by order: wide at the trunk, narrower on twigs.
- **Pruning envelope** clips growth outside a profile; the paper's PruneRatio and power curves are [M] in numbers.
- **Up attraction** bends growing tips upward, negative for a willow.
- **Child radius** from the length ratio to a power (we keep this for roots and conifers).

The self-organising model has no envelope and no phyllotaxis of its own, so these supply lateral bud placement [A].

## 10. Unreal 5.7 names

[V] ([Procedural Vegetation Editor](https://dev.epicgames.com/documentation/en-us/unreal-engine/procedural-vegetation-editor-in-unreal-engine), names only). Grower node: **Cycles**, **Phototropism**, **Gravity**, **Auxin**, **Phyllotaxy**, **BranchPhyllotaxy**, **BranchPhyllotaxySameAsTrunk**, **Foliage** (the mesh used for light). Other nodes: **Carve**, **Trim Outside / Inside**, **Rotate Branches**, **Gravity** (Post Growth Modifier). No parameter named branch angle; Phyllotaxy covers it. Our Recipe fields should say: cycles, phototropism, gravity, auxin (apical control), phyllotaxy, shedding.

## What N7a built [A]

`SelfOrganisingGrowth` follows sections 4.1 to 4.5 with these choices, tuned against the Reference Set ([nature-growth-reference.md](nature-growth-reference.md)) and Preview sheets; measured results are in [nature-results-trees.md](../plans/nature-results-trees.md).

| Choice | Value | Why |
| --- | --- | --- |
| Cell | one internode (`SegmentLength`, 0.3 m) | the paper's |
| Shadow | a = 1, b = 2, q_max = 5, filled pyramid, integers (a = 4,096) | exact add and lift in any order, so shedding and hashes agree on every CPU |
| C | 16 a, over `LeafShade` (1 broadleaf, 0.5 birch) | 3 a shaded the crown dark in 7 cycles and left 300 internodes; 16 a gives 1,000 to 5,000. A birch's sparse, small-leaved crown at 1 kept leaves only on its top third (crown ratio 0.48); at 0.5 it keeps 0.56 |
| V | least-shadow neighbour in the bud's half-space, the most aligned on a tie | the paper's second option; no gradient noise |
| α | 2 | Fig. 7 |
| λ | `ApicalControl`, 0.5 | neutral, as for a decurrent beech |
| Shoot | ⌊v⌋ internodes of v / ⌊v⌋ steps, at most 2 | the paper's rule, capped so the leader climbs about 0.6 m a cycle and the crown gets 20 to 25 cycles |
| Shedding | lateral branch with Q / internodes under `ShedThreshold` (0.2 broadleaf, 0.15 birch), repeated until none | guarantees every surviving limb is over the threshold |
| Tropism | `Phototropism` 0.3 moving to `LatePhototropism` (0.3); `Gravitropism` 0.15 moving to `LateGravitropism` (−0.05 broadleaf, −0.3 birch), both as the tallest shoot nears the height | age-dependent droop, Fig. 13 |
| Branching | `BranchAngle` 0.8 rad broadleaf, 0.6 birch; divergence 137.5° | Weber and Penn's rotation |
| Envelope | the Recipe's crown ellipsoid, its lower half a cylinder to the ground, as cells with no light | Weber and Penn's pruning envelope, as light, so limbs bend away from it |
| Stand | `StandShade` × (1 − e^(−2.5 · depth / leader height)) taken from each layer's light, measured from the layer's top so the leader stays lit | neighbours as tall as the tree; crown ratio in a closed stand 0.42 broadleaf, 0.48 birch, against 0.47 to 0.50 and 0.45 to 0.65 measured |
| Width | pipe model on the surviving limbs, scaled to `TrunkRadius` | no memory of shed wood; the Recipe fixes the trunk anyway |

Not built: the priority model, reiteration, species architecture and light context by name (N7b), phantom neighbour crowns (a light falloff by depth replaces them).
