# Visual foundation: modern rendering features and what each needs first

Date: 2026-12-17. Part of [visual-foundation.md](visual-foundation.md). This is a checklist of modern rendering features: what each needs underneath, what we have, and when to build it. The frame architecture is in [visual-foundation-pipeline.md](visual-foundation-pipeline.md). Classes:

- **(F):** foundation, before M4;
- **(P):** polish, in a named later phase;
- **(R):** a roadmap change.

Tags: [V] read at the source or in the repository this session, [S] a secondary source (named), [M] memory, [A] analysis.

## The checklist

| Feature | Needs first | We have [V] | Class and when [A] |
| --- | --- | --- | --- |
| Thin G-buffer pre-pass (depth, normal, roughness, motion) | Instance previous transforms, wind at the previous time, terrain's previous morph | Nothing: no pre-pass, no motion. GTAO rebuilds normals from depth | **F**, nature phase N1 |
| TAA, Render Scale, upscaler seam | The pre-pass's motion; jitter; history | No | **F**, N2 |
| Skinned and vehicle motion vectors | The previous pose and transform per body | – (M4 builds bodies) | **F**: a rule for M4 that every new vertex path writes motion |
| Clustered lights | A froxel grid in compute, shared with decals, probes and fog | Designed, not built; sun and moon only | **P**, with M7's lamps. **R:** design the shared grid once |
| Screen-space reflections plus sky and local probes | Pre-pass normal and roughness; the history | Specular from the sky's table only | **P**, with water (M4's boat) or M7. **R:** name it in M4's plan if water ships there |
| Contact shadows | Pre-pass depth; TAA to stabilise | No | **P**, N9 |
| Volumetric fog and light shafts | A froxel grid (Wronski 2014, Hillaire 2015). Doom reuses its froxel irradiance for glass and particles [V] | Aerial perspective from the Atmosphere only | **P**, a later sky or atmosphere slice |
| Decals | Clustered decals in forward, as Doom does [V] | No | **P**, M7 (villages) |
| Transparency and order-independent transparency | A forward pass after opaque; weighted blended or moment-based OIT [S]; Activision's voxel OIT [V] | No transparent pass | **P**. **R:** needed for water, glass and particles. Plan it with water |
| GPU particles | Transparency, the light grid, motion vectors | No | **P**. **R:** no milestone names particles; M4's dust, splashes and the M6 to M7 effects need them |
| Global illumination without RT | Probes or a radiance cache traced against SDFs, terrain height or a voxel scene. Unreal's software Lumen runs from a GTX 1070; radiance cascades are screen-space [V/S] | L2 sky SH, GTAO and the Canopy map: good outdoors by day | **R:** probe GI with M7's interiors |
| Hardware ray tracing (shadows, AO, GI) | BLAS per mesh level, a TLAS from the instance pool, ray query, a denoiser | Ray query detected, unused; buffer device addresses already in place | **R:** an optional path in a later lighting milestone. Use RT as a visibility tool over probes, as id Tech 8 and AC Shadows do [V] |
| Denoisers | Pre-pass normal, roughness and motion | – | **R:** write our own or use MIT code. NVIDIA's RTX SDK licence (NRD, RTXGI) forbids terms that make the SDK subject to an open-source licence [V, https://raw.githubusercontent.com/NVIDIA-RTX/RTXGI/main/License.md], so it cannot ship in this repository |
| Meshlets and mesh shaders | Cluster data per mesh level; a compute fallback | Mesh shaders detected, unused | **P**, later rendering. `VK_EXT_mesh_shader` is on about 49% of devices [S, https://vulkan.gpuinfo.org/displayextensiondetail.php?extension=VK_EXT_mesh_shader], and Alan Wake 2's requirement drew backlash [S] |
| Visibility buffer for foliage | The pre-pass first, then a measurement | – | **P**, only if N1 shows the cut-out pre-pass dominating |
| Async compute | A second queue in the render graph, with ownership transfers | One queue, by design until a budget needs it | **P**: GTAO, clouds and the Hi-Z build overlapped with shadows. Doom saved 0.4 to 0.5 ms of 2 ms GI; Horizon overlaps with its shadow cascades [V] |
| Render-target aliasing | Lifetimes in the render graph | Pooled, no aliasing | **P**: once the pre-pass, history and clouds raise target memory |
| Variable rate shading | `VK_KHR_fragment_shading_rate` (mandatory in Roadmap 2026 [V]) or software VRS in compute (Decima, Activision) | Detected as optional | **P**, later |
| Pipeline and permutation management | Graphics pipeline libraries or shader objects; our SPIR-V and pipeline caches | Both detected as optional; caches built | **P**: watch the count as the pre-pass and presets multiply pipelines |
| Descriptor heaps | `VK_EXT_descriptor_heap` (spec 1.4.340, January 2026), with a KHR version targeted for late 2026 [V/S] | One update-after-bind set | Watch; revisit once the KHR version ships |
| Work graphs | Vulkan has only AMD's provisional extension [S] | – | Not yet |
| Low latency and pacing | `VK_KHR_present_id2` and `present_wait2` (Vulkan 1.4.317) [S]; Reflex through `VK_NV_low_latency2`, Anti-Lag 2 through `VK_AMD_anti_lag` [S] | FIFO, 2 Frames in flight | **P**, with M4's Vehicles or M5's networking, where input latency shows. Present wait first; vendor latency modes as options |
| HDR output, exposure, bloom, tone curves | – | Built | – |

## What this adds to the nature foundation phase

[A] N1 becomes the **thin G-buffer pre-pass**, not depth alone: normal and roughness, a material and preset byte, and motion. The rest of the F rows are already in N1 and N2. Two rules join the phase's exit, so M4 starts on them:

1. **Every vertex path writes motion and normals.** That covers mesh, foliage, terrain and Impostor today, and skinned meshes and Vehicles in M4. A test checks that a still scene has zero motion and that a moving instance's motion matches its CPU mirror.
2. **Every screen-space effect reads the pre-pass,** never rebuilds what it holds. GTAO moves off depth-reconstructed normals.

## Roadmap changes this suggests (R)

- **Water, transparency and particles:**
  - M4's boat needs water, and water needs transparency, refraction and SSR.
  - No milestone names a transparent pass or particles.
  - Proposal: a water and transparency item in M4's plan, built on the pre-pass; GPU particles with M6 or M7.
- **Lighting milestone:** clustered local lights and decals with M7's villages, together with probe GI for interiors. Optional hardware RT (shadows, AO, probe GI) as a later lighting milestone, with our own or MIT denoisers.
- **Later rendering, unchanged:** meshlets, visibility buffer, VRS, virtual shadow maps and descriptor heaps, each when a measured budget or a shipped Khronos version calls for it.
