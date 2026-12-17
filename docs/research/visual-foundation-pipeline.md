# Visual foundation: which rendering pipeline fits us

Date: 2026-12-17. Part of [visual-foundation.md](visual-foundation.md). The question is which frame architecture modern engines use, and which one fits this engine. What else is missing to be ready for modern features is in [visual-foundation-features.md](visual-foundation-features.md).

Tags: [V] read at the source or in the repository this session, [S] a secondary source or search summary (named), [M] memory, [calc] our arithmetic, [A] analysis.

## Our constraints

[V] From [rendering.md](../design/rendering.md) and the roadmap:

- Vulkan 1.3, Windows and Linux.
- A 3060-class GPU at 60 fps.
- Splitscreen now, and VR through OpenXR multiview later.
- Two Shading Presets: Photoreal, and Anime with outlines.
- Hardware ray tracing optional.
- A dense forest with alpha-tested foliage.
- Deferred shading listed as a non-goal.

**What is built:** GPU-driven culling (compute frustum, two-pass Hi-Z, indirect-count draws), bindless descriptors, buffer device addresses, and a render graph.

**What is not built, though `rendering.md` describes it:** the depth pre-pass and the clustered light lists. Today's lights are the sun and the moon.

## What shipped engines chose

| Engine | Frame | Why, and the catch |
| --- | --- | --- |
| id Tech 7 (Doom Eternal) | "Fully forward rendered", clustered binning on the GPU, geometry and cluster decals, 60 fps on consoles. Triangle culling saves up to 5 ms in dense scenes [V] | Forward "can't blend on top of G-Buffer", so decals are clustered (https://advances.realtimerendering.com/s2020/RenderingDoomEternal.pdf) |
| id Tech 8 (Doom: The Dark Ages, Indiana Jones) | Forward lineage plus required hardware RT GI: a cascaded light grid (about 0.1 ms on PC), RT as "a visibility tool", radiance cache and irradiance volumes. About 1.4 to 2.1 ms of GI on consoles. RT specular was cut on consoles (about 2 ms). SSR, RT, then probes for specular [V] | Its low end is still an RT-capable console (https://advances.realtimerendering.com/s2025/content/SOUSA_SIGGRAPH_2025_Final.pdf) |
| Unreal 5 | Nanite writes a visibility buffer, then a G-buffer; deferred; Lumen, virtual shadow maps, TSR [V] | Nanite supports no forward shading, MSAA, VR stereo or translucency. Lumen and MegaLights need the deferred path. For VR Epic recommends forward plus MSAA, which loses SSR, SSAO and contact shadows (https://dev.epicgames.com/documentation/en-us/unreal-engine/nanite-virtualized-geometry-in-unreal-engine, https://dev.epicgames.com/documentation/en-us/unreal-engine/forward-shading-renderer-in-unreal-engine) |
| Decima (Horizon Forbidden West) | A thin 32-bit visibility pre-pass and deferred texturing in compute, overlapped with shadow rendering, with software VRS. Built mainly for alpha-tested foliage overdraw. Gains 0.2 to 0.6 ms on PS4, up to 2.5 ms when overlapped [V] | https://media.gdcvault.com/GDC+2022/Speaker+Slides/AdventuresWithDeferred_McLaren_James.pdf |
| Call of Duty | "Effectively mixes Forward+ with Visibility Buffer style rendering", tuned for software VRS [V] | https://research.activision.com/publications/2021/09/geometry-rendering-pipeline-architecture |
| AC Shadows (Anvil) | RT diffuse and specular GI: screen-space first, then the BVH (49% of pixels), with a probe cache. Diffuse GI is about 7.1 ms on PS5 and 2.65 ms on an RTX 4070 at 1440p [V] | https://advances.realtimerendering.com/s2025/content/Advances%202025%20-%20Raytracing%20the%20world%20of%20Assassin's%20Creed%20Shadows.pdf |
| Godot 4 | Forward+ is clustered forward. Its depth pre-pass writes normal and roughness, which SSR, SSAO, SSIL and contact shadows read [V/S] | https://docs.godotengine.org/en/stable/tutorials/rendering/renderers.html |
| Unity | URP Forward+ (clustered, MSAA) or deferred (no MSAA). HDRP's forward always runs a depth pre-pass, with screen-space effects in both paths [V] | https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@17.0/manual/Forward-And-Deferred-Rendering.html |
| Bevy | Depth, normal and motion-vector pre-passes as a "thin G-buffer", deferred as an option, experimental meshlets [S] | https://docs.rs/bevy/latest/bevy/core_pipeline/prepass/index.html |

## Forward+, deferred and a visibility buffer

- [V] **Burns and Hunt:** a visibility buffer stores as little as 4 bytes a sample against 20 or more for a G-buffer. At 1080p with 8 samples, that is 64 MB against 398 MB. Transparent surfaces still need a forward pass (https://jcgt.org/published/0002/02/04/paper.pdf).
- [V] **Hable, on an RTX 3070 at 1080p** (https://filmicworlds.com/blog/visibility-buffer-rendering-with-material-graphs/):

  | Triangle size | Visibility buffer | Deferred |
  | --- | --- | --- |
  | Large | 3.01 ms | 2.57 ms |
  | 8 to 10 px | 2.96 ms | 3.85 ms |
  | About 1 px | 4.34 ms | 6.43 ms |

  The visibility buffer has a fixed cost of about 0.3 ms and needs analytic derivatives in materials. Upscaling shrinks triangles on screen, which favours it.
- [A] **Where each wins:**
  - **Visibility buffer:** tiny triangles, heavy alpha-tested overdraw, many materials, high resolution with MSAA.
  - **Clustered forward:** MSAA, VR, transparency, per-material shading models, and simple engineering.
  - **Deferred:** many lights per pixel, and decals and screen-space effects for free. It cannot do MSAA, and the Anime preset needs a shading-model ID or a forward pass of its own [S].
- [V/S] Every forward engine above that offers screen-space effects adds a **thin G-buffer** in its pre-pass: depth, normal and roughness, and motion. Doom, Godot, Bevy and HDRP's forward path all do.

## Recommendation for us

[A] **Clustered forward with a thin G-buffer pre-pass, GPU-driven,** which is our current direction completed. Precisely:

1. **The pre-pass:**
   - Every opaque and cut-out draw renders depth plus three targets:
     - normal, octahedral, in RG16;
     - roughness and a material and preset byte, in RG8;
     - motion, in RG16F;
     - with the stencil keeping today's ground bit.
   - At 1080p that is about 12 bytes a pixel, so about 25 MB of writes a Frame [calc]. That is a small fraction of today's MSAA targets.
   - Shading then draws with `EQUAL` and no `discard`.
2. **Screen-space effects read the pre-pass:** GTAO with real normals, contact shadows, SSR and later SSGI, TAA, and any denoiser. NRD, for instance, asks for exactly unjittered motion, normal plus linear roughness, and view-space Z [V, https://github.com/NVIDIA-RTX/NRD].
3. **Clustered light, decal and probe lists:** one froxel grid in compute, as `rendering.md` designs. Doom shows the same grid carrying decals, and its light grid even feeds particles and glass.
4. **MSAA stays possible,** for VR and Ultra, because shading is forward. The pre-pass and the shading draws share the sample count.
5. **Anime keeps per-material shading.** Its depth-only lines can also read the normal target for creases, which the depth alone misses.
6. **Ray tracing, when it comes,** is a visibility tool over the same frame: shadows, AO and probe GI. It is not a second renderer. Doom and AC Shadows both use it that way [V].

**Not now:**

- **A full visibility buffer.** Our triangles are not pixel-sized: terrain Nodes, and tree levels of 1k to 10k triangles. Foliage overdraw, the one case where it wins here, is what the pre-pass already removes from shading.
  - Measure after N1: if the cut-out pre-pass itself dominates, a Horizon-style visibility pass for foliage alone is the next step. It can replace the pre-pass's foliage bucket, not the frame.
- **Deferred.** It gives up MSAA, VR's simplest path and per-preset shading, for many-light performance that clustered forward also reaches.

## Why this is foundation

[A] The pre-pass's targets are the contract every later feature reads:

- **M4:** skinned bodies and Vehicles must write motion and normals.
- **M4's boat:** water's SSR and refraction read depth and normals.
- **M7:** village lamps need the light grid.
- **Later:** a denoiser needs the same inputs.

Adding a target after those passes exist means touching each of them. So N1 of the [nature foundation](../plans/nature-foundation.md) builds the full thin G-buffer, not depth alone.
