# Nature foundation results: the rendering core

What the rendering core sessions of the [nature foundation](nature-foundation.md) built and measured, N1a to N2b ([briefs](nature-foundation-sessions-core.md)). From N2c on: [nature-results-core-2.md](nature-results-core-2.md).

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

## N1b. GTAO on the pre-pass

**Result:** Built ([sky-ambient.md](../design/sky-ambient.md#occlusion); research [nature-gtao-prepass.md](../research/nature-gtao-prepass.md)). Each View runs GTAO between its depth pre-pass and its shading, from this Frame's depth and the pre-pass's normal target, and the shading reads it at its own pixel with a depth-aware upsample. The reprojection of last Frame's result, its image pairs and the View-index tags are gone: no Frame of lag on a moving object or camera, occlusion in a resize's first Frame, no 1-px ring beside an inset, no limit of 8 Views. Under MSAA depth and stencil resolve at the last pre-pass scope. `ViewPart.Occlusion` times GTAO apart.

**Measured** (laptop RTX 3070, 115 W, driver 617.14, power-capped at P0; slice 23's 60 s walk at 1920 × 1080, Photoreal, High, MSAA off; before ff4a7ce, after 02298ed, an N1b-only pair; one discarded warm-up, then 3 runs each, alternating; ms, p50 / p95, range over the runs):

| | Before (GTAO inside `Finish`) | After (`Occlusion`) |
| --- | --- | --- |
| GTAO | 0.252–0.253 / 0.270–0.271 | 0.249–0.250 / 0.268–0.284 |
| GPU Frame | 12.87–13.21 / 19.41–19.68 | 12.93–13.31 / 19.43–19.71 |
| `views` pass | 7.67–7.96 / 8.42–8.82 | 7.73–8.01 / 8.47–8.90 |

- **GTAO costs the same:** the normal rebuilt from depth reused texels the main pass fetched anyway, so reading the pre-pass's normal saves no measurable time, as the research expected. The gain is correctness, not speed. The GPU Frame moves by +0.03 ms on the means, inside the runs' spread of 0.45 ms. Content was equal: about 235,535 visible instances and 9.9M View triangles both ways.
- **The RTX 5090 tripwire number is still owed:** the desktop was taken back during the runs, and its one partial before run is not used.
- **Tests:** `AtmosphereTests` checks that a moved block's crease is as dark in its first Frame as once settled (main fails it, 1.165 against 0.858), and `MaterialTests`' inset check no longer leaves out a ring. Smoke run on the rebased head: `LocalGpu` passed, 2 of 2.
- **Goldens:** twelve lavapipe goldens recaptured and checked by eye (dawn, foliage, scatter grass, materials, both presets; sky dawn; views depth): AO on leaves, at sphere silhouettes and at inset edges moves by a few levels, means by at most 0.2 of 255. Terrain and Impostor goldens hold.

**Changed from the plan:** no compute resolve under MSAA: where sample 0 holds no surface the normal faces the camera ([research](../research/nature-gtao-prepass.md#5-msaa-edge-normal-and-depth-from-different-surfaces)).

**Follow-ups:**
- **The 5090's GTAO time** for N4a's tripwire table, in the next measured block on the desktop.
- **Half-resolution texel mapping:** at an odd View offset the texel's rebuilt position is up to a pixel off the pixel it sampled. Harmless at the 6% depth tolerance; N2c's Render Scale is the place to align it.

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

## N2a. Jitter, history and the resolve

**Result:** Built ([temporal-aa.md](../design/temporal-aa.md); research [nature-taa.md](../research/nature-taa.md)). `RenderingSettings.TemporalAa` jitters each View by Halton (2, 3) over 8 phases and resolves it after the Scene passes, before exposure, Glare, bloom, local exposure and the UI, with MSAA off under it. Engine default off; the sample turns it on from Low to Ultra (Ultra's MSAA 4x goes).

**Measured** on the RTX 5090 at 1920 × 1080, High, Photoreal, sunrise+150m, 20 s walks, two with TAA and two without, alternating:

| Pass | p50 (ms) | p95 (ms) |
| --- | --- | --- |
| `taa source` (the copy) | 0.012 | 0.012 |
| `taa` (the resolve) | 0.075 | 0.080 |
| TAA in all | **0.087** | **0.092** |

Under the brief's 0.1 ms. The walks' whole GPU Frame varied more between runs (p50 2.3 to 3.1 ms) than TAA costs, so no Frame-level difference is claimed. Frame interval p95 16.7 ms in all four (vsync).

**Tested** (`TemporalAaTests`, lavapipe and the RTX 5090; the laptop RTX 3070 also ran it): eight jitter phases, each rendered alone just after a cut and averaged with Karis's weights, are the reference. Eight Frames from a cut reach a mean error of 0.0023 on the 5090 and 3070 (one Frame: 0.0136). A cut gives its phase alone, bit for bit. A camera yawing 0.4 px a Frame reaches 0.0155 against one Frame's 0.0141: the Catmull-Rom resampling softens a moving image back to one sharp Frame's error (a reversed reprojection measured 0.032). Goldens `taa-foliage` and `taa-foliage-anime`; a Frame under TAA allocates nothing. With TAA off, every existing golden and `MotionTests` are unchanged.

**Changed from the plan:**
- **No reactive target:** the Anime hull's line, from the material byte, takes at least half of the current Frame. Fades are not reactive, since N2b makes their dither temporal ([research](../research/nature-taa.md)).
- **A wider clip box for still pixels:** Salvi's 1σ inside the 3 × 3's min and max halved the error only to 0.0061 on the tree, as it clipped twigs only some phases see; still pixels now take 2.5σ, not held to the min and max, narrowing to 1σ inside them by one pixel of motion.
- **Review fixes:** a value the resolve computes past FP16 is capped, not zeroed; the history's sky motion is clamped like the target's; the depth test allows for the camera's own step backwards; the history is freed when TAA turns off; a turning-camera test covers reprojection and the sky's turn.
- **Cuts:** besides the motion's (a View or Reference Frame change, a Frame not recorded), `View.Cut()`, a turn past 60 degrees in one Frame and a jump: a step 64 m off the last Frame's, so speed alone never cuts.

**Follow-ups:**
- **Softness in motion:** TAA is stable but soft while the camera moves; N2c's reconstruction filter or a sharpening pass should win the leaf detail back, judged at the stops in motion.
- **The laptop 3070 and the AMD iGPU** have no TAA timing yet: the 0.3 ms budget on a 3060-class GPU stands unmeasured.
- **The Close stop** waits for N4b's named poses; the sheets show Meadow, Edge and the walk's end.
- **Sky objects** draw unjittered; the HDR checklist runs again on the laptop now that bloom, Glare and exposure follow the resolve.

## N2b. Temporal dither, fades and GTAO

**Result:** Built ([foliage.md](../design/foliage.md#msaa), [sky-ambient.md](../design/sky-ambient.md#occlusion); research [nature-temporal-dither.md](../research/nature-temporal-dither.md)). Under TAA each jitter phase offsets every cut-out's threshold (bit-reversed eighths) and the fade's dither (sixteenths 3k mod 8), so a still pixel's eight thresholds are stratified and the history averages it to its coverage within 1/8. Without TAA the dither is unchanged; every non-TAA golden is. GTAO under TAA takes XeGTAO's spatio-temporal noise by the jitter phase, one slice fewer and a 3 × 3 blur; a View's first Frame after a cut keeps the full preset. **The fade band's double shading is removed:** the coarser level's clip depth is scaled by 1 − 2⁻¹⁵ in the placement both passes share, so only the level the pre-pass kept passes `EQUAL` (`ViewTests` fails without it: 1296 of 1296 pixels shaded twice).

**Measured** on the laptop RTX 3070 (115 W, driver 617.14) at 1920 × 1080, High, Photoreal, TAA on, 20 s walks, before (main 6cb7a09) and after (ae2f05f) alternating twice after a warm-up each; ms, mean of two runs, p50 / p95:

| Pass | Before | After |
| --- | --- | --- |
| GTAO (`Occlusion`) | 0.210 / 0.233 | **0.145 / 0.160** |
| `taa` | 0.403 / 0.459 | 0.391 / 0.429 |
| GPU Frame | 12.17 / 17.96 | 12.16 / 18.08 |

GTAO falls 31% at Medium; the Frame is unchanged within noise, as GTAO is under 2% of it. No 5090 number: the change is relative, and N1b's 5090 GTAO of about 0.044 ms puts the saving near 0.014 ms there.

**Tested:** `InstanceCullTests` holds every pixel's cut-out and fade share over the eight phases within one phase, and the fade's one-level and 8 × 8 promises under every phase's offset. `TemporalAaTests` converges the tree to 0.0033 against one Frame's 0.0210 (RTX 5090; the reference now averages the dither too). `taa-foliage` and `taa-foliage-anime` recaptured; the tree's leaf edges read as soft coverage.

**Changed from the plan:**
- **Orders, not blue noise:** the per-phase offsets keep the interleaved gradient noise and R2 and step them in orders searched over all 8! permutations, rather than a blue-noise texture; the joint pass of a cut-out edge inside a fade can still miss the product by up to 2.7 of 8 phases.
- **Shadow casters** keep the static dither: cascades have no jitter and no history.

**Follow-ups:**
- **Fast motion:** TAA's clipping can hold one phase's pattern for a Frame or two while the camera moves fast; judge in N2c's motion checks.
- **The Close stop** is reached with `--advance 120` from the Edge still until N4b's poses.
