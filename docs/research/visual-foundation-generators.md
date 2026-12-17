# Visual foundation: how close generated vegetation can get

Date: 2026-12-17. Part of [visual-foundation.md](visual-foundation.md). The engine's focus is generated content. Imported meshes stay an option for games, but the Generators should be as good as they can be, and at least a sound base for prototyping. This write-up asks how to push trees, leaves, bark and grass toward realism. [visual-foundation-realism.md](visual-foundation-realism.md) says where generation plateaus against scans.

Tags: [V] read at the source this session, [S] a secondary source or search summary (named), [M] memory, [A] analysis.

## Where we are

[V] From [flora-generators.md](../design/flora-generators.md):

- **Trees:** skeletons by space colonisation for broadleaves and Weber–Penn for conifers, with pipe-model radii. Detail Levels by rule; roots and flare.
- **Leaves:** Leaf Cluster cards on a procedural atlas: splatted leaf shapes in a 1024², 2 × 2 cell atlas.
- **Bark:** generated from noise.
- **Grass:** clump meshes.

The structure is sound. What reads as artificial is two things:

- **Branching:** it follows the attraction-point volume, not a species' growth.
- **Surfaces:** they lack the fine detail of real leaves and bark.

## 1. Branching: from algorithm to species

**Space colonisation's limits:**

