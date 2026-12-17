# Visual foundation: what produces a photoreal meadow and forest

Date: 2026-12-17. Part of [visual-foundation.md](visual-foundation.md). Question 1: break a reference screenshot of a photoreal summer meadow and forest into techniques and assets. Use shipped engines and talks, and for each say how much is technology and how much assets.

Tags: [V] read at the source this session, [S] a secondary source or search summary (named), [M] memory, re-verify, [A] analysis.

## The reference

The screenshot comes from a solo developer's custom-engine progress video, "[Chlorophyll Engine] 10M Trees - 15km² Test" (https://www.youtube.com/watch?v=VC_NUxbeA0E) [V, page title]. Reading it layer by layer [A]:

| Layer | What shows | What makes it |
| --- | --- | --- |
| Foreground meadow | Knee-high grass, thousands of blades per m², varied height and tint, small yellow flowers, soft and with no aliasing | Dense blades, clumped colour, a flower variety, temporal anti-aliasing (TAA) |
| Meadow to horizon | No visible end of the grass. The far field is the same green with a sheen | Ground shading that continues the grass's colour, with blades thinned and widened |
| Forest belt | Continuous deciduous canopy, rounded crowns, deep self-shadowed interiors | Scanned or authored leaf clusters, canopy-scale occlusion, stable soft shadows |
| Distant hills | Forest as a textured carpet, aerial haze, clear-cut meadows | Patch proxies or the ground's own colour for the forest, plus atmosphere |
| Sky | Cumulus with soft edges, blue gradient | Volumetric or authored clouds |
| Light | Overcast-soft sun, no harsh contrast, no shadow shimmer | Skylight, ambient occlusion at several scales, filtered shadows, and a tone curve |

The engine's own forum thread [S, https://www.resetera.com/threads/chlorophyll-engine-10m-trees-15km%C2%B2-test-tech-demo-rip-gpu.1714517/] says:

- a visibility buffer with meshlets;
- the GPU culls cells of trees by terrain occlusion and frustum, then descends to branch and leaf groups by projected screen error;
- each tree has coarse voxel levels, and whole forest patches far away are voxel proxies;
- virtual shadow maps plus screen-space shadows;
- **assets from scans**, adapted from existing packs, with no hardware ray tracing.

## How shipped engines get this look

### Ghost of Tsushima: grass

