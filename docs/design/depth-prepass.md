# Depth pre-pass

Status: built in N1a of the [nature foundation](../plans/nature-foundation.md), motion in N1c · Package: `CaelithasEngine.Rendering` (`ThinGBuffer`, `ViewPass`, `TerrainDraw`, `SpirvInvariance`, `SpirvInterface`; `mesh.slang`, `terrain.slang`, `impostor.slang`, `shading.slang`, `instances.slang`)

Every surface the Views draw goes first into depth and a thin G-buffer, then is shaded once where its depth is `EQUAL` to what the pre-pass kept. Shading no longer pays for foliage overdraw, and every later screen-space effect reads this Frame's surface: GTAO (N1b), motion (N1c), TAA (N2). Why a thin G-buffer and not deferred or a visibility buffer: [visual-foundation-pipeline.md](../research/visual-foundation-pipeline.md). How engines build one, invariance and early-Z: [nature-depth-prepass.md](../research/nature-depth-prepass.md). Measured: [nature-results-core.md](../plans/nature-results-core.md#n1a-depth-pre-pass-with-equal-shading).

## What it writes

Each View's early, late and foliage draws, the Anime hulls and terrain go first into the **depth pre-pass**: depth, the ground bit and the **thin G-buffer** (`ThinGBuffer`), three targets the `views` pass writes beside the depth target:

- **Normal target** (`R16G16_UINT`): the surface's normal in view axes, octahedral, each half a unorm16. It is the interpolated vertex normal, flipped on a back face, without normal maps: an Impostor's is its frames' stored normal, terrain's its ground normal.
- **Material target** (`R8G8_UINT`): perceptual roughness in 255ths, the material's factor without textures (terrain's layers by their rule weights), and the material byte: the Shading Preset's index, what drew the pixel (solid, cut-out, terrain, Impostor, outline), whether it sways in the wind, whether it is inside a Detail Level fade. 0 where nothing drew.
- **Motion target** (`R16G16_SFLOAT`): where the pixel's surface was on the last Frame's screen less where it is, in widths and heights of its View, +y down, no jitter (section [Motion](#motion)). 0 where nothing drew.

Cut-outs fetch only their alpha in the pre-pass, and cut-outs and fades `discard` only there; under MSAA a cut-out writes its sample mask there. Then one shading scope replays every phase's compacted indirect commands and terrain's Node lists with depth `EQUAL`, writes off and no stencil, so every pixel, or every covered sample, is shaded once. The sky fill and the terrain wireframe stay `GREATER_OR_EQUAL`. `EQUAL` needs the same bits from both draws of a vertex: every vertex entry point places its vertex through one function, and every placing shader compiles with `ShaderFloats.Precise`, which now also decorates the SPIR-V position `Invariant` (`SpirvInvariance`), as the pinned Slang cannot. Each entry point passes on only what its fragment shader reads, and each pipeline gives only the attributes its vertex shader reads (`SpirvInterface`), so the validation layer warns of no unused interface.

Under MSAA the G-buffer is multisampled with the pre-pass and resolves to sample 0, as integer targets must; motion, a float target, can only average its samples, which across an edge names neither surface but stays 0 where nothing moved, and TAA, its reader, turns MSAA off (N2a); depth resolves to the nearest sample where the device can, so at an edge the two may name different surfaces. Its readers (GTAO in N1b, TAA in N2) come later. `DrawCounts` reports the pre-pass apart (`PrePassTriangles`, `PrePassCommands`), and counts the Anime hulls in both.

## Motion

Every pre-pass vertex shader places its vertex twice through the one placing function: with this Frame's **pose** and with the last Frame's (`Pose` in `instances.slang`). Both clip positions' x, y and w are interpolated at the centroid, since at a multisampled edge the pixel's centre lies outside the triangle where the two extrapolate towards w = 0, and the fragment divides them (`motionOf`). A vertex whose every input is the same bits as in the last Frame takes this Frame's position as the last (`sameBits`): a driver compiles the `Invariant` position and the second placement differently, which left half-float steps in a still scene, and this way a still pixel's motion is exactly 0 and its second placement is skipped. A reader takes a 0 where nothing drew as the sky, reprojected by the camera's turn alone. The last Frame's pose is:

- **Camera:** each View's last view rows, projection, wind and wind clock in its constants (`ViewPass.Motion`), by the View's index. A View's first Frame takes this one's.
- **Instances:** a record never moves; a group's or MeshInstance's place, turn and scale live in its `GroupView`, which each keeps per View for one Frame (`Seen`) and the ring carries beside this Frame's. The last `GroupView` is relative to the last camera, so the Scatter's widening and the wind's calm take that camera's distance. A group new this Frame takes this one's.
- **Wind:** the same `swayed`, at the last clock with the last wind ([foliage.md](foliage.md#wind)).
- **Terrain:** a Node's samples moved by the eye's move since the last Frame, morphed by their distance then, and turned by the last body-to-camera turn (`TerrainDraw.MotionOf`, one 48-byte record per terrain per View, named by `NodeRecord.morph.w`). Unreal's Landscape keeps this Frame's morph ([research](../research/nature-motion-vectors.md)); ours costs only the shift.
- **Impostors:** the card turns to face each camera, which is no motion of the tree on it. Per pixel, the point the frames' blended depth puts on the ray is placed by both poses: the vertex shader passes the difference of the two mesh-to-view transforms, exactly 0 when still, so no second card is built.

Placement order and `Invariant` hold for both: the last pose's position is a separate output, and this Frame's sums are untouched. A placing path added later (skinned bodies and Vehicles in M4, grass in N6) writes normals and motion in the pre-pass too ([rendering.md](rendering.md#gotchas-we-design-around)).

## Known limits

- **Fade bands shade twice where two Detail Levels coincide.** Their dither is complementary in the pre-pass, but the shading draws never discard, so where both levels have bit-identical triangles both pass `EQUAL` and the later one shades over the first. It costs time, not looks; N2b, which reworks the fades' dither, owns it.
- **Coincident surfaces** of one depth, such as two coplanar cards, shade twice the same way.
- **Motion has no last Frame past a cut:** a View whose camera jumps, changes Reference Frame or is replaced keeps its index and so its last pose; the motion then points at the old view. TAA (N2a) resets on cuts.
- **A Node split or merged, or an instance changing Detail Level, between two Frames** gets this Frame's geometry placed by the last pose: the pop itself has no motion.

## Tests

`MotionTests` holds a still scene to zero motion in every pixel, across Seeds and camera stops, and reads motion back against a CPU twin for a moving camera, a swaying tree and a morphing terrain Node. `ViewTests` reads the G-buffer of a turned cube under a turned camera back, Photoreal single-sampled and Anime under 4x MSAA, against a CPU ray cast: each face's normal in view axes, the material's roughness, the material byte, and 0 where nothing drew. `MaterialShaderTests` checks that every placing shader's position is `Invariant`. The validation layer, on in every Gpu test, fails a pipeline that gives too few attributes and warns of unused interfaces.
