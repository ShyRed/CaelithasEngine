# Visual foundation: where generated vegetation plateaus

Date: 2026-12-17. Part of [visual-foundation.md](visual-foundation.md), following [visual-foundation-generators.md](visual-foundation-generators.md): what commercial tools reach, an honest picture of how close generation gets to scans, and how to tune Recipes against real measurements without shipping them.

Tags: [V] read at the source this session, [S] a secondary source or search summary (named), [M] memory, [A] analysis.

## 1. What production tools reach

[V] They all lead with procedural growth:

- SpeedTree keeps scans in a separate photogrammetry group and advises staying procedural as long as possible (https://docs.unity.com/en-us/speedtree-modeler/10/generator-types).
- Unreal's Procedural Vegetation Editor adds extraction from images and manual edits.
- Houdini's Labs tools and EZ-Tree (MIT, https://github.com/dgreenheck/ez-tree) are parameters per level, like ours.

[A] Their visible lead is in species presets tuned by artists, and in leaf and bark maps from photographs, not in the method.

## 2. Where generation gets close, and where it plateaus

| Aspect | How close generation gets [A, from the sources here and in the generators write-up] |
| --- | --- |
| Placement, density and species mix | Close: users barely tell it from real placement [V] |
| Crown silhouette and branching | Close, with self-organising growth, species architecture and shedding. People judge it on angles, lengths and widths [V], which Recipes control |
| Leaf shape, venation, translucency | Close at game distances. The leaf model is well studied and measurable [V] |
| Leaf colour variance and damage | Good with explicit variation layers. Real leaves vary in ways no small model lists |
| Bark at 2 m and beyond | Good with fracture plus layering |
| Bark, roots and old trunks at 0.5 m | **Plateau.** Scars, lichen patches, decay and irregular bases. [S] Practitioners still use scans for hero trunks and roots, even inside SpeedTree (https://magazine.artstation.com/2019/11/creating-beautifully-merged-photogrammetry-trees-with-speedtree/) |
| Grass and ground cover | Close. [S] DICE scanned logs, stumps and ferns for Battlefront, but its grass and foliage were made by hand, being too dense to scan (https://www.gdcvault.com/play/1023272/Photogrammetry-and-Star-Wars-Battlefront) |
| Micro-detail and imperfection overall | The lasting gap. Narrowed by layered weathering and by tuning against reference statistics, never closed |

[A] So the Generators can reach "a convincing game forest at walking distance", which is the reference's level. A scan's close-up uniqueness is out of reach. That is where a game imports a hero asset.

## 3. Tuning against reality without shipping it

- [V] **Fitting:** Stava et al. 2014 fit a 24-parameter growth model to input trees by MCMC (https://cs.purdue.edu/homes/bbenes/papers/Stava14CGF.pdf).
- [S] **Data:** open measurements give targets: Tallo, about 500,000 trees of 5,163 species with height, stem diameter and crown radius (https://pmc.ncbi.nlm.nih.gov/articles/PMC9542605/), and leaf-size data. Check each licence before use.

**Proposal** [A]:

- A species Recipe may name **reference statistics**: height to crown ratio, branch angle by order, leaf length and aspect, serration count, furrow spacing, and colour mean and variance.
- Preview's `--stats` reports the Generator's values beside them, and a comparison sheet places output beside a local reference photograph that is not committed.
- References are tooling only. Blender may render them or prototype a rule, and only the idea is ported.
