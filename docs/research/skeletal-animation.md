# Skeletal animation: skinning, compression, locomotion, crowds, cost

Date: 2026-12-27. Question: how should M4 skin, compress, blend and place characters and generated creatures, and what will 1 to 1,000 of them cost? Feeds [animation.md](../design/animation.md). The human rig and retargeting are in [humanoid-rig-standards.md](humanoid-rig-standards.md).

Tags: [V] opened at the source this session (fetch tool extraction or PDF text); [S] search summary or secondary source; [M] memory, not checked; [C] calculated; [A] our assumption.

## Answer in short

- **Skin once per Frame in compute,** into a buffer that every pass reads. Keep the previous Frame's buffer for motion. Depth `EQUAL` then needs no bit-exact skinning in each vertex shader.
- **Linear blend, 4 weights,** with twist bones in the rig. Dual quaternions stay a later option.
- **Write our own small clip format** (30 Hz, quantised). Measure it against ACL and an ozz port before adding either. Generated gaits need no clips.
- **State machine, blend trees, inertialization. No motion matching:** we lack the data it needs.
- **Gaits from tables** (phase offsets, duty factor) and Froude scaling, with two-bone or FABRIK IK.
- **Crowds need Detail Levels from the start.** On the integrated GPU about 20 skinned characters fit [C]; beyond that, vertex animation textures and Impostors.

## 1. Skinning on the GPU

### Once in compute, or in every vertex shader

A character is drawn by the pre-pass, the shading and up to 4 cascades ([depth-prepass.md](../design/depth-prepass.md)). Their shadows cannot be cached.

