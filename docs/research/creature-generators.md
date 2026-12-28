# Creature Generators, and a first figure

Date: 2026-12-27. Question: how should the engine make Creatures from a Recipe that look photoreal, which Creature comes first, and what can the first person-shaped figure be? Humans are covered in [procedural-humans.md](procedural-humans.md) and the [humans index](index-humans.md); this note adds only what is new. Design today: [procedural.md](../design/procedural.md#creatures-vehicles-buildings), [animation.md](../design/animation.md).

Tags: [V] read at the source this session (a fetch tool's extraction or the paper's text); [S] a secondary source or a search summary; [M] memory; [C] calculated; [A] our assumption or judgement. Licence lines are not legal advice.

## Answer in short

- **Build the mesh from the skeleton; take skin weights from that construction.** No auto-rigger. [A]
- **Shape with lofted profiles and smooth union in our SDF block** (surface nets, as for [rocks](rock-generators.md)). A bare tube or metaball skin looks like clay. [A]
- **First Creature: a red deer hind** (no antlers, mane or tack) at 10 to 80 m. The same plan then makes M4's horse ([roadmap](../design/roadmap.md)). [A]
- **No strand fur at first.** [A]
- **Take gait from dynamic similarity** (Froude number); it matches a measured warmblood within a few percent. [C]
- **First figure: hooded or helmed, from generated parts,** with Quaternius (CC0) as the stopgap. [A]
- **Do not use SMAL or SMPL (non-commercial) or SAM 3D Body (unclear).** MHR and Anny are permissive but bring no clothes or hair.

## 1. Creatures from a Recipe: published methods

| Method | What it delivers | What looks bad or limits |
| --- | --- | --- |
| Spore parts, "Rigblocks" (Choy et al. 2007) [[V]](https://www.cs.cmu.edu/~ajw/s2007/0248-Rigblocks-slides.pdf) | A body mesh from metaballs on an edited spine. Artist parts with handle-driven deformation attach to it. Baked to one texture, one material, with Detail Levels | Needs many hand-made rigged parts. One metaball skin: separately moving limbs can web together [[S]](https://chrishecker.com/My_Liner_Notes_for_Spore) |
| Spore animation (Hecker et al. 2008) [[V]](https://doi.org/10.1145/1360612.1360626) | Clips authored on meaning ("front left foot"), solved by IK on any body. About 0.2 ms a frame for one creature of 25 body parts on a Pentium-M | Pass rate about 90% over hundreds of creatures. No notion of body volume, no self-collision |
| No Man's Sky [[S]](https://en.wikipedia.org/wiki/Development_of_No_Man%27s_Sky) | Hand-made skeletons and skins, parts mixed, bones scaled within limits | Content-heavy. Mixed parts often read as assembled [A]. No first-party GDC talk on creatures found |
| Convolution surfaces (Bloomenthal, Shoemake 1991) [[S]](https://www.bloomenthal.com/JBloom/pdf/CSurfFinal.pdf) | Smooth skin around line skeletons | Swells at branches [[S]](https://webhome.cs.uvic.ca/~blob/pdf/2004_cgi_tree_modeling.pdf); close parts merge |
| B-Mesh (Ji, Liu, Wang 2010) [[S]](https://onlinelibrary.wiley.com/doi/10.1111/j.1467-8659.2010.01805.x) | Skeleton plus balls to a mostly-quad base mesh whose edge flow follows the bones | A blockout, not a finished animal [A]. Blender's Skin modifier is similar; it is GPL, so copy no code |
| Infinigen creatures (Princeton 2023) [[V]](https://ar5iv.labs.arxiv.org/html/2306.09310) | A genome tree of parts. Body and head are NURBS with randomised centre line and cross-sections, fitted to animal photos. Legs place muscle tubes. Carnivore, herbivore, bird, beetle, fish. Joint limits, IK targets, gait cycles, fur, cloth-simulated skin | Offline: whole scenes average 16M polygons and about 3.5 h for a 1080p stereo pair. Per-creature cost not found. BSD 3-Clause [[V]](https://github.com/princeton-vl/infinigen/blob/main/LICENSE) |
| SMAL animal model | Fitted shape space from scans of toy animals | **Non-commercial only** [[V]](https://smal.is.tue.mpg.de/license.html). Not usable |

What this means for us [A]:

- Infinigen is the closest to a photoreal recipe: cross-section profiles along a centre line, muscle volumes, hooves and horns as their own generators. Read it for structure. Write our own code and record any borrowed numbers.
- Silhouette and joints decide the look: withers, hock, knee, the deep chest, the thin lower leg. A Recipe should hold those as profiles, not as one radius per bone.
- Surface nets need a fine grid for thin legs and ears. Mesh parts in their own local grids, or loft legs as generalised cylinders.

## 2. Automatic skin weights

| Method | Facts | Fit for a mesh built from its skeleton |
| --- | --- | --- |
| By construction | Each primitive knows its bone. Blend weights follow the smooth-union shares, then smoothing [A] | **Best.** Exact ownership, deterministic, no leak between legs |
| Bone heat, Pinocchio (Baran, Popović 2007) [[V]](https://www.cs.toronto.edu/~jacobson/seminar/baran-and-popovic-2007.pdf) | Heat equilibrium from visible bones. Wants one connected volume, a similar pose and similar proportions. Thin limbs often fail; knees and elbows are often misplaced | For imported meshes |
| Bounded biharmonic (Jacobson 2011) [[S]](https://doi.org/10.1145/1964921.1964973); geodesic voxel (Dionne 2013) [[S]](https://dl.acm.org/doi/10.1145/2485895.2485919) | Volume optimiser; distance through voxels | Too heavy; a fallback on our SDF grid |

Weights are Visual Output. Bones and gait that move hit shapes are Gameplay Output, on the restricted arithmetic ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)). [A]

## 3. Coat, skin, and which Creature first

### Coat costs

The one published strand figure found: Dragon Age: The Veilguard budgets 3 ms of rendering at 60 fps on PS5 for 8 human heads, plus about 2 ms simulation [[V]](https://www.ea.com/technology/news/strand-hair-dragon-age-the-veilguard). No card or shell cost for a shipped animal was found. Cards suit mane and tail. Shells are cheap nearby, with overdraw and visible layers at grazing angles. [A]

At 1440p with a 60° vertical field, a pixel covers about 8 mm at 10 m and 2.4 cm at 30 m [C]. A hind 1.05 m at the shoulder is about 130 pixels tall at 10 m and 44 at 30 m [C]. So single hairs vanish beyond a few metres. What remains is colour zones, an anisotropic sheen and a soft outline. [A]

No fur needed: reptiles, frogs, elephants, pigs, insects, crabs, fish. [A]

### Ranking (all judgement [A])

| Rank | Creature | Generated look and silhouette | Gait | Use in meadow and forest | Seen at | What looks bad |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | Red deer hind | Good; short plain coat, strong outline | Walk, graze; gallop later | High | 10 to 80 m | Face and coat under 5 m; a stiff-spined gallop up to 30 m |
| 2 | Horse | Good but demanding; very familiar | 4 gaits, rider | M4 Mount | 2 to 50 m | Mane, muscle motion, tack; every error under 10 m |
| 3 | Bird flock | Very good as far shapes | Flap, glide | Sky life | over 80 m | Anything under 30 m |
| 4 | Beetle or crab | Very good, rigid shell | Many legs on IK | Nearly invisible | under 3 m | Fine joints in macro |
| 5 | Tortoise, lizard | Good, scales as material | Slow | Low | under 10 m | Skin folds |
| 6 | Sheep | Wool hides anatomy: a lump | Simple | Farm | over 15 m | Wool reads as noise or plastic |
| 7 | Fish | Good under water | Spine wave | Needs water | 1 to 10 m | Fins, wet shading |
| 8 | Frog | Medium, small | Hops | Low | under 3 m | Wet translucent skin |

**A walker of stones needs none of this.** Rigid parts on bones need no skin, no weights and no coat. The rock Generator's Boulders and Slabs already look right near and far, and a `MeshInstance` moved each Frame already gets motion vectors and shadows (read in the code). So a creature of 12 to 20 stones on 2, 4 or 6 legs can prove skeleton, gait and foot IK before skinning exists. What would look bad: gaps at the joints, stones that cut into each other, and weightless motion. It is a fantasy creature, not a stand-in for an animal. Armour works the same way. [A]

A wolf is left out as the hardest: fur, face, fluid gait. [A] The honest order: deer first proves the quadruped plan where errors hide best. A bird flock is a cheap second win. The horse is the real M4 test: review it early, mounted, at 5 and 20 m. [A]

## 4. Numbers for the top two

### Body

| Quantity | Red deer hind | Red deer stag | Horse (warmblood) |
| --- | --- | --- | --- |
| Shoulder (withers) height | 95 to 115 cm [[V]](https://zenodo.org/records/6514513) | 105 to 130 cm [V, same] | mean 161 cm, 150 to 169 [[V]](https://pmc.ncbi.nlm.nih.gov/articles/PMC5136594/) |
| Head-body length | 165 to 180 cm [V] | 180 to 205 cm [V] | not found |
| Tail | 14 to 16 cm [V] | 14 to 16 cm [V] | hair, a Recipe choice [A] |
| Mass | 75 to 120 kg [V] | 110 to 220 kg [V] | 620 kg reference horse [V, PMC5136594] |
| Length over height [C] | about 1.64 | about 1.64 | not found |

### Limb bones

One red deer museum specimen (241 kg, so a very large animal), in mm [[S]](https://pmc.ncbi.nlm.nih.gov/articles/PMC6227981/): radius 267, metacarpal 232, femur 278, tibia 329, metatarsal 265; humerus not recorded. Ratios [C]: metacarpal/radius 0.87, tibia/femur 1.18, metatarsal/tibia 0.81. Horse segment lengths were not found. Measure both from the Reference Set's side photos before fixing defaults.

### Walk and gait

No measured deer walking speed was found, so deer values are derived. Method: Froude number Fr = v² / (g h); stride length λ = 2.3 h Fr^0.3, Alexander 1976 [M], checked in [skeletal-animation.md](skeletal-animation.md#stride-against-speed). Fr = 0.13 is taken from the measured horse. h is the hip or shoulder height: 1.05 m hind, 1.18 m stag, 1.45 m horse [A].

| Walk | Hind [C] | Stag [C] | Horse, derived [C] | Horse, measured [V] |
| --- | --- | --- | --- | --- |
| Speed, m/s | 1.16 | 1.23 | 1.37 (input) | 1.365 |
| Stride length, m | 1.31 | 1.47 | 1.81 | 1.813 |
| Stride frequency, Hz | 0.89 | 0.84 | 0.76 | 0.75 (1.33 s) |

Speed is an input for the horse; length and frequency are the check. h was chosen, so the match is approximate. Dressage warmbloods walked at a median 1.56 m/s [[V]](https://journals.plos.org/plosone/article?id=10.1371/journal.pone.0204548).

| Other gait values | Value | Hind (95 kg) | Horse (620 kg) |
| --- | --- | --- | --- |
| Walk duty factor, mammals: 0.62 M^0.02 [[V]](https://pmc.ncbi.nlm.nih.gov/articles/PMC4933880/) | [C] | 0.68 | 0.71 |
| Walk to trot near Fr 0.5 [M] | speed [C] | 2.3 m/s | 2.7 m/s |
| Preferred trot: 1.09 M^0.222 m/s, 3.35 M^-0.13 Hz [[V]](https://www.originalwisdom.com/wp-content/uploads/bsk-pdf-manager/2019/10/Heglund-and-Taylor_1988_Speed-and-stride-frequency-and-energy-cost-per-stride-how-do-they-change-with-body-size-and-gait.pdf) | [C] | 3.0 m/s, 1.85 Hz | 4.5 m/s, 1.45 Hz |
| Trot to gallop near Fr 2 to 3 [[S]](https://journals.biologists.com/jeb/article/209/20/4061/16386/What-explains-the-trot-gallop-transition-in-small) | speed at 2.5 [C] | 5.1 m/s | 6.0 m/s |

The mass law for walk frequency (1.62 M^-0.15 [V, PMC4933880]) gives 0.62 Hz for a 620 kg horse, 18% under the measured 0.75 [C]. Use it only as a bound.

## 5. A first person-shaped figure

### Options

| Option | Honest look [A] | Licence and work |
| --- | --- | --- |
| (a) MakeHuman base with clothes | Real proportions; face, skin, hair dated close up | CC0 assets, GPL/AGPL code [[V]](https://static.makehumancommunity.org/about/license.html); mesh, rig, clothes import |
| (b) Armour, hood, cloak from parts | **Best from 3 m out** with the face hidden. A long cloak clips legs and Mount without cloth simulation | Our code; rigid plate on bones, skinned underlay |
| (c) Quaternius character | Clean, stylised, not photoreal | CC0; glTF import only |
| (d) Blender Studio base meshes | Good sculpt bases | CC0; no rig, textures or clothes |
| (e) MHR | Best body and pose correctives, but bare | Apache 2.0; convert FBX |

Recommend (b), sharing the Creature code: skeleton, lofted parts, weights by construction. Use (c) to build and test Animation and riding before (b) looks right. Keep (a) for the human Generator of [ADR 0026](../adr/0026-human-generator.md). [A]

### Assets (nothing was downloaded)

| Asset | Licence | Size | What to import |
| --- | --- | --- | --- |
| [MakeHuman system assets](https://static.makehumancommunity.org/assets/assetpacks/makehuman_system_assets.html) | CC0 [V] | about 267 MB [V] | Proxies, skins, suits, shoes, hair, eyes, teeth. Base mesh, targets, rig come with [MPFB2](https://static.makehumancommunity.org/mpfb/faq/use_in_closed_source.html), still CC0 [V] |
| [Quaternius Universal Base Characters](https://quaternius.itch.io/universal-base-characters) | CC0 [V] | 122 MB free; 600 MB paid source [V] | Free: 2 bodies, 5 hairstyles. About 13k triangles [[V]](https://quaternius.com/packs/universalbasecharacters.html) |
| [Quaternius Modular Outfits, Fantasy](https://quaternius.itch.io/modular-character-outfits-fantasy) | CC0 [V] | 256 MB; 722 MB source [V] | Ranger and Peasant free; the knight's tier is unclear [V] |
| [Quaternius Universal Animation Library](https://quaternius.itch.io/universal-animation-library) | CC0 [V] | 15 MB free; 41 MB Pro; 46 MB source [V] | 45 clips free, 120+ paid; GLB and FBX |
| [Blender Studio Human Base Meshes](https://www.blender.org/download/demo-files/) | CC0 [S] | about 49 MB [S] | Meshes only |
| [MHR](https://github.com/facebookresearch/MHR) | Apache 2.0 [[V]](https://raw.githubusercontent.com/facebookresearch/MHR/main/LICENSE) | 199 MB all; 24.5 MB for LOD 1 [[V]](https://github.com/facebookresearch/MHR/releases) | FBX rig per LOD with shape and corrective data |

### New body models since the earlier notes

| Model | Terms | May games ship it? |
| --- | --- | --- |
| [Anny](https://github.com/naver/anny) (Naver Labs, v0.6.2) | Code Apache 2.0; MakeHuman-derived data CC0; optional SMPL-X topology non-commercial [V] | Yes without that extra [A]. PyTorch, so an offline tool only |
| SAM 3D Body (Meta) | SAM License: royalty-free, pass-on, use limits, indemnity; output ownership not stated [[V]](https://raw.githubusercontent.com/facebookresearch/sam-3d-body/main/LICENSE) | Unclear. It estimates pose from photos; not needed |
| [SOMA-X](https://github.com/NVlabs/SOMA-X) (NVIDIA) | Code Apache 2.0; asset terms not on that page [V] | Check first |
| [GHUM](https://github.com/google-research/google-research/tree/master/ghum) (Google) | No licence on the page; request form [V] | No |

MHR may ship with Apache notices [A]; check the LICENSE inside its zip. MakeHuman core assets are still CC0 [V], so ADR 0026 stands.

## 6. Clothing and hair

Keep [procedural-humans.md section 4](procedural-humans.md#4-the-rest-of-a-character): proxy-fitted garments with delete masks, hair cards, no cloth simulation. For a first figure [A]: a helm or hood removes hair and most of the face; short tunics beat long cloaks; horse mane and tail are cards on a few spring bones.

## 7. Effort

No other project's creature code size was found. Infinigen counts 39 creature generators with 315 parameters [[V]](https://ar5iv.labs.arxiv.org/html/2306.09310). Guess [A]: several slices, with tuning against photographs costing more than code.

## Open, for a spike

- A walker of 12 to 20 stones: do the joints hold up at 3 m?
- A hind from 30 to 50 primitives: surface nets against lofted limbs, at 5 and 20 m.
- Weights by construction: a Contact Sheet of bent joints over Seeds.
- The section 4 walk on the planned `GaitDriver`, against side-view footage.
- Coat material alone against one shell pass, with GPU time.
- Bones within the 64-bone creature cap of [animation.md](../design/animation.md).
- A Reference Set with side photos for limb ratios.

## Not found

- Measured deer walking speed or stride; horse limb segment lengths.
- Per-animal fur or hair cost in a shipped game.
- A first-party talk on No Man's Sky's creatures; a method called "Wonderball".
- Infinigen's per-creature polygons, time or code size.
