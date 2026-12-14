# Flora wind data research (CaelithasEngine) - 2026-12

Date: 2026-12-14. Legend: [V] = fetched and checked this session (URL given); [S] = search summary or secondary source; [M] = from memory, re-verify. [calc] = our arithmetic, [A] = analysis.

Scope: how much per-vertex data tree wind needs, and how to lay it out for the foliage renderer (M3 slices 14 and 17). Split from [flora-generators.md](flora-generators.md), which covers the skeleton, mesh, Detail Levels and colliders. The question for slice 7: is a 4-byte **Wind Word** per vertex enough?

## 1. SpeedTree

**Findings**
- [S] Wind is driven by vertex weights, not bones, in nested levels: Global (trunk sway from height above the ground), Branch 1, Branch 2 (children of Branch 1), Leaf ripple (along the normal), Leaf tumble (rotation about the leaf's anchor), Leaf twitch, Frond ripple. Presets add levels: Fastest is global only, then ripple, branch, tumble. Every docs.speedtree.com page (advancewind, vertex_properties, windvfx, windunity) answered 403, so this is from search summaries of https://docs.speedtree.com/doku.php?id=advancewind and https://docs.speedtree.com/doku.php?id=vertex_properties .
- [S] Per vertex: branch data of 4 floats (weight and packed direction for each of two branch levels), 3 floats of leaf or frond data (packed growth and ripple directions, a scalar), a flags float and a 3-float leaf anchor: 8 to 11 floats. Same pages.
- [V] Unity's SpeedTree 8 shader reads branch wind from `TEXCOORD0.zw`, the leaf anchor from `TEXCOORD1.zw` plus `TEXCOORD2.w`, and leaf or frond wind from `TEXCOORD3.xyz`, with `TEXCOORD3.w` the geometry type. https://raw.githubusercontent.com/Unity-Technologies/Graphics/master/Packages/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8Passes.hlsl
- [V] Its branch wind takes a weight and a packed branch direction; global wind scales with height and can renormalise to keep the shape; wind strengths and frequencies are uniforms. https://raw.githubusercontent.com/TwoTailsGames/Unity-Built-in-Shaders/master/CGIncludes/SpeedTreeWind.cginc

## 2. Unreal Pivot Painter 2.0

**Findings**
- [V] Two RGBA textures per model: pivot position plus parent index, and the element's forward axis plus its length. Each vertex's UV2 points at its element's texel; the shader walks up to four levels (own, parent, grandparent, great-grandparent) and rotates each about the axis `cross(forward, wind)`. https://tianc377.github.io/posts/TreeWindAnimationWithUnrealPivotPainter/
- [S] The sample material handles 4 levels and 30 000 elements (1.0 had 3 000); indices are stored as integers inside floats. Epic's own pages returned a table of contents or 403. https://dev.epicgames.com/documentation/unreal-engine/pivot-painter-tool-2.0-in-unreal-engine
- [A] It buys rigid rotation about the true pivot, so limbs never stretch. Weights alone translate vertices.

## 3. Crytek and Unity

**Findings**
- [V] Crysis main bend: per instance, from the vertex's height and a wind vector, then the vertex is rescaled to its old distance from the centre, so the bend keeps length. Detail bend from painted vertex colour: R edge stiffness, G per-leaf phase, B leaf stiffness, A baked ambient occlusion. https://developer.nvidia.com/gpugems/gpugems3/part-iii-rendering/chapter-16-vegetation-procedural-animation-and-shading-crysis
- [V] Unity's built-in tree wind takes 4 scalars: branch phase, edge flutter, primary bend, secondary bend, fed from vertex colour `xy` and a UV pair. It translates vertices and does not keep length. https://raw.githubusercontent.com/TwoTailsGames/Unity-Built-in-Shaders/master/CGIncludes/TerrainEngine.cginc
- [V] ProcThreeTree ships one RGBA8 word: weight, phase, flex, size. The weight rises linearly along the blade or limb; any easing is in the shader. https://raw.githubusercontent.com/SamG-Coder/ProcThreeTree/main/src/leaf-wind.js

## 4. Answer: 4 bytes are enough for M3

- [A] Yes, for trunk bend, branch sway and leaf flutter. It matches Crytek's painted word and Unity's 4 scalars, and ProcThreeTree ships the same layout. Trunk bend needs no vertex data: height over the bounds, plus `WindStiffness` and a per-instance phase.
- [A] Not enough for SpeedTree-class motion: that keeps a direction per branch level and a leaf anchor for tumble. Without a direction, the sway axis comes from the wind and the limb's local frame, which a weight cannot give.
- [A] A second 4-byte stream, later, would add an octahedral limb direction (2 bytes) or a parent index for rigid rotation about the limb root (Pivot Painter style), and a second hierarchy weight. Add it only if Preview shows limbs stretching.
- [A] Stretch: keep amplitude small, limit it by the size byte, and optionally renormalise the distance from the limb root in the shader, as Crysis does.

## 5. The Wind Word as built (slice 7)

- [A] RGBA8 unorm, R low byte, in `MeshFileVertex.Color`:
  - R `lever`: accumulated down the hierarchy. A child's root takes its parent's lever where it grows, and the rest rises linearly to 1 at the tip: `lever = parentAtRoot + (1 - parentAtRoot) * distance / length`. It is 0 on the trunk. The shader squares it for a cantilever bend; baking the linear value keeps 8-bit precision at the low end.
  - G `phase`: per order-1 limb from the Seed; a child's phase is its parent's plus up to a quarter turn, from a hash. The parent's phase is not baked into the child's root, so a child's root follows its own phase: accepted for M3.
  - B `flutter`: 0 on bark, 0 at a leaf card's stem, 1 at its tip.
  - A `size`: the order-1 ancestor's length over tree height, setting the sway frequency.
- [A] Coarser levels keep the full skeleton's weights: a merged card takes its members' mean lever and size and its first member's phase, so every level sways alike.
- [calc] The renderer packs the 64-byte `MeshFileVertex` into its 32-byte foliage vertex (position f32x3, normal and tangent snorm8x4, UV f16x2, colour plus AO unorm8x4, wind unorm8x4): the Wind Word is copied as is. Slices 14 and 17 own that packing.

## Choices this drives

- **Wind Word** in vertex colour, as above; `TreeBundle.WindStiffness` per tree. No pivots, no per-vertex direction in M3.
- A second stream is a later, separate decision, made from Preview evidence.