| Source | What it does or found |
| --- | --- |
| Unreal Skin Cache | Compute-skins positions and tangents into vertex buffers. A per-World memory cap; a mesh that doesn't fit falls back to vertex skinning [[V]](https://dev.epicgames.com/documentation/unreal-engine/skeletal-mesh-rendering-paths-in-unreal-engine). |
| Godot | Compute pass into per-instance vertex buffers. A second buffer, only with motion vectors on, holds the previous Frame [[V]](https://raw.githubusercontent.com/godotengine/godot/master/servers/rendering/renderer_rd/storage_rd/mesh_storage.cpp) |
| Wicked Engine | Compute once a frame; reads the old position before overwriting it, for velocity (2017) [[V]](https://turanszkij.wordpress.com/2017/09/09/skinning-in-compute-shader/) |

### Published timings

| GPU | Workload | Time |
| --- | --- | --- |
| RTX 3060 (a small project's bench) | Compute, 80 B in, 64 B out: 0.34 M / 3.28 M vertices | 0.29 / 2.10 ms, about 0.64 ns a vertex; cascades add nothing [[V]](https://github.com/adel-elmala/rasm/pull/68) |
| RTX 4090 (another project) | 512 characters, about 5,900 vertices each: compute against vertex skinning | Skin, shadows, pre-pass and forward: 1.93 ms against 1.89 ms. Compute had more CPU record time [[V]](https://github.com/fesoliveira014/c3d.c3l/pull/447) |

Nothing was found for integrated GPUs. On a fast GPU the two come out even. We choose compute for other reasons:

- Every pass reads the same bits, so `EQUAL` holds without `Precise` and `Invariant` blend code in each entry point.
- One skinning shader, not a skinned variant of each pass. Cascades and Views add no skinning.

It costs bandwidth on the integrated GPU: each vertex is written once and read again [A].

### Previous positions for motion

Keep last Frame's skinned positions (swap two buffers): no extra GPU work, twice the position memory. The other way keeps last Frame's bones and skins twice: less memory, twice the ALU. We recommend the buffer. [rendering.md](../design/rendering.md) says M4 keeps last Frame's bones, so change that line. A new body, a teleport, a mesh Detail Level change or a Reference Frame change sets previous = current.

### Linear blend or dual quaternions

- Dual quaternion skinning avoids the "candy wrapper" collapse. Its authors report 7 more vertex shader instructions than linear blend, and 29 more again if scale or shear are needed [[V]](https://users.cs.utah.edu/~ladislav/dq/index.html).
- In compute that runs once a frame, so it is cheap [A]. But glTF weights are authored for linear blend, and dual quaternions can bulge at joints [M].

## 2. Animation compression

| Choice | Licence, language | Published |
| --- | --- | --- |
| ACL | MIT, C++11 headers [[V]](https://raw.githubusercontent.com/nfrechette/acl/develop/README.md) | CMU set, 2,534 clips: 1,429 MB to 66.6 MB (21:1), max error 0.01 cm [[V]](https://raw.githubusercontent.com/nfrechette/acl/develop/docs/cmu_performance.md). 0.67 to 22 µs a pose on an iPad Pro, by clip [[V]](https://raw.githubusercontent.com/nfrechette/acl/develop/docs/decompression_performance.md) |
| ozz-animation | MIT, C++17 runtime plus offline tools [[V]](https://github.com/guillaumeblanc/ozz-animation) | No official timing found |
| OzzAnimation.NET (C# port, first published 2026-09, one author, no known users) | MIT, NativeAOT, no allocation [[V]](https://github.com/ParadiseEngine/OzzAnimation.NET/blob/main/README.md) | 64 joints, sample plus local-to-model: 1.1 µs forward, 3.6 µs seeking, M3 Max. Two-bone IK 155 ns. Its own figures |

- **ACL** needs a native shim ([native-code.md](../design/native-code.md)) or a C# port: too much for our clip volume [A].
- **Own format:** drop constant tracks, resample to 30 Hz, 48-bit rotations (smallest three). 80 bones are then 14 KB a second, and 50 clips of 2 s are 1.4 MB [C]. Decode time and error matter, not size.
- **Error** is measured off the bone (ACL checks 3 cm out [V]), above all at hands and feet.
- **Generated gaits** need no clips, only phases, ratios and arcs (under 1 KB a creature [A]). Clips are for humanoid actions and Montages.

## 3. Blending and locomotion

| Method | What it needs | Verdict |
| --- | --- | --- |
| State machine and blend trees | A few loops per gait, speed-matched and phase-synchronised | **Use,** as designed |
| Inertialization | The last two output poses and a quintic decay; only the target is evaluated during a transition [[V]](https://media.gdcvault.com/gdc2018/presentations/bollo_david_inertialization_high_performance.pdf) | **Use as the default transition,** not only an option. Fixed cost per Frame |
| Motion matching | A large, well-covered motion database and a search each few frames. Memory grows with the data, about 590 MB in one example; a learned version shrank it to 8.5 MB after training [[S]](https://theorangeduck.com/media/uploads/other_stuff/Learned_Motion_Matching.pdf) | Not for M4 |

| Data | Licence | For us |
| --- | --- | --- |
| Quaternius Universal Animation Library | CC0; 45 clips free of 120+; 8-way walk, jog, sprint; humanoid only [[V]](https://quaternius.itch.io/universal-animation-library) | Yes |
| 100STYLE | CC BY 4.0; over 4 million frames, 100 locomotion styles [[V]](https://www.ianxmason.com/100style/) | Commercial use with credit. The only large open set we found |
| LaFAN1 | CC BY-NC-ND 4.0 [[V]](https://raw.githubusercontent.com/ubisoft/ubisoft-laforge-animation-dataset/master/license.txt) | No |

## 4. Feet on uneven ground

The [animation.md](../design/animation.md) plan matches common practice [[S]](https://mocaponline.com/blogs/mocap-news/ue5-control-rig-guide): one ray a foot, lower the pelvis to suit the lowest foot (or the other leg overstretches), solve each leg, tilt the foot to the normal. Cap and damp the pelvis drop, and lock the foot's world position through stance [A].

- **Solvers:** two-bone analytic for two segments, FABRIK for three or more. FABRIK beat CCD about 10 times in its authors' tests [[S]](https://www.andreasaristidou.com/publications/papers/FABRIK.pdf).
- **Cost:** two-bone IK is under 1 µs (table above); a ray cast about 2 µs [A].

## 5. Procedural gaits for any number of legs

### What others did

- **Spore** [[V]](https://www.chrishecker.com/images/c/cb/Sporeanim-siggraph08.pdf): legs grouped by length, each foot with a duty factor and a phase; authored up to 6 feet, generated from 7. One creature of 25 body parts took about 0.2 ms on a 1.7 GHz Pentium M, 35% of it IK.
- **Raibert:** place the foot `v·Ts/2 + k·(v − v_target)` ahead of the hip, Ts the stance time [[S]](https://www.ri.cmu.edu/pub_files/pub3/raibert_m_h_1986_1/raibert_m_h_1986_1.pdf). For starts and turns.

### Target table: footfall phase and duty factor

Phase is when a foot lands and duty factor how long it stays down, as shares of the stride. Hildebrand classifies symmetrical gaits by duty factor and by how far the fore foot follows the hind foot on the same side: 0.25 lateral-sequence walk, 0.5 trot, 0 pace [[S]](https://rvc-repository.worktribe.com/OutputFile/1390551).

| Gait | Phases | Duty factor | Source |
| --- | --- | --- | --- |
| Biped walk | L 0, R 0.5 | 0.66 to 0.62 for Froude 0.1 to 0.4 | [[V]](https://spot.colorado.edu/~kram/dynsimwalk.pdf) |
| Biped run | L 0, R 0.5 | below 0.5 | [[S]](https://rvc-repository.worktribe.com/OutputFile/1390551) |
| Quadruped walk | LH 0, LF .25, RH .5, RF .75 | 0.65 to 0.7 | phases [S] above; duty 0.62·M^0.02, M in kg [[V]](https://pmc.ncbi.nlm.nih.gov/articles/PMC4933880/) |
| Trot | LH 0, RF 0, RH .5, LF .5 | 0.45 (0.35 to 0.5) | phases [S], duty [A] |
| Pace | LH 0, LF 0, RH .5, RF .5 | 0.45 | phases [S], duty [A] |
| Gallop (transverse) | LH 0, RH .1, LF .5, RF .6 | 0.3 | [M], tune against video |
| Bound | hinds 0, fores .5 | 0.35 | [M] |
| Hexapod tripod | {L1, R2, L3} 0, others .5 | 0.5 to 0.6 | [M] |
| Hexapod slow wave | each side back to front, 1/6 apart; sides .5 apart | 0.83 | [M] |
| 8 legs or more | neighbours .5 apart across, a wave along the body | 0.5 to 0.75 | [A] |

### Stride against speed

Froude number `Fr = v² / (g·h)`, with h the hip height. Animals of like shape move alike at equal Fr, with equal phases, duty factors and relative stride (Alexander and Jayes, as stated in [[V]](https://spot.colorado.edu/~kram/dynsimwalk.pdf)). Relative stride `λ/h ≈ 2.3·Fr^0.3`, Alexander's fit of 1976 [M]. Solved for speed at a hip height of 1 m it gives `v = 0.78·λ^1.67` [C]; people measured on tracks gave `0.794·λ^1.67` [[V]](https://www.originalwisdom.com/wp-content/uploads/bsk-pdf-manager/2019/03/Ruiz-and-Torices_2013_Humans-running-at-stadiums-and-beaches-and-the-accuracy-of-speed-estimation-from-fossil-trackways.pdf).

| Fr | 0.1 | 0.25 | 0.5 | 1 | 2.5 | 4 |
| --- | --- | --- | --- | --- | --- | --- |
| λ/h [C] | 1.15 | 1.52 | 1.87 | 2.30 | 3.03 | 3.49 |
| Quadruped | walk | walk | walk to trot | trot | trot to gallop | gallop |

- Transitions: walk to trot near Fr 0.5 [M]; people began to run at a stride of 2.06 h [V, the track study], Fr 0.7 by the formula [C]. Trot to gallop near Fr 2 to 3 [[S]](https://journals.biologists.com/jeb/article/209/20/4061/16386/What-explains-the-trot-gallop-transition-in-small).
- Human walking was 1.26 to 1.89 for Fr 0.1 to 0.4 [V], within 10% of the formula [C].
- Stride time is `λ / v`; transitions need hysteresis [A].
- **Low or high gravity:** Fr does not predict it well. In simulated low gravity, people's relative stride differed by up to 67% at equal Fr [[V]](https://spot.colorado.edu/~kram/dynsimwalk.pdf). Use local g as a first guess and clamp stride to what the leg reaches.

## 6. Crowds

| Source | Published |
| --- | --- |
| Unreal Animation Budget Allocator | A game-thread budget, 1.0 ms by default. Lowers tick rates to every few frames, interpolates, throttles off-screen [[V]](https://dev.epicgames.com/documentation/en-us/unreal-engine/animation-budget-allocator-in-unreal-engine) |
| Assassin's Creed Unity | About 25 µs a distant crowd member and 150 µs a mid one. Beyond 40 m about 2,000 polygons; near up to 20,000 and 300 bones; 40 full AIs [[V]](https://archive.org/stream/GDC2015Cournoyer/GDC2015-Cournoyer_djvu.txt) (slide OCR) |
| Hitman: Absolution | 1,200 agents, 500 on screen, PS3: animation about 2 ms on the main core, about 20 ms on SPUs, GPU 8 ms, bound by vertex skinning [[V]](https://media.gdcvault.com/gdceurope2012/Presentations/Programming/Kasper_Fauerby_Programming_CrowdsInHitman.pdf) |
| Vertex animation textures | About 8 B a vertex a frame [[S]](https://mightyprofessionalgaming.com/tutorials/vertex-animation-textures) |

- A half-rate body must interpolate its bones, not hold them, or motion jumps between 0 and double [A].
- A vertex animation texture places vertices in the vertex shader, so motion needs it twice, through one function.
- **Shadows:** our cached cascades redraw a caster when its placement changes, not its pose ([sun-shadows.md](../design/sun-shadows.md)). A body that bends on the spot would leave an old shadow, so its pose must count as a change.

## 7. Cost for this engine

**All numbers in this section are [C] from [A] assumptions. Nothing was run.** Read them as right within a factor of three.

### Assumptions

| Detail Level | Animation | Bones | CPU µs | Vertices: Low / High / Ultra |
| --- | --- | --- | --- | --- |
| L0 | every Frame, IK | 80 | 25 | 6,000 / 20,000 / 40,000 |
| L1 | half rate | 40 | 12 | 2,500 / 6,000 / 10,000 |
| L2 | quarter rate, no IK | 25 | 3 | 1,000 / 2,000 / 3,000 |
| L3 | vertex animation texture | 0 | 0.1 | 400 / 600 / 800 |

| Characters | 1 | 20 | 100 | 1,000 |
| --- | --- | --- | --- | --- |
| L0 / L1 / L2 / L3 | 1/0/0/0 | 4/16/0/0 | 8/25/67/0 | 8/40/152/800 |

- Triangles are 1.7 times vertices. Each drawn vertex is transformed 3.5 times a Frame (pre-pass, shading, about 1.5 cascades).
- L0 to L2 are skinned every Frame (upper bound). CPU µs are averaged over each level's rate, one core; Low's CPU is taken as 2 times slower, Ultra's as 0.8.

| ns a vertex | Low: integrated GPU, RDNA 2, 2 CUs, 720p | High: laptop RTX 3070 (115 W) | Ultra: RTX 5090 |
| --- | --- | --- | --- |
| Skinned | 12 (guess range 4 to 16) | 0.65 (the RTX 3060 figure) | 0.2 |
| Drawn | 3.0 | 0.25 | 0.08 |

Pixel shading is left out: a character mostly covers pixels shaded anyway.

### Result

CPU is total core time in ms, spread over workers. GPU is skinning + drawing, ms. Memory is skinned buffers at 32 B a vertex (two positions of 12 B, normal and tangent in 8 B), and three copies of the bone matrices.

| | 1 | 20 | 100 | 1,000 |
| --- | --- | --- | --- | --- |
| **Low** CPU | 0.05 | 0.6 | 1.4 | 2.4 |
| Low GPU | 0.07 + 0.06 | 0.8 + 0.7 | 2.1 + 1.9 | 3.6 + 6.5 |
| Low triangles / memory | 10 k / 0.2 MB | 109 k / 2 MB | 302 k / 6 MB | 1.05 M / 10 MB |
| **High** CPU | 0.03 | 0.3 | 0.7 | 1.2 |
| High GPU | 0.01 + 0.02 | 0.11 + 0.15 | 0.29 + 0.39 | 0.46 + 1.04 |
| High triangles / memory | 34 k / 0.6 MB | 299 k / 6 MB | 755 k / 14 MB | 2.0 M / 23 MB |
| **Ultra** CPU | 0.02 | 0.2 | 0.6 | 1.0 |
| Ultra GPU | 0.01 + 0.01 | 0.06 + 0.09 | 0.15 + 0.22 | 0.24 + 0.51 |
| Ultra triangles / memory | 68 k / 1.3 MB | 544 k / 10 MB | 1.3 M / 25 MB | 3.1 M / 38 MB |
| Bone matrices, any | 12 KB | 138 KB | 477 KB | 870 KB |

- **Low does not fit 100.** 4 ms is more than it can spare. It needs its own path: about 20 skinned bodies, L3 and Impostors beyond, no skinned shadows past the first cascade.
- **High and Ultra** fit 100 in under 1 ms of vertex work, inside the 1.2 ms that [nature-ultra-budget.md](nature-ultra-budget.md) reserves at 1440p.

## Open, for a spike

1. Compute against vertex skinning on the integrated GPU (20 bodies, 2 cascades), for the real ns a vertex.
2. Own quantiser against an ozz port on CC0 clips: size, µs a pose, error at hands and feet.
3. Previous positions against previous bones, with the motion twin test.
4. Tripod, trot and 8-leg wave on slopes over a Seed range: foot slide, reach failures.
5. Do Authority hit poses need the restricted arithmetic? They are Gameplay Output.

## Not found

- Skinning timings on integrated GPUs, or from Unreal (Nanite skinning too), id Tech or Frostbite; official ozz timings.
- A talk on foot placement in Uncharted or Assassin's Creed; Days Gone horde numbers; Clavet's CPU and memory figures.
- Hildebrand's original diagrams and measured gallop and insect phases: the [M] rows need a primary source or video (a Reference Set).
- A large CC0 motion capture set, or quadruped clips.