[V] From the GDC 2021 slides (https://archive.thedatadungeon.com/ghost_of_tsushima_2020/documents/gdc_2021/gdc_2021_procedural_grass_in_got.pdf):

- **Generation:** a compute shader per tile turns each lane into a jittered grid position. It culls by distance, frustum and occlusion, and reads grass type and height from a texture. A second dispatch writes the indirect arguments.
- **Blades:** each blade is a cubic Bézier built in the vertex shader, 15 vertices near and 7 far, with a blend between them.
- **Clumps:** procedural Voronoi clumps own the facing and the colour.
- **Shading:** rounded normals, specular anti-aliasing from the clump normal, and constant translucency.
- **Far field:** the slides list "far LOD texture on terrain", proxy instances for fields, shadow impostors, and screen-space shadows. There is no velocity for grass.

[S] Write-ups add more (https://tigerabrodi.blog/what-we-can-learn-from-grass-in-ghost-of-tsushima-renders, https://jairsantana.com/posts/grass/):

- each tile doubling drops 3 of 4 blades and widens the rest;
- far terrain is tinted toward the grass tip colour;
- about 83k blades at about 2.5 ms (unverified by its own source).

Outerra (2012) is the same idea, published [V] (https://outerra.blogspot.com/2012/05/procedural-grass-rendering.html):

- a 30 cm canopy mask drives both the blades and the distant ground texture;
- 7-vertex blades;
- each level halves the count and doubles the width.

**Technology versus assets** [A]: about 80/20. A few colour ramps and blade shape curves, and the rest is the system.

### Horizon Zero Dawn and Forbidden West: vegetation

[V] Sanders, GDC 2018 (https://media.gdcvault.com/gdc2018/presentations/gilbert_sanders_between_tech_and.pdf):

- **Authoring:** trees were made in SpeedTree, Maya, Houdini and Photoshop.
- **LODs:** trees have 5 levels, about 10k, 2.6k and 1.2k triangles, then about 200 plus a fading billboard, then a 12-triangle billboard. Plants go 2k, 800, 140, then 8. Grass has three levels of 10 to 36 triangles.
- **Alpha:** cut-outs are signed-distance alpha with mips rebuilt to keep coverage at the test value, plus a depth prime.
- **Shadows:** separate cheap caster meshes, and a 1.5 km height-field cascade.
- **Wind:** one global wind field in compute, about 150 µs.
- **Team:** three people made the nature assets.

Placement was GPU-generated at run time and art-directable (van Muijden, GDC 2017, https://gdcvault.com/play/1024700/GPU-Based-Run-Time-Procedural) [S]. Forbidden West moved to a visibility-buffer pre-pass with deferred texturing in compute because artists wanted denser foliage (McLaren, GDC 2022, https://media.gdcvault.com/GDC+2022/Speaker+Slides/AdventuresWithDeferred_McLaren_James.pdf) [S].

**Technology versus assets** [A]: about 50/50. Authored trees and atlases, with procedural placement and a strong runtime.

### Far Cry 5: biomes

[V] Carrier, GDC 2018 (https://media.gdcvault.com/gdc2018/presentations/ProceduralWorldGeneration.pdf):

- Houdini biome recipes run in nightly builds. Artists paint biomes, and forest placement adapts as the terrain is reshaped.
- The outputs are terrain texture layers, vegetation, roads, water and fog.

The assets are authored; the procedural part is placement and ground layers.

### Frostbite: terrain

[V] Widmark, GDC 2012 (https://media.gdcvault.com/gdc2012/slides/Programming%20Track/Widmark_Mattias_Terrain_in_Battlefield3a.pdf):

- **Cost:** procedural shader splatting cost 10 to 20 ms on PS3. Caching it in a procedural virtual texture brought full-screen terrain to 2.5 to 3 ms, with 0.2 to 0.5 ms of tile compositing.
- **Decoration:** trees, rocks and grass ride the terrain quadtree as instance lists, driven by the splat masks and a colour map overlay.

### Unity: Book of the Dead

[V] (https://unity.com/blog/industry/book-of-the-dead-photogrammetry-assets-trees-vfx):

- Scans of 50 to 90M triangles were decimated to about 1M, then delit.
- Trees combined GrowFX procedural upper trunks with scanned lower trunks.
- Needles, grass and shrubs use Quixel scanned atlases.
- Normals were edited so branches blend into the trunk.

**Technology versus assets** [A]: about 30/70. HDRP lighting, but the look is the scans.

### Unreal Engine 5: Nanite foliage, PCG, TSR and Lumen

- [V] **Nanite Foliage** (5.7, experimental, off by default; https://dev.epicgames.com/documentation/unreal-engine/nanite-foliage):
  - assemblies of up to 65k part instances;
  - distant clusters become 4 × 4 × 4 voxel bricks instead of billboards;
  - Nanite skinning replaces vertex-offset wind, at about 0.1 ms for 100k bones.
- [S] The Witcher 4 tech demo ran at about 60 fps on a base PS5, and NVIDIA showed it at 58 fps on an RTX 4070 at 1440p with DLSS (https://www.pcgamer.com/hardware/the-witcher-4s-leafy-glory-is-all-down-to-epics-nanite-foliage-and-largely-so-is-the-fact-it-can-run-ray-traced-at-60-fps-on-a-lowly-ps5/, https://www.techspot.com/news/111936-nvidia-shows-witcher-4-forest-demo-running-path.html).
- [V] **PCG** is points, filters and spawners, with hierarchical generation (https://dev.epicgames.com/documentation/en-us/unreal-engine/procedural-content-generation-in-electric-dreams). Electric Dreams' assets are Megascans.
- [S] **TSR** is Unreal's default anti-aliasing, and MSAA exists only with the forward renderer (https://dev.epicgames.com/documentation/unreal-engine/anti-aliasing-and-upscaling-in-unreal-engine).

**Technology versus assets** [A]: about 50/50. Unreal's showcase look is Megascans plus Nanite, Lumen and TSR.

### SpeedTree

- [S] Leaf maps come from photographed or scanned leaves or Megascans atlases. SpeedTree packs them into a composite atlas (https://docs.speedtree.com/doku.php?id=real-time_modeling_tips).
- [S] The runtime SDK comes only in the Enterprise tier, priced on request. The Modeler exports FBX, OBJ and USD (https://store.speedtree.com/buy-try/, https://www.cgchannel.com/2024/09/unity-releases-speedtree-10/).

SpeedTree's look is its leaf textures and its artists' tuning. The branching method itself is ordinary procedural modelling, which our Generators already do.

### Clouds

[V] Schneider, Advances 2015 (https://advances.realtimerendering.com/s2015/The%20Real-time%20Volumetric%20Cloudscapes%20of%20Horizon%20-%20Zero%20Dawn%20-%20ARTR.pdf):

- **Cost:** the naive cost was about 20 ms. Shipped, it was about 2 ms in 20 MB.
- **How:** a quarter-resolution buffer updates 1 pixel in 16 per Frame and reprojects the rest.
- **Noise:** a 128³ Perlin-Worley and a 32³ Worley texture.

Hillaire's 2020 sky model, which we already use, is about 0.3 ms at 720p on a GTX 1080 (https://blog.selfshadow.com/publications/s2020-shading-course/hillaire/s2020_pbs_hillaire_slides.pdf) [V]. Clouds rely on temporal reprojection, so they come after TAA.

## What this means for us

[A] Four of the reference's six layers depend first on things we lack, not on more of what we have:

1. **TAA:** soft, alias-free grass and leaves. Every engine above ships it. Ghost's grass, Horizon's dithered fades, Unreal's foliage and clouds all lean on it.
2. **A grass system, not grass meshes:** blades generated per tile, clumped, thinned and widened, and continued by the ground's colour.
3. **Leaf, bark and grass surfaces with real-world detail.** In every shipped example these come from photographs or scans, and none uses textures generated from noise. This engine's focus is generated content, so its route is Generators that model what the photographs capture: venation, margins, twig structure, growth-driven bark and colour variance. [visual-foundation-generators.md](visual-foundation-generators.md) covers how close that gets.
4. **A far field:** the forest as the ground's colour or a patch proxy past about 1 km, and clouds.

Our Generators' structure (skeletons, levels, placement) matches what shipped pipelines automate. The gap is in the surface detail the Generators produce and in the renderer's temporal foundation. Details: [visual-foundation-rendering.md](visual-foundation-rendering.md) and [visual-foundation-content.md](visual-foundation-content.md).
