# Small flora research (CaelithasEngine) - 2026-12

Date: 2026-12-14. Legend: [V] = fetched and checked this session (URL given); [S] = search summary or secondary source (named); [M] = from memory, re-verify. [calc] = our arithmetic, [A] = analysis.

Scope: **Bush** and **Grass** clump Generators for M3 (slice 8): blade and card geometry, Detail Level counts, blades per clump, bush triangle budgets, flowers and ground cover. Extends the grass notes in [flora-generators.md](flora-generators.md) (Ghost of Tsushima in outline, ProcThreeTree grass) and the wind word in [flora-wind.md](flora-wind.md). GPU placement is in [gpu-scatter.md](gpu-scatter.md).

Fetch record: the Ghost of Tsushima slides and the Horizon Zero Dawn 2018 vegetation PDF both exceeded the fetch tool's 10 MB limit; the Horizon 2017 talk has no slides on its Vault page. Their numbers below are [S], from summaries. SpeedTree docs answered 403 again.

## 1. Ghost of Tsushima grass

**Findings**
- [S] Each blade is a cubic Bezier. Position and derivative are cheap, and the derivative gives the normal. Tilt moves the tip, bend moves the middle. Slides at https://archive.thedatadungeon.com/ghost_of_tsushima_2020/documents/gdc_2021/gdc_2021_procedural_grass_in_got.pdf, read through a search summary and https://tigerabrodi.blog/grass-in-ghost-of-tsushima (fetched, [V] for what that blog says, [S] for the talk).
- [S] 15 vertices per blade near, 7 far, blended across the switch. Distant tiles are twice as big with the same blade count, so each step drops 3 of 4 blades. Very far: the grass is a texture on the terrain. Blades per tile, tile size and switch distances are not in any source I could read.
- [S] Voronoi clumps set height, colour, facing and lean. Per-blade data: clump facing, clump colour, height, width, tilt, bend, side curve. A blog gives about 83 000 blades on screen at 2.5 ms; unverified.
- [S] Short grass folds spare vertices into a second blade. Edge-on blades are widened in view space so they never shrink to a sliver. Wind is 2D noise over time, shared with cloth and particles.
- [S] The wind weight has no `t^2` term in the talk summaries I found. A hobby write-up says amplitude scales with the square of height fraction (https://csarko.sh/research/grass-and-trail-realism, fetched). This matches our plan but is not evidence from the talk.

**For us** [A]: our blades are quadratic Beziers, not cubic like Ghost's, with 7, 5 and 4 vertices against Ghost's 15 and 7. We use a clump mesh, not one blade per lane, so the vertex count per blade can be lower and the clump count carries density. Take two ideas: widen blades with distance, and thin density by distance in Scatter, not in the mesh.

## 2. Horizon Zero Dawn and Forbidden West

**Findings**
- [S] Gilbert Sanders, GDC 2018 (https://media.gdcvault.com/gdc2018/presentations/gilbert_sanders_between_tech_and.pdf, over the size limit): grass has three LODs. LOD1 is 20 to 36 triangles with the high shader, LOD2 10 to 18 with the high shader, LOD3 10 to 18 with the low shader. Animation is scaled down with distance, and vertices are pushed toward the ground by a percentage of object height with distance, which hides the pop. No ambient occlusion on grass. Alpha-tested meshes render in two passes. Summary via a web search of the Vault page.
- [S] Grass there is alpha-tested card meshes, not blade geometry, as far as the summaries say. Not confirmed from the slides.
- [S] van Muijden, GDC 2017 (https://gdcvault.com/play/1024700/GPU-Based-Run-Time-Procedural): placement runs on the GPU from a data-driven graph, deterministic and locally stable. No density figures found. Already used in [gpu-scatter.md](gpu-scatter.md).
- [S] Forbidden West, GDC 2022 (https://media.gdcvault.com/GDC+2022/Speaker+Slides/AdventuresWithDeferred_McLaren_James.pdf): deferred texturing was built because alpha-tested jungle foliage had massive overdraw.

**For us** [A]: HZD's whole-clump LODs are 10 to 36 triangles. Our Level 1 (48) and Level 2 (32) are heavier than HZD's LOD2 and LOD3. Sinking grass into the ground with distance is a cheap fade for Level 3 to terrain; we have no alpha fade, so this is the way to hide the last switch.

## 3. Cards against blades

**Findings**
- [V] Epic: masked materials add "a lot of overdraw" and the mask function costs; masked foliage stays flat cards. Its advice is real geometry for Nanite foliage. https://dev.epicgames.com/documentation/en-us/unreal-engine/nanite-foliage
- [V] Epic also says wind offsets inflate bounds and raise overdraw (same page).
- [V] A naive masked-foliage pass in dense forest measures 8 to 15 times overdraw; a depth prepass for the alpha test plus a depth-equal shading pass brings it to about 1 to 2 times. https://app.cinevva.com/blog/2026-05-11-foliage-overdraw (a blog, not a vendor).
- [V] A devlog measured opaque blade mesh at 11.54 ms against alpha-masked cards at 11.08 ms, so the opaque blades lost. Its cause: thin blade triangles fill 2x2 pixel quads only partly, which costs about what the alpha test costs. https://maximus-diximus.itch.io/kithbound/devlog/1670921/the-grass-was-the-whole-problem. One hobby scene, one GPU, no hardware named: weak, but it is the only direct measurement found.
- [S] A GameDev.net thread: discarded fragments cost nearly a full fragment. https://gamedev.net/forums/topic/668085
- [S] Cut-out geometry is a known technique: tools turn a card's texture into a mesh that follows the mask (the CardCutter Blender add-on), and a Hellblade II write-up says foliage cards were converted to geometry cut to the mask. Both secondhand. None found as sparse as 6 triangles; the known ones are dense.

**For us** [A]: the cut-out card is a real technique and fits our no-alpha-test rule. A 6-triangle spike card has large triangles, so little quad waste, and it covers a ground area like three tall spikes. Its weakness is silhouette: three spikes per plane read as "grass" only from far. The Kithbound result warns that thin blades at Levels 1 and 2 may cost as much as cards. Measure Level 2 (4 vertices per blade) against Level 3 in Preview before fixing the switch distance.

## 4. How many blades per clump

**Findings**
- [S] Unreal landscape grass density is in instances per 10 m^2, UI maximum 1000. Typical dense values: 400 to 1000, so 40 to 100 clump instances per m^2. https://dev.epicgames.com/documentation/unreal-engine/API/Runtime/Landscape/FGrassVariety (search summary of the guide, not Epic's text).
- [S] A marketplace clump pack averages about 70 triangles per clump.
- [S] A hobby scene (Day Hike): tufts of 290 triangles near and 130 far out to 110 m, 0.32 and 0.40 m tall; a carpet of 20 triangles out to 40 m. Clutter total about 0.97 M triangles and 28 draws. https://csarko.sh/research/grass-and-trail-realism
- [calc] Our clump disc is r = 0.15 m, area 0.0707 m^2, so 16 blades give 226 blades per m^2 inside it. Clump spacing of 0.25 m (16 clumps per m^2) tiles the ground with overlap: 256 blades per m^2 near.
- [calc] 1M instances over a 100 m disc (31 416 m^2) is 32 per m^2 if spread evenly, or 509 blades per m^2 at 16 blades. A falloff is cheaper. Example rings, clumps per m^2 halved each step: 0 to 20 m at 16, to 40 m at 8, to 80 m at 4, to 100 m at 2. Counts: 20 100 + 30 200 + 60 300 + 22 600 = 133 000 instances, 13% of the budget.
- [calc] Triangles for that example at Levels 0, 1, 2, 3 (80, 48, 32 and 6 per clump): 1.6 M + 1.45 M + 1.9 M + 0.14 M = 5.1 M triangles. Dominated by Level 2.

**For us** [A]: 16 clumps per m^2 is below Unreal's 40 to 100, so the meadow may read thinner; raise the near density before raising blades per clump. Shipped numbers vary too much to fix a count from. Triangle cost, not instance cost, is the limit: 1M instances cost 0.3 ms to place, yet 5 M triangles of thin blades will cost more. Prefer fewer, wider blades at Level 2 (for example 8 of 16, doubled width) so its triangle count falls to 16, near HZD's 10 to 18.

## 5. Bushes

**Findings**
- [S] SpeedTree: library real-time trees run 1 000 to 12 000 triangles at the top LOD. The compiler has a LOD count, near and far distances, and a billboard start and end that fade it in; "squeeze to billboard" flattens the last mesh toward the billboard. Unity builds have 3 or 4 mesh LODs plus a billboard. Search summaries of https://docs.speedtree.com/doku.php?id=real-time_modeling_tips (403 on fetch). No shrub-specific budget.
- [S] One vegetation tool budgets bushes at 0.7 to 2k triangles at LOD0 in card mode (1.1k typical), 2.0k in mesh mode. https://github.com/badsadcode/NoorVegetation (small project).
- [S] Tree chains for scale: 14 490, 3 984, 1 154, then a 2-triangle impostor (Godot guide); 15k, 11k, 5k then a 117-triangle billboard (Simplygon). Each level is about 3 to 4 times lighter. https://dev.to/eviston/how-to-build-a-forest-in-godot-4-that-doesnt-kill-your-fps-multimesh-lod-and-visibility-ranges-1oi6 and https://www.simplygon.com/blog/04a89922-2cd3-4ea6-84af-19cf453c05c2
- [V] Space colonisation with points near the envelope gives shrub shells (Runions et al. 2007, quoted in [flora-generators.md](flora-generators.md)). Many stems from the ground is the usual shrub form.

**For us** [A]: 4 000 triangles is above the one bush budget found (0.7 to 2k) but inside tree practice; the drop to 800 is a 5x step, larger than the usual 3 to 4x, and only two mesh levels is fewer than SpeedTree's 3 or 4. Offsetting facts: a bush is small on screen, and the 800-triangle level sits where tree chains put LOD2. Keep two levels, but let the Preview tool compare 4 000 with 2 000, and make the 800 level the one that matches the Impostor's silhouette ("squeeze").

## 6. Flowers and ground cover

**Findings**
- [S] Flowers as grass variants: a design issue treats meadow flowers as grass clumps whose blades become stems with a flat petal star and centre, with crossed cards mid range and colour baked into the ground far away; placement stays in the grass system. https://github.com/GlennSong/raytracer-clang/issues/136 (a hobby repo).
- [S] A Unity grass package puts procedurally cut quad-cross heads on the blade tips (daisy, cup, umbel, spike, puff, clover), mixes kinds by weight and clumps them into drifts. Heads under about 3 pixels shrink away. Its lawn preset enlarged heads to 5.6 to 6.2 cm because 'earlier flowers were nearly invisible'. https://github.com/coen22/com.cone.grass/pull/89 and /96
- [S] Ground cover (clover, dandelion, daisy, moss) is rosettes of short wide leaves beside the grasses. https://github.com/Noisemaker111/jgengine/pull/2807

All hobby or small-project sources; no AAA talk found.

**For us** [A]: the plan (flowers as thin-stem variant, petal-star head in a second material slot, ground cover as short wide near-flat blades) matches these. Two cautions: make heads big enough to see at 1440p (5 to 6 cm and up), and have heads shrink to nothing under about 3 pixels instead of popping.

## Choices this drives (as built in slice 8)

- **Grass levels:** 7, 5 and 4 vertices, then the 6-triangle cut-out card, whose spikes have the blades' one-sided area. Level 2 keeps every second blade at twice the width: 16 triangles for a 16-blade meadow clump (80, 48, 16 and 6). Still to measure in slice 19: Level 2 against Level 3 on the GPU, since thin triangles may cost like alpha test.
- **Distance:** sink grass toward the ground near the end of Level 3, as HZD does, and widen blades with distance (slice 19).
- **Density in Scatter:** 16 clumps per m^2 near, halved per ring: about 133 000 instances to 100 m. Triangles are the limit, not instances.
- **Wind:** the Wind Word in every vertex, like trees: the lever rises linearly along the blade and the shader squares it, so grass and trees share one wind path. No source showed Ghost of Tsushima's weight.
- **Bushes:** two Detail Levels plus an Impostor, at 2,400 and 700 triangles (a 3.4x step), inside the 0.7 to 2k bush range found.
- **Flowers and ground cover:** variants of the grass Generator: heads 5.6 cm across by default; ground cover as short, wide leaves lying low.
- **Open:** the Ghost and Horizon numbers are summaries; read the slides when a route exists.