- [S] Runions et al. 2007 grow shoots toward attraction points that fill a crown volume (https://algorithmicbotany.org/papers/colonization.egwnp2007.pdf).
- [M] Its artefacts: the crown copies the point volume, branches spread evenly with no apical dominance, and no gravity bends a limb.
- [V] Palubicki et al. used it with a perception radius of 4 to 6 internodes, and found their own model about 3 times faster (https://wp.faculty.wmi.amu.edu.pl/Self-organizing_tree_models_for_image_synthesis.pdf).

**Self-organising trees** [V, Palubicki et al. 2009, same source]:

- **Light:** buds compete for light through a shadow-propagation voxel grid. Each bud casts a pyramidal penumbra 4 to 8 cells deep, on cells about one internode wide.
- **Resource split:** the extended Borchert–Honda model sends light basipetally and resource acropetally. One bias, λ, from 0.46 to 0.54, moves the habit from decurrent (oak-like) to excurrent (conifer-like). Apical control is the main species knob.
- **Shedding:** a branch whose light per internode falls below a threshold is shed. The paper calls this "the key" to tall boles.
- **Tropisms:** tropism changing with age gives late drooping growth.
- **Cost:** 700,000 internodes in 82 s on a 2004 CPU.

**Species architecture:**

- [S] Hallé and Oldeman's 23 architectural models are set by monopodial or sympodial growth and by rhythmic or continuous branching, with reiteration (the tree repeating its own unit) giving old crowns their look (http://oook.info/Plantae/Halle.pdf, https://academic.oup.com/aob/article/99/3/375/2464324).
- [V] Weber and Penn give per-level parameters, several useful rules and four example species (https://www.cs.duke.edu/courses/fall02/cps124/resources/p119-weber.pdf):
  - a rotation near 140° (Fibonacci phyllotaxis);
  - down angles shrinking by order;
  - child radius from the length ratio to a power;
  - a pruning envelope;
  - an up attraction, negative for a willow's droop.
- [V] Unreal 5.7's Procedural Vegetation Editor bundles the same ideas: cycles, phyllotaxy per part, phototropism that sheds unlit branches, beam-deflection gravity, auxin, and the da Vinci radius rule (https://dev.epicgames.com/documentation/unreal-engine/procedural-vegetation-editor-in-unreal-engine).

**What people notice:** [V] ICTree asked 4,000 people over a million image pairs. Branching angles, branch lengths and branch widths decide perceived realism. It publishes a learned realism score for skeletons (https://cphoto.fit.vut.cz/ictree/).

**Crown shyness and stands:** [S] wind abrasion is the leading cause of crown shyness, and shade avoidance matters in some species (https://repository.si.edu/server/api/core/bitstreams/43352c1f-871d-4834-ac84-9510759f92ba/content).

**For us** [A]:

- **Replace colonisation's driver for broadleaves with self-organising growth.** Keep our pipe radii, levels, roots and Leaf Clusters. Run the shadow grid on `DetMath` in a fixed order, so the skeleton stays Gameplay Output with exact hashes.
- **Make species a Recipe of architecture parameters:**
  - axis type (monopodial or sympodial);
  - rhythm;
  - phyllotaxis;
  - angle by order;
  - λ and apical control;
  - tropism weights over age;
  - the shedding threshold;
  - reiteration age.
- **Add a light context to the Recipe** (open, edge, interior), never the real neighbours. A forest-interior tree is then tall and clean-boled and an edge tree leans out, while trees stay instanced and cached.
- **Grade with ICTree's score offline in Preview,** as a report, not a test gate.

## 2. Leaves and Leaf Clusters

**Shape and venation:**

- [S] Runions et al. 2005 grow open or closed venation from auxin sources as the blade expands, with vein width by Murray's law (https://dl.acm.org/doi/10.1145/1186822.1073251).
- [S] Bilsborough et al. 2011 make stable serration from two feedback loops pushing the margin in and out (https://www.pnas.org/doi/pdf/10.1073/pnas.1015162108).
- [S] Leaf generators add age fade, colour by distance from the veins, and insect holes (https://www.academia.edu/61272454/Generating_vast_varieties_of_realistic_leaves_with_parametric_2Gmap_L_systems).

**Appearance:**

- [V] Wang et al. 2005 model a leaf as a slab with thickness, scattering and absorption. The front and back albedos differ, and transmission is diffuse only. Their parameters are fitted from measured reflectance and transmittance (https://www.microsoft.com/en-us/research/wp-content/uploads/2016/02/leaf.pdf).
- [V] Habel et al. 2007 give a cheap real-time translucency model and a way to measure it (https://www.cg.tuwien.ac.at/research/publications/2007/Habel_2007_RTT/Habel_2007_RTT-Preprint.pdf).

**Clusters:**

- [V] SpeedTree models one twig procedurally and views it orthographically. It drops leaves that overlap in camera space and bakes the result into a cluster map with a cut-out mesh (https://docs.unity.com/en-us/speedtree-modeler/10/clusters).
- [V] SpeedTree warns that per-leaf specular is lost to texture resolution and mips. Its fix is outward, unified normals with slight per-leaf variance.
- [V] Houdini's leaf generator prunes leaves by simulated light (https://www.sidefx.com/docs/houdini/nodes/sop/labs--tree_leaf_generator.html).

**For us** [A]:

- **A Leaf Generator** for each species makes:
  - the contour: lobes, serration count and depth, aspect;
  - hierarchical venation;
  - maps:
    - base colour, with vein contrast, a petiole-to-tip gradient, front and back albedo, and age and blemish variation per leaf;
    - normal, from veins and blade undulation;
    - thickness and translucency, masked by the veins;
    - roughness, for the waxy cuticle.
- **A Twig Generator** grows petioles and leaves on a twig by the species' phyllotaxis, with droop and twist. The engine then bakes the twig to the Leaf Cluster atlas through the Impostor baker's raster path, dropping occluded leaves and writing unified normals.
  - Today's atlas splats flat leaf shapes. A baked twig adds parallax, overlap shading and real petiole structure.
- **Resolution:** cells of 512 texels for 0.5 m cards are enough at 1 m ([visual-foundation-content.md](visual-foundation-content.md)). The gain is detail per texel, not more texels.

## 3. Bark

**Growth-driven cracking:** [V] Lefebvre and Neyret 2002 model bark as rings of stiff epidermis and soft fracture elements. Growth is circumferential, so tension opens cracks across it. Cracks start from a weakness map with noise and propagate from neighbouring rings. The result interlaces, leaves narrow strips between close cracks, and changes with age. It is interactive, and the texture step takes under a second (https://evasion.inrialpes.fr/Publications/2002/LN02/).

**Production practice:** [V] Substance artists build bark from layers (https://80.lv/articles/making-bark-procedural-materials-in-substance-3d-designer-marmoset-toolbag):

- scattered plates, chipped by directional warp;
- a height per plate;
- a subtle micro-noise;
- moss in the hollows;
- colour from a gradient map whose palette is sampled from photographs, which serve as reference only.

**For us** [A]:

- **Bark from a fracture simulation** driven by the trunk's radius growth, so a thick old trunk gets wide plates and a young limb smooth bark. Each species sets stiffness, weakness scale and age.
- **Layers on top:** plate height, micro-noise, and moss and lichen by height and aspect.
- **Palettes** from reference statistics, not from shipped photos.

## 4. Grass and meadows

**Ghost of Tsushima's blades:** [V] each blade carries height, width, facing, tilt, bend, side curve, a hash and a type, plus its clump's facing and colour. The blade is a Bézier whose derivative gives the normal. It has rounded normals, thickens at glancing angles, and uses specular anti-aliasing from the clump normal. Clumps are Voronoi cells (https://archive.thedatadungeon.com/ghost_of_tsushima_2020/documents/gdc_2021/gdc_2021_procedural_grass_in_got.pdf).

**Flowers:** [S] flowers read as confetti at 10 m unless grouped into drifts (https://github.com/coen22/com.cone.grass/pull/89).

**Ecology:**

- [V] Deussen et al. 1998 place a meadow from an ecosystem simulation with self-thinning and species competition, separating wet from dry. Sizes are quantised to 7 per variety for instancing (https://www.cs.princeton.edu/courses/archive/spr01/cs598b/papers/deussen98.pdf).
- [V] In a user study, procedural placement was picked as more real 42% of the time against 58% for real placement. Placement gets close (https://dl.acm.org/doi/full/10.1145/3502220).

**For us** [A]:

- the grass system in [visual-foundation-content.md](visual-foundation-content.md#1-grass);
- species blade profiles (width, tip curl, twist);
- blade maps from the Leaf Generator (venation stripes, translucency);
- flowers in drifts from a low-frequency field in the Grass Field;
- flower heads from the Leaf Generator: petals are leaves with another contour.

What production tools reach, where generation plateaus, and how to tune against reality: [visual-foundation-realism.md](visual-foundation-realism.md).
