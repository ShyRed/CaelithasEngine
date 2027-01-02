# Nature N9a: Caster Levels and the shadow cache

Date: 2026-12-19. Part of the [nature foundation index](index-nature-foundation.md). Builds on [visual-foundation-rendering.md](visual-foundation-rendering.md) (section 3, Shadows) and [sun-shadows.md](../design/sun-shadows.md) (4 x 2048² D32 cascades; 0 and 1 redraw every Frame with swaying casters; 2 and 3 redraw on texel snap, sun turn, content change or every 240 Frames).

Tags: [V] read at the cited source this session, [S] a secondary source (a summary, a snippet, a frame study), [M] memory, unverified, [calc] our arithmetic, [A] our assessment. Unreal's source and Epic's Fortnite blog (blocked) were not readable, so those claims are [S] or [M].

## 1. Horizon Zero Dawn: separate caster meshes

- [V] Sanders, GDC 2018, "Between Tech and Art: The Vegetation of Horizon Zero Dawn", slides (https://media.gdcvault.com/gdc2018/presentations/gilbert_sanders_between_tech_and.pdf). Sun shadows use four cascades, crossfaded with alpha blending:

| Cascade | Map | Reach |
| --- | --- | --- |
| Compartment | 1024² | Aloy only |
| 0 | 2048² | 8 m from the camera |
| 1 | 2048² | 80 m |
| Distant | 1536², height-field based | a 1.5 km x 1.5 km region around the camera |

- [V] Vegetation: "Separate Visual Meshes and Shadow Casting Meshes", with their own meshes, textures and shaders for cascades 0 and 1. S1 is the LOD3 visual mesh, alpha-tested and animated, depth-only shader. S2 has even fewer triangles, is not alpha-tested and not animated, depth-only shader. The summary slide lists "Shadow Casters separate" among what worked.
- [V] Visual LODs for scale: trees about 2600 triangles at LOD2, about 1200 at LOD3; plants about 2000, 800 and 140. All movement comes from one global wind field.
- [V] The slides do not say which of S1 and S2 serves which cascade, how the height field is built or refreshed, or any shadow cost.
- [S] An auto-generated summary of the video (https://videohighlight.com/v/wavnKZNSYqU) says shadow LOD was first picked by camera distance and popped; the fix was to draw objects into specific cascades by fixed distance, so every object in a cascade uses one shadow LOD. [A] This matches our rule that a caster's Level follows its cascade, not the camera.
- [M] Forbidden West's vegetation shadows: no talk found.

## 2. Doom: cached static shadow map, copy, draw dynamic on top

- [S] Coenen's Doom Eternal frame study (https://simoncoenen.com/blog/programming/graphics/DoomEternalStudy): shadows go into one persistent 4096 x 8196 (sic) 24-bit depth texture; static geometry is cached in the map and credited to id's SIGGRAPH 2016 talk; "as long as nothing in the view of the light moves, there is no need to update the shadows". When a dynamic object in a light's frustum moves, the cached map is copied into the active map and the dynamic geometry is drawn on top. "When the light moves, the entire scene has to be redrawn from scratch." Lights share an atlas, with larger tiles for important, large or near lights. The sun uses cascades; no count or sizes are given.
- [V] id's 2016 and 2020 slide decks (https://www.advances.realtimerendering.com/s2016/Siggraph2016_idTech6.pdf, https://advances.realtimerendering.com/s2020/RenderingDoomEternal.pdf) carry no shadow-cache text in their extracted slides, so the above stays one secondary source.
- [V] Activision, Infinite Warfare (https://www.activision.com/cdn/research/2017_DD_Rendering_of_COD_IW.pdf), same pattern for local lights: a static cache holds D16 maps with static geometry only. Miss: render static geometry into the active map, copy it into the cache. Hit: copy cache to active. Then draw dynamic geometry. A cached light is stale if the light moved, anything moved inside its frustum, or an update was forced. The 4 to 8 active maps per frame are picked by priority. It names no sun caching.

## 3. Unreal virtual shadow maps: invalidation

All [V] on Epic's page (https://dev.epicgames.com/documentation/en-us/unreal-engine/virtual-shadow-maps-in-unreal-engine) unless noted.

- Caching is on by default (`r.Shadow.Virtual.Cache`). Pages render only for on-screen pixels. Smooth camera movement is not a major source of new pages; fast movement near objects, big disocclusions and cuts are.
- Any light movement or rotation invalidates all of that light's pages. A moving, added or removed caster invalidates the pages its bounds overlap, seen from the light. Inflated bounds plus low light angles cause needless invalidations.
- Two depth copies are kept, static and dynamic, so a moving dynamic caster does not redraw static pages. "Generally, if a mesh is a static mesh and is set to Static mobility, it will be cached as static."
- World Position Offset, Pixel Depth Offset, skeletal animation and tessellation invalidate their pages every frame: the displacement is unknown until render time. Advice for foliage: contact shadows, LODs without WPO at distance, or no shadow casting at distance.
- Per-primitive Shadow Cache Invalidation Behavior: Auto (default; follows WPO and transform changes), Always, Rigid (suppress WPO invalidations), Static (also suppress transform invalidations; moving it gives an undefined result). WPO Disable Distance limits where WPO applies; no default value is given.
- Directional light: clipmap levels each cover twice the previous radius at the same resolution; levels 6 to 22 by default, level 6 covers 64 cm.
- The page does not describe how clipmaps pan with the camera. [S] A search snippet of Epic's Fortnite Chapter 4 tech blog (the page itself returned 403) says caching is hard with animated trees and a continuously moving sun, and that the page parameterization, not just the data, changes with the camera. [M] Panning in whole-page steps, so only the exposed strip is new, is how we remember VSMs working; not read.

## 4. Scrolling a cached cascade

- [V] Insomniac, "CSM Scrolling" (Acton, Day and Hastings, SIGGRAPH 2012; https://advances.realtimerendering.com/s2012/insomniac/Acton-CSM_Scrolling(Siggraph2012).pdf). Per frame: keep a cache of "static" geometry; scroll it for the camera's change; render static geometry into the exposed edges; render newly static geometry into the cached area; copy the cache to the final map; render non-static geometry into the final map.
- [V] "Static" means not moved for t seconds (their example: 5). The cache is invalid if the camera's field of view changes or static geometry moves. Assumptions: the camera does not change radically, the light's direction and shape are stable, and moved geometry can be identified.
- [V] Lateral scrolling (perpendicular to the light) is a point-sampled lookup with the UV shifted by the camera's delta in the light's frame. The scrolled-in area is clamp-to-border at 1.0.
- [V] Depth scrolling (along the light) needs all stored depths offset by the camera's delta depth. Gotchas on the slides: the near plane, the far plane (clamp to 0.0) and the clear value 1.0, which must not be offset.
- [V] The exposed area is split into slabs (thin oriented boxes) and static geometry whose bounds overlap a slab is drawn; coarser geometry tiles overlap fewer slabs. Result: about 70% of static geometry is not drawn into the CSM.
- [V] CRYENGINE's cached cascades (https://www.cryengine.com/docs/static/engines/cryengine-3/categories/1114113/pages/21267738): from a chosen cascade outward, cascades are drawn once and kept, centred on the camera, and recentre (a full redraw, which may stall a frame) when the camera nears the border. More than 16 km of range; about 130 MB by default; a separate LOD for cached objects (`e_ShadowsCacheObjectLod`). Dynamic casters can opt out of the cache and draw into the standard cascades (`DynamicDistanceShadows`); moving objects otherwise keep stale shadows.
- [V] Unity HDRP (https://docs.unity3d.com/Packages/com.unity.render-pipelines.high-definition@16.0/manual/Shadows-in-HDRP.html, .../shadow-update-mode.html): Update Mode On Enable and On Demand cache. Mixed caching (static casters cached, dynamic every frame, at the cost of memory and a blit) is on the asset for directional lights. "The shadow cascades of a directional light are always view dependent", so a cached cascade goes stale as the camera moves or turns, and the user must request updates, one cascade at a time (`RequestSubShadowMapRendering`). Light movement can trigger an update past `cachedShadowTranslationUpdateThreshold` and `cachedShadowAngleUpdateThreshold`; no defaults are given. [A] The page describes no scrolling.
- [M] Sun-turn thresholds in other engines (Frostbite, Far Cry, Assassin's Creed): none found. Ours is 0.05° for the grid, since lengthened for Low's far cascade ([sun-shadows.md](../design/sun-shadows.md#refresh)).
- [calc] A cascade's texel is 2r / (size - 1). A scroll step in whole texels keeps texels aligned (the texel snap we already do); an exposed strip then holds `ceil(|dx| / texel)` columns, so panning at walking speed redraws a few columns. **Corrected on 2027-01-01:** this note said that a turn redraws none, as the sphere fit is rotation-invariant. Only its size is: its centre lies ahead of the camera and swings round it, so a turn scrolls every cascade ([#747](https://github.com/ShyRed/CaelithasEngine/issues/747)). Cascades centred on the camera, as CRYENGINE's above, don't.

## 5. Caster LOD and foliage proxies

- [V] Horizon (section 1) is the one shipped design found with an explicit opaque, non-animated, cheaper caster beside an alpha-tested, animated LOD3 caster.
- [V] Unreal's Nanite page (https://dev.epicgames.com/documentation/en-us/unreal-engine/nanite-virtualized-geometry-in-unreal-engine): masked materials and WPO are supported; WPO meshes are culled in smaller clusters, so displacement must be clamped; foliage is "filled with holes and cannot really occlude itself". No guidance on leaf casters.
- [S] Forum reports (UE 5.5 and 5.6) of Nanite foliage losing self-shadowing at distance and of WPO-enabled foliage casting no shadows in a given version: the cost of a coarser or voxelised caster is a lost or wrong self-shadow, as seen by the receiver.
- [V] Unity's SpeedTree page (https://docs.unity3d.com/2020.3/Documentation/Manual/SpeedTree.html): billboards turn to face the light in the shadow pass. A search summary adds a per-LOD cast-shadows switch, with the billboard LOD ignoring it; the page itself does not say so.
- [M] SpeedTree's own shadow-LOD export settings: not found.
- [A] The mismatch: a receiver leaf is lit by a caster that has different leaf positions (fewer, larger, or opaque). Its own leaves are tested against a surface that is not theirs, so a bias that works for one Level shows acne or light leaks on another. The fix is one bias per Level and the receiver reading the Level it is paired with (our swaying receivers already read the rest pose in cascades 2 and 3).

## What N9a takes

- [A] Split casters by cascade, as Horizon does: cascade 0 takes the visual caster (cut-out, swaying); every later cascade takes an opaque, rest-pose Caster Level. The Level is fixed per cascade ([S] popping note).
- [A] Cache every cascade from 1 on, not only the far ones: once cascade 1's casters are still, nothing in it moves but MeshInstances, and the baseline's tail is the far cascades' whole redraws ([nature-results-baseline.md](../plans/nature-results-baseline.md)).
- [A] Store a cached cascade with wrap rather than copying it (Doom, Infinite Warfare, Insomniac copy): absolute cell x lives at texel x + phase mod size, so a whole-texel scroll moves no texel and needs no copy. The receivers hold each tap inside the box, then add the offset; a dirty rect that crosses the wrap draws in up to four viewport offsets.
- [A] Hold the depth origin instead of scrolling depth, so Insomniac's near, far and clear-value gotchas never arise: the box keeps its cell along the light with extra reach away from the sun, and redraws whole when the camera passes it.
- [A] Invalidate by bounds, as Unreal does: a changed caster's old and new bounds, seen down the light, become dirty rects; a light turn past 0.05°, a new texel or a reset redraws whole, one cascade a Frame. A rolling band replaces the 240-Frame whole redraw as the safety net.
- [A] A sky-visible far cascade beyond 1 km can follow Horizon's height-field cascade (1536², 1.5 km) later; N9a does not build it ([sun-shadows.md](../design/sun-shadows.md) defers it).

## Reference Set

Six CC0 or public-domain photographs in the reference library's `scenes/tree-shadows/`, outside the repository; sun heights are estimates from the shadows. The set is thin on spruce: no photograph shows a lone spruce's ground shadow, only forest sun patches.

| Photograph (`treeshadows_`) | Shows | Source, author, licence |
| --- | --- | --- |
| `avenueshadow_EGS` | Broadleaf avenue in early leaf, dapples of 20–60 cm on a lane, sun about 50° | [Commons](https://commons.wikimedia.org/wiki/File:Kalmthout_platteland_22apr2007.jpg), EGS, PD |
| `crownshadowmeadow_Thirteenfri` | Low sun (20–30°): long soft-edged shadow tongues over tall grass at 5–25 m | [Commons](https://commons.wikimedia.org/wiki/File:Setagaya-file1.jpg), Thirteen-fri, CC0 |
| `birchcrowndapple_FonsHeijnsbroek` | A thin birch crown's shadow: lit gaps of 10–50 cm | [Commons](https://commons.wikimedia.org/wiki/File:A_ditch_full_of_duckweed_with_birches_on_the_wet_peat_borders;_North-Netherlands,_spring_2012.jpg), Fons Heijnsbroek, CC0 |
| `beechdapplefloor_DickMudde` | Two old beeches: dense crowns, oval flecks of 20–60 cm, under a third of the floor lit | [Commons](https://commons.wikimedia.org/wiki/File:Beuk_-_Dick_Mudde.jpg), Dick Mudde, PD |
| `spruceforestdapple_Wcarter` | Spruce forest: sun patches of 0.3–2 m in deep shade | [Commons](https://commons.wikimedia.org/wiki/File:Path_to_a_sunny_patch_in_Gullmarsskogen_ravine_1.jpg), W.carter, CC0 |
| `spruceforestlowsun_Wcarter` | Spruce forest, sun 20–30° raking in: banded, soft-edged shadows | [Commons](https://commons.wikimedia.org/wiki/File:Path_to_a_sunny_patch_in_Gullmarsskogen_ravine_4.jpg), W.carter, CC0 |

- [calc] The sun's 0.53° gives a penumbra of 0.93 cm per metre from caster to ground: 14 cm under a crown 15 m up, 47 cm at 50 m. Cascade 1's texel (about 0.12 m on High) and 5 × 5 filter blur over about 0.6 m, so the Caster Level's shape finer than that never shows.
- [calc] At the walk's 30° sun a shadow is 1.73 times its caster's height: about 43 m for a 25 m crown.
- [M] No primary figure for a single crown's sun transmission (beech or spruce) was found; stand-level studies only.
- **Targets, by eye at the Edge and Interior stops:** beech crowns' shadows keep lit gaps and flecks (not solid blobs); spruce shadows are denser than beech; no step where cascade 0's leafy shadow hands over to cascade 1's Caster Level (40–60 m); no shadow shape that does not follow its tree's crown.
