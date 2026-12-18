# Particle systems: sources and detail tables

Companion to [particle-systems.md](particle-systems.md). Legend as there: [V] read at the source this session, [S] a secondary source or search summary, [M] memory, re-verify, [calc] computed here.

## Shipped GPU particle systems

| System | What it does | Source |
| --- | --- | --- |
| AMD compute particles (Gareth Thomas, GDC 2014) | Emit, simulate, sort, render in compute. A **Dead List** (free slot indices) is consumed by emit and appended to by simulate; simulate appends alive particles to a **Sort List** of (index, distance squared); bitonic sort for blending. Indirect draw, vertex index as particle index. Collision against primitives, a heightfield, voxels or the depth buffer (with a thickness value and G-buffer normals). Depth fade for soft particles. Overdraw remedies cited: fitted polygons (Persson 2009), half-size buffer (Cantlay 2007) | [V] [slides](https://media.gdcvault.com/GDC2014/Presentations/Gareth_Thomas_Compute-based_GPU_Particle.pdf) |
| Same talk, tiled render | Particles binned per screen tile, as Forward+ bins lights; per-tile bitonic sort in LDS; per-pixel blend. Frame times on an R9 290X at 1080p: 4.86 ms rasterised against 3.15 ms tiled; in a heavy-overdraw test 25.0 against 5.1 ms. Tiled breakdown: simulation 0.39, coarse cull 0.06, tile cull 0.43, render 1.60 ms. The particle count is not on the slides | [V] same |
| Niagara (Unreal) | Modules stack in emitters, emitters in systems; Spawn and Update stages per group (system, emitter, particle). Simulation Stages are "an advanced GPU feature" for structures such as fluid sims | [V] [Key Concepts](https://dev.epicgames.com/documentation/en-us/unreal-engine/key-concepts-in-niagara-effects-for-unreal-engine) |
| Niagara, more | Simulation Stages iterate over particles or a data interface such as a grid | [S] |
| Niagara collision | GPU collision by scene depth or the global distance field; misses what is off screen or hidden; fast particles tunnel; opaque particles wait for the depth pre-pass; async GPU traces land a frame late | [S] [Epic docs via search](https://dev.epicgames.com/documentation/en-us/unreal-engine/gpu-raytracing-collisions-in-niagara-for-unreal-engine) |
| Niagara scalability | An **Effect Type** asset: per-platform cull distance, instance caps, a significance handler keeping the N most significant, a curve that shrinks distance as budget use rises | [S] [Effect Types](https://dev.epicgames.com/community/learning/knowledge-base/LJnb/unreal-engine-niagara-scalability-effect-types), [budgeting](https://dev.epicgames.com/documentation/en-us/unreal-engine/performance-budgeting-using-effect-types-in-niagara-for-unreal-engine) |
| Unity VFX Graph | Capacity-bound pool, overflow drops new particles; sorting is a separate compute pass and forces indirect draw; unsorted alpha with indirect draw flickers | [S] [Unity docs](https://docs.unity3d.com/Packages/com.unity.visualeffectgraph@17.0/manual/Context-OutputSharedSettings.html) |
| Destiny (Whitley, SIGGRAPH 2017) | Node graphs with expressions, compiled to HLSL and to a bytecode interpreter on CPU and GPU; "motion primitives" push particles | [S] [course page](https://advances.realtimerendering.com/s2017/index.html), [summary](https://realtimevfx.com/t/the-destiny-particle-architecture-siggraph/2846) |
| Destiny rendering (Tatarchuk 2013) | Particles a large part of the GPU budget, heavy overdraw; low-res transparents lit volumetrically | [S] [slides](https://advances.realtimerendering.com/s2013/Tatarchuk-Destiny-SIGGRAPH2013.pdf) |
| Ghost of Tsushima (Rockenbeck, GDC 2021) | Wind is vector plus noise plus "vorticles"; about 100k GPU particles emitted, updated and drawn on the GPU, in an expression language compiled to PSSL with wind and terrain extensions. Vault abstract: "hundreds of thousands of particles" | [S] [slides](https://media.gdcvault.com/GDC+2021/Rockenbeck-Bill-Blowing+from+the+West.pdf) (10 MB, read via search summary), [Vault](https://gdcvault.com/play/1027124/Blowing-from-the-West-Simulating) |
| The Last of Us Part II (Kovalovs, SIGGRAPH 2020) | Compute jobs on particle buffers spawn, update, kill and write events to buffers other systems read: a stream hits geometry by depth, writes a splash spawn hint, a splash system spawns there. Attachment to geometry by depth, stencil and motion vectors; two wavefronts per ribbon; spawning from world information | [V] [talk PDF](https://history.siggraph.org/wp-content/uploads/2022/08/2020-Talks-Kovalovs_GPU-Driven-Effects-of-The-Last-of-Us-Part-Two.pdf), DOI 10.1145/3388767.3407349 |
| Doom Eternal | Simulation as a command buffer run by each compute thread ("a bytecode machine"), after Destiny; depth-collision systems run after the depth pre-pass, others early on async compute. Particle lighting in two 2048² atlases (light, dominant direction) at a per-system resolution; heat haze into a quarter-res target | [V] [Coenen's study](https://simoncoenen.com/blog/programming/graphics/DoomEternalStudy) |
| Frostbite (Hillaire 2015) | Particles voxelised into the extinction volume (uint with atomic adds, then Float16), extinction-conservative | [V] [slides](https://www.slideshare.net/slideshow/physically-based-and-unified-volumetric-rendering-in-frostbite/51840934) |
| Ubisoft (Wronski 2014) | Froxel fog, 160 × 90 × 64 or 128, exponential slices, fixed cost; applied in the forward shader so transparents and particles get it for one lookup | [V] [slides](https://advances.realtimerendering.com/s2014/wronski/bwronski_volumetric_fog_siggraph2014.pdf), [S] [GDC notes](https://bartwronski.com/wp-content/uploads/2014/03/ac4_gdc_notes.pdf) |
| Tatarchuk rain (ATI ToyShop, SIGGRAPH 2006 course 26, chapter 3) | Full-screen composite of rain layers; billboard particles only for drips (on the order of 10,000 to 15,000) and splashes (5,000 to 8,000 a frame) colliding with proxy objects; one filmed splash sequence varied by size, opacity and flip; 256² GPU puddle lattice; an overhead lightmap modulates splash light; rain indoors off by engine state or a precomputed sky-visibility overhead map | [V] [course chapter](https://advances.realtimerendering.com/s2006/Chapter3-Artist-Directable_Real-Time_Rain_Rendering_in_City_Environments.pdf), [slides](https://advances.realtimerendering.com/s2006/Tatarchuk-Rain.pdf) |
| Remember Me rain (Dontnod, 2013) | 256² depth map from above over 20 × 20 m places splashes; tagged meshes such as glass render only into it; the same map proposed for stopping drops under cover | [V] [fxguide](https://www.fxguide.com/fxfeatured/game-environments-partb/) |

Not found: a primary talk for Insomniac's or Guerrilla's particle systems.

## Common problems: sources

- Weighted blended OIT: [McGuire and Bavoil 2013](http://jcgt.org/published/0002/02/09) [S].
- Curl noise is divergence-free: [Bridson et al. 2007](https://www.cs.ubc.ca/~rbridson/docs/bridson-siggraph2007-curlnoise.pdf) [S].
- Opacity shadow maps (Kim and Neumann 2001) [M].
- A rain occlusion map at 512² over 96 m in one open project, credited there to Tatarchuk 2006 ([PR](https://github.com/quat3d/quat-3d/pull/169)) [S]; Tatarchuk's own map is precomputed sky visibility, not a depth map. Depth-only collision fails under roofs ([issue](https://github.com/shadow-kernel/Vortex-Engine/issues/562)) [S].

## Physical numbers

- Raindrop terminal speed about 8 m/s at 3 mm, topping out near 9 m/s because drops over about 5 mm break up (Gunn and Kinzer 1949; see [weather-rendering-sources.md](weather-rendering-sources.md#rain)) [S]. Snowflakes about 1 m/s; an 8 cm hailstone about 48 m/s ([Geerts notes](http://www-das.uwyo.edu/~geerts/cwx/notes/chap09/hydrometeor.html), not reachable this session) [S].
- Enceladus plume grains launch at roughly 80 to 200 m/s, mostly under the 240 m/s escape speed; vapour 300 to 500 m/s ([NASA](https://www.nasa.gov/mission_pages/cassini/whycassini/cassinif-20080207.html)) [S].
- Saltating sand moves mostly within the lowest 10 cm, up to about 0.5 m ([Kok et al. 2012](https://arxiv.org/abs/1201.4353)) [S].

## Published cost numbers

| Case | Number | Source |
| --- | --- | --- |
| Compute simulation, tiled render | 0.39 ms simulate, 3.15 ms frame tiled against 4.86 ms rasterised; 5.1 against 25.0 ms with heavy overdraw; R9 290X, 1080p | [V] Thomas |
| Ghost of Tsushima | about 100k GPU particles | [S] |
| Unity VFX Graph | 100k to 500k on mid-range, 1M to 5M on high-end PC; fill rate limits, not simulation | [S] [guide](https://uhiyama-lab.com/en/notes/unity/unity-vfx-graph-guide/) |
| Niagara swarm test | simulation 0.21 to 0.57 ms from 1k to 20k particles while total GPU time rose from 12.2 to 31 ms | [S] [Jinhui Gu](https://jinhuigudev.com/projects/niagara-swarm-system) |
| A 20k-particle rain | 0.15 ms, forum-type report; do not rely on it | [S] [ArtStation](https://www.artstation.com/artwork/NGwlz1) |
| Froxel volume | 160 × 90 × 64 texels is as many as a 720p surface | [V] Wronski |

## Readback and gameplay links

- Asynchronous readback lands a few frames late ([Niagara Debugger docs](https://dev.epicgames.com/documentation/unreal-engine/niagara-debugger-for-unreal-engine)) [S]; a UE 4.22 report had stalls up to 15 ms from a synchronous lock ([thread](https://forums.unrealengine.com/t/ue-71894-causing-stalls-during-gpu-data-readback/455469)) [S].
- Niagara data interfaces export particle data to Blueprint; one developer recovered frame rate by exporting only recently collided particles ([devlog](https://jrkhan.itch.io/persephones-party/devlog/153417/creating-sound-for-particle-collisions-with-niagara)) [S].
