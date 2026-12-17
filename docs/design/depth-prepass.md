# Depth pre-pass

Status: built in N1a of the [nature foundation](../plans/nature-foundation.md) · Package: `CaelithasEngine.Rendering` (`ThinGBuffer`, `ViewPass`, `TerrainDraw`, `SpirvInvariance`, `SpirvInterface`; `mesh.slang`, `terrain.slang`, `impostor.slang`, `shading.slang`)

Every surface the Views draw goes first into depth and a thin G-buffer, then is shaded once where its depth is `EQUAL` to what the pre-pass kept. Shading no longer pays for foliage overdraw, and every later screen-space effect reads this Frame's surface: GTAO (N1b), motion (N1c), TAA (N2). Why a thin G-buffer and not deferred or a visibility buffer: [visual-foundation-pipeline.md](../research/visual-foundation-pipeline.md). How engines build one, invariance and early-Z: [nature-depth-prepass.md](../research/nature-depth-prepass.md). Measured: [nature-results-core.md](../plans/nature-results-core.md#n1a-depth-pre-pass-with-equal-shading).

## What it writes

Each View's early, late and foliage draws, the Anime hulls and terrain go first into the **depth pre-pass**: depth, the ground bit and the **thin G-buffer** (`ThinGBuffer`), two targets the `views` pass writes beside the depth target:

- **Normal target** (`R16G16_UINT`): the surface's normal in view axes, octahedral, each half a unorm16. It is the interpolated vertex normal, flipped on a back face, without normal maps: an Impostor's is its frames' stored normal, terrain's its ground normal.
- **Material target** (`R8G8_UINT`): perceptual roughness in 255ths, the material's factor without textures (terrain's layers by their rule weights), and the material byte: the Shading Preset's index, what drew the pixel (solid, cut-out, terrain, Impostor, outline), whether it sways in the wind, whether it is inside a Detail Level fade. 0 where nothing drew.

Cut-outs fetch only their alpha in the pre-pass, and cut-outs and fades `discard` only there; under MSAA a cut-out writes its sample mask there. Then one shading scope replays every phase's compacted indirect commands and terrain's Node lists with depth `EQUAL`, writes off and no stencil, so every pixel, or every covered sample, is shaded once. The sky fill and the terrain wireframe stay `GREATER_OR_EQUAL`. `EQUAL` needs the same bits from both draws of a vertex: every vertex entry point places its vertex through one function, and every placing shader compiles with `ShaderFloats.Precise`, which now also decorates the SPIR-V position `Invariant` (`SpirvInvariance`), as the pinned Slang cannot. Each entry point passes on only what its fragment shader reads, and each pipeline gives only the attributes its vertex shader reads (`SpirvInterface`), so the validation layer warns of no unused interface.

Under MSAA the G-buffer is multisampled with the pre-pass and resolves to sample 0, as integer targets must; depth resolves to the nearest sample where the device can, so at an edge the two may name different surfaces. Its readers (GTAO in N1b, motion in N1c, TAA in N2) come later. `DrawCounts` reports the pre-pass apart (`PrePassTriangles`, `PrePassCommands`), and counts the Anime hulls in both.

## Known limits

- **Fade bands shade twice where two Detail Levels coincide.** Their dither is complementary in the pre-pass, but the shading draws never discard, so where both levels have bit-identical triangles both pass `EQUAL` and the later one shades over the first. It costs time, not looks; N2b, which reworks the fades' dither, owns it.
- **Coincident surfaces** of one depth, such as two coplanar cards, shade twice the same way.

## Tests

`ViewTests` reads the G-buffer of a turned cube under a turned camera back, Photoreal single-sampled and Anime under 4x MSAA, against a CPU ray cast: each face's normal in view axes, the material's roughness, the material byte, and 0 where nothing drew. `MaterialShaderTests` checks that every placing shader's position is `Invariant`. The validation layer, on in every Gpu test, fails a pipeline that gives too few attributes and warns of unused interfaces.
