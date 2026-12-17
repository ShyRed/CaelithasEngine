# Nature foundation results: the rendering core

What the rendering core sessions of the [nature foundation](nature-foundation.md) built and measured, N1 to N4 ([briefs](nature-foundation-sessions-core.md)).

## N1a. Depth pre-pass with `EQUAL` shading

**Result:** Built ([depth-prepass.md](../design/depth-prepass.md); research [nature-depth-prepass.md](../research/nature-depth-prepass.md)). Each View draws its early, late and foliage phases, the Anime hulls, Impostors and terrain into depth, the ground bit and a thin G-buffer (an octahedral view normal in `R16G16_UINT`, roughness and a material byte in `R8G8_UINT`). Cut-outs and fades discard only there. One shading scope then replays every phase's commands with depth `EQUAL`, writes off and no `discard`. `ShaderFloats.Precise` decorates the vertex position `Invariant`. Each vertex entry point passes on only what its fragment shader reads, and each pipeline gives only the attributes its vertex shader reads, so the validation layer is quiet: a 10 s walk under validation on an RTX 5090 logged no warning.

**Measured** (RTX 5090, driver 617.14, slice 23's 60 s walk at 1920 × 1080, Photoreal, High, MSAA off, warm cache; before is main at 0391e98; ms, median of the runs, p50 / p95):

| | Before (3 runs) | After (2 runs) |
| --- | --- | --- |
| GPU Frame | 3.81 / 5.19 | 2.76–2.80 / 3.87–3.99 |
| `views` pass | 2.73 / 3.39 | 1.64–1.69 / 1.95–2.28 |
| Foliage: draw before; pre-pass + shading + finish after | 1.88 / 2.41 | 0.52–0.55 + 0.67 + 0.04 = 1.24 / 1.5–2.0 |
| Solid instances, Impostors and terrain, early and late phases: draws before; pre-pass + solid shading after | 0.67 / 1.01 | 0.08 + 0.19–0.22 = 0.27–0.30 / 0.37–0.52 |
| `shadows` pass | 0.83 / 1.86 | 0.76–0.84 / 1.69–1.84 |

- **The foliage draw's GPU time falls by a third at equal content:** 235,460 visible instances both ways. The solid work falls by more than half: its shading no longer runs for pixels the foliage covers.
- **Counts:** `DrawCounts` keeps the Views' triangles and draws as the shading's, each command once, and reports the pre-pass apart; under Anime the hulls now count too. Walk p50, Views and cascades: 5.25M + 5.08M triangles and 208 + 64 draws before; the same after, with the pre-pass's 5.3M triangles and 209 draws besides (measured while the counts were doubled: 10.6M and 418 for the Views).
- **A third after run was void:** frame intervals p95 70 ms and 821 slow Frames. Something else loaded the machine; every pass's p95 rose with it.
- **Pixels:** without the `Invariant` decoration the new path matched every old foliage golden on the 5090 to 2/255. With it, swaying vertices' depth moves by a few units in the last place. The MSAA cut-out mask is turned by depth's bits, so foliage-msaa, -anime and -msaa-sky move 458 to 1,173 pixels with their means within 0.01 of 255, and foliage-wind one pixel. Those four lavapipe goldens were recaptured. Every other golden holds.

**Changed from the plan:**
- The pre-pass writes the interpolated vertex normal and the material's roughness factor, not normal-mapped values. The cut-out pre-pass costs one alpha fetch (research, section 5).
- Under MSAA the G-buffer resolves to sample 0, not the nearest sample. N1b decides whether GTAO needs a compute resolve.

**Follow-ups:**
- **Fade bands shade twice** where two Detail Levels' triangles coincide: both pass `EQUAL` in shading. For N2b, which reworks the fades' dither ([depth-prepass.md](../design/depth-prepass.md#known-limits)).
- **Reroll the MSAA mask:** so that a few units in the last place of depth do not move it, roll it from the pixel and the instance instead. Its own golden change.

## N1c. Motion vectors

**Result:** Built ([depth-prepass.md](../design/depth-prepass.md#motion); research [nature-motion-vectors.md](../research/nature-motion-vectors.md)). The pre-pass writes a third target, motion in `R16G16_SFLOAT`: the surface's place on the last Frame's screen less its place on this one, in View widths and heights. Every vertex path places each vertex again through its own placing function with the last Frame's camera, group transforms, wind clock and terrain eye; an Impostor's pixel moves as the surface its frames' depth puts on the ray. No measured runs (GPU class –); each pre-pass vertex that moved is now placed twice.

**Tested** (`MotionTests`, RTX 5090 and lavapipe): a still scene of every path (a MeshInstance, a swaying tree, its Impostor, terrain, Anime's hulls under 4x MSAA) holds motion +0 or −0 in every pixel over three Seeds and three stops, and a still Frame allocates nothing. Against a CPU twin of the vertex shaders, rasterised at the pixel centres, a moving camera and cube, a swaying tree and morphing terrain Nodes match within the half-float's rounding, the floats' placement and Vulkan's guaranteed 4 sub-pixel bits: at worst 0.34, 0.08 and 0.57 of that bound over 1,577, 1,714 and 11,239 pixels. 1,035 terrain pixels differ from a twin that keeps this Frame's morph by more than the bound, so the morph is checked.

**Changed from the plan:**
- **Exact 0 by input, not by arithmetic.** The 5090 compiles the `Invariant` position and the second placement differently, so equal inputs left 1 to 2 half steps in about 600 swaying, 4,000 terrain and 100 other pixels of a still scene. A vertex whose camera, group transform, and for a swaying one wind and clock, are the same bits as the last Frame's now takes this Frame's position as the last. Impostors and foliage in still air are guarded the same way.
- **Centroid interpolation** of both clip positions: at a 4x MSAA edge the pixel's centre lies outside the triangle, where they extrapolated towards w = 0 and one sample clamped at 64 widths.
- **Motion resolves by average under MSAA:** Vulkan has no sample-0 resolve for a float target. TAA turns MSAA off.
- **A last Frame belongs to a View, not an index** (the review): the last pose holds only after a recorded Frame with the same `View` at its index and its camera in the same Reference Frame. By index alone, removing one of two splitscreen Views handed its pose to the other, and a Frame that never acquired its image paired one Frame's camera with another's groups.

**Follow-ups:**
- **Measure the second placement** in N2a's or N4a's walk: the pre-pass's vertex work doubles while the camera moves.
- **Pops have motion of their own:** a Detail Level or Node change is placed by the last pose, and a camera's jump within its frame keeps its motion ([depth-prepass.md](../design/depth-prepass.md#known-limits)). N2a resets history on cuts.
- **Check the still branch:** whether Slang emits a branch or a select for the guard decides whether a still vertex skips its second placement; worth a look at the SPIR-V when N2a measures.

