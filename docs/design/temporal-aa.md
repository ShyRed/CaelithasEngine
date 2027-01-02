# Temporal anti-aliasing

Status: built in N2a of the [nature foundation](../plans/nature-foundation.md); upscaling from the Render Scale and sharpening added in N2c ([render-scale.md](render-scale.md)) · Package: `CaelithasEngine.Rendering` (`TemporalAa`, `ViewPass.Temporal`, `View.Cut`, `RenderingSettings.TemporalAa`; `taa.slang`, `instances.slang`)

**TAA** jitters every View's projection by a fraction of a pixel each Frame and blends each Frame into an accumulated history, reprojected by the depth pre-pass's motion. Over eight Frames of a still scene that is eight samples per pixel, at the cost of one: it smooths what MSAA leaves alone, which is shading, sub-pixel leaves and the dither of cut-outs and fades. It replaces MSAA, which cost 1.0 to 1.7 ms on the RTX 5090 in slice 23's walk ([visual-foundation-rendering.md](../research/visual-foundation-rendering.md#1-temporal-anti-aliasing-and-upscaling-f)). Research and its sources: [nature-taa.md](../research/nature-taa.md). Measured: 0.087 ms p50 on the RTX 5090 at 1080p ([nature-results-core.md](../plans/nature-results-core.md#n2a-jitter-history-and-the-resolve)).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Setting | `RenderingSettings.TemporalAa`, off by default; MSAA is off while it is on | Renderer goldens keep their single-sample look; the sample's Quality table turns it on from Low up |
| Jitter | Halton (2, 3) from index 1, ±0.5 px, in `ViewConstants.jitter`; 8 phases at 100%, FSR's `ceil(8 r²)` below | Unreal's and Bevy's choice at 100%; FSR's phase count formula gives 8 there |
| Where it applies | Added to every placement's clip position, this Frame's and the last's | Motion stays unjittered, a still vertex still gives the same bits twice, `EQUAL` holds |
| Unjittered | Cull, Hi-Z test, shadows, GTAO, the sky and the Atmosphere's rays | Jitter is a separate constant, so only the vertex paths see it |
| Order | After every Scene pass, before exposure, Glare, bloom, local exposure and the UI | TAA is their firewall: none of them sees an aliased or jittered Frame |
| History | Two RGBA16F pairs the size of the Post Target, ping-ponged; colour with its sample count, and each pixel's front-most motion and distance | The count makes a still scene converge to the mean of its 8 phases, where clipping leaves the history alone; the second pair tells disocclusion |
| Resolve | 3 × 3 YCoCg moments, history clipped towards the box's centre: mean ± 1σ inside the 3 × 3's min and max once a pixel moves a pixel a Frame, ± 2.5σ unbounded when still. Upscaling, each sample counts by how near it lies to the pixel (`BoxReach`), but not at 50%, where a block shares one box | Salvi's variance clipping and Playdead's clip; a still pixel's twig that only some phases see stays. With one box for the pixels that share a 3 × 3, a moving shadow's edge came out in blocks (#666) |
| Weights | Current share `1 / samples` down to 1/16, or 1/8 for a pixel moving a pixel a Frame, blended in `c / (1 + luma)` | Fast convergence after a reset; Karis's weight stops a bright sample from flickering; fewer resamplings in motion |
| History filter | Catmull-Rom over 4 × 4 texel loads | Sharper than bilinear under motion, and no driver's filter precision in the result |
| Rejection | Motion from the front-most of the 3 × 3; off the View's area, a nearer surface in history that has moved off, or a motion change past 2.5 px all weigh the current Frame up | Karis's dilation; Godot's motion term; depth and motion together as the disocclusion test ([below](#disocclusion)) |
| Reactive | The Anime hull's lines take at least half of the current Frame | Their line has no motion of its own |
| Fleeting things | A pixel something without motion of its own covers, or just left, by the Fleeting Mask ([below](#fleeting-things)) | Particles, rain and tracers are gone before a history of them is worth anything |
| Water | Photoreal's liquid counts as moving a pixel a Frame: 1/8 at least, and the tighter clip | The level stands still while its glints move, and smeared. FSR has no such mark yet ([#364](https://github.com/ShyRed/CaelithasEngine/issues/364)) |
| Sharpening | RCAS after the resolve, from the history into the Post Target: 0.25 at 100%, 0.5 from 67% down ([render-scale.md](render-scale.md)) | Wins back the motion's softness; never feeds the history |

## Jitter and motion

`ViewPass.WriteTemporal` gives each View its phase: the last one plus 1, or 0 when the View has no last Frame. The offset in pixels, `TemporalAa.JitterOf`, becomes NDC units, `2 · offset / size`, in `ViewConstants.jitter`; `jittered()` in `instances.slang` adds `jitter · w` to a clip position. The mesh paths add it in `placedBy`, terrain in both branches of `placedTerrain` and the Impostor card in `placedCard`. The last Frame's placement takes this Frame's jitter too, so the difference of the two, the motion, has none, as [depth-prepass.md](depth-prepass.md#motion) requires. An Impostor's per-pixel motion places its points unjittered on both sides for the same reason. Shadow cascades have a jitter of 0.

## The two passes

- **`taa`** (`PostPhases.TemporalAa`): one compute dispatch per View over its area of the output. It reads the Scene Target, depth, motion and material targets at the Render Scale and the last Frame's history, and writes the Post Target (`StorageWrite`), the history and its motion and distance. Alpha is kept as the Scene Target had it: coverage. A barrier separates Views, since an inset may overlap. It is the default upscaler behind the seam ([render-scale.md](render-scale.md)).
  - **At exactly 50%, a thread a block** (`resolveHalfMain`): the 2 × 2 output pixels of a block take the same sample there, so the 3 × 3's moments, the motion and the clip box are worked out once for the four, and their history filters share 25 texel loads instead of taking 64. The picture is the per-pixel resolve's but for roundings: the sky's motion is taken at the block's middle, and the two phases whose jitter of a quarter texel leaves two samples equally near take one by rule. And an AMD integrated GPU takes 1.6 ms instead of 4.6 ([results](../plans/nature-results-igpu-savings.md#taa)). The pass was bound by the moments' arithmetic, which every pixel did for itself, not by its texture reads: a five-tap history filter saved 0.6 ms. Every other Render Scale keeps a thread a pixel: at 67% one to four pixels share a sample, and a thread a block would wait for the largest.
- **`taa sharpen`** (`PostPhases.TemporalAaSharpen`): RCAS from the history just written into the Post Target.

Where nothing drew, the motion target holds 0, and the resolve reprojects the pixel by the camera's turn alone, through the last Frame's projection. Every colour read or filtered is cleaned: NaN and negatives become 0, and the rest, infinity too, are capped at 60,000. The motion the history keeps is clamped to ±64 Views, as the motion target's. So neither the Scene Target nor the history can carry a NaN or an infinity. History drawn at another exposure is scaled by this Frame's `Exposure.Scale` over the last one's ([hdr-output.md](hdr-output.md)).

## Disocclusion

A pixel restarts when both hold:

- **A nearer surface is gone:** all four history texels around the reprojected point saw one nearer than 0.9 times what the 3 × 3 sees now, less the camera's own step.
- **It moved:** its motion in the history and the pixel's motion now lie at least `TemporalAa.CalmMotion`, 0.1 output pixels a Frame, apart.

Depth alone is not enough (#320). A twig thinner than a pixel, or any silhouette against something far, leaves the 3 × 3 in the Frames whose jitter misses it, so a still pixel restarted every few Frames and blinked between twig and sky. With the motion test, at the sample's Edge stop with a still camera and still air, about 98% fewer pixels vary by more than 80 of 255 and about half as many by more than 20; never restarting leaves the same rest ([results](../plans/nature-results-core-2.md#320-leaves-and-twigs-against-the-sky)).

**Why 0.1:** wider limits calmed a still scene no further, and in a CPU model of twigs before a textured hillside a limit of 0.25 raised the error at 0.15 to 0.24 px a Frame by 16 to 32%. The limit is per Frame, so at a lower frame rate less of a swaying crown stays under it.

**Views that go:** an inset at rest leaves its pixels in the history of the View under it, at rest like that View's own. In a Frame in which a View's last area is no longer resolved as it was, the limit is 0 and depth alone decides, for every View.

## Fleeting things

Some things move and have no motion in the motion target: sparks, dust, rain, a tracer, a flame's edge. The pre-pass doesn't draw them, so the pixel under them holds the motion of the ground behind. Followed by that, they smear and leave trails. How a pixel knows of them is one way for all, the **Fleeting Mask** (`FleetingMask`):

- **It covers me now:** the pass that draws them also writes, beside their colour, how much of each pixel is theirs, 0 to 1, into an R8 image at the Render Scale. The first pass of a Frame clears it (`Begin`), and each names the Views it shows in (`Show`).
- **It has just left me:** the history keeps how much of itself is fleeting, in the free channel beside the motion and the distance, blended as the colour is. Where the history holds more of it than the pixel shows now, it has gone on.

The resolve then does three things in such a pixel:

- **While it shows,** the pixel counts as moving, with the tighter clip, and takes at least half of the current Frame times its share, as on an Anime hull's line.
- **Once it has left,** the pixel starts again, wholly where half of its history was fleeting and in part below that. Clipping alone doesn't clear it: before a ground with contrast, a spark's trail lasted some 16 Frames.
- **While upscaling,** where the Frame's nearest sample lies far from the output pixel, the pixel takes the Frame filtered between its four nearest samples. Other pixels wait for the phase that hits them, but nothing fleeting waits: at 50% every second row of a spark was missing.

**What it costs a Frame without them:** nothing. The resolve is compiled twice (`FLEETING`), and a View takes the second only while something fleeting shows in it and for `FleetingMask.Frames`, 16, after. The first is the same code as before there was a mask, to the last instruction. Without a pass that writes the mask there is no image. The second's pipelines are made at the start with the others, so that the first spark waits for no compile. Those 16 Frames hold when the pass that wrote the mask leaves the plan, too: a fire that is put out leaves no trail.

A plug-in upscaler gets the mask within its reactive mask, up to the 0.9 AMD asks for. What it does with it is its own.

**When to write it:** for what is drawn after the pre-pass, moves by itself and is thin or short-lived. Not for what the pre-pass can give a motion, which TAA follows better, and not for what stands still.

## Resets

A View's history restarts, and its next Frame is that Frame alone, when:

- the View has no last Frame: added, removed or reordered, a Frame that never acquired its image, its camera in another Reference Frame (and so a Zone change);
- the game calls `View.Cut()`;
- the camera turned more than 60 degrees in one Frame, or jumped: its step differs from the last Frame's by more than 64 m, so travelling fast never cuts;
- its area changed, TAA was off in the last Frame, or the Scene Target was resized.

The same cuts zero that Frame's motion. A cut View restarts its jitter at phase 0, which is how a golden converges from a fixed phase, and how `--settle` gives the same still in every launch ([sample-measuring.md](sample-measuring.md#the-same-still-twice)).

## Known limits

- **Softer in motion:** each Frame resamples the history with Catmull-Rom, so a moving image is softer than a still one: turning 0.4 px a Frame kept 0.86 of the reference's detail in N2a. N2c's sample cap in motion and RCAS bring it to 0.92 ([nature-render-scale.md](../research/nature-render-scale.md#5-measured)); a history above the output's size is the remaining remedy.
- **Inset Views:** Views share the history images, each in its own area. Where an inset overlaps a View drawn before it, the earlier View's history holds the inset's pixels there. Its result is overwritten by the inset's, but its pixels next to the inset can reproject from inside it for a Frame. When an inset that showed something farther than the View under it goes, only the clipping clears it.
- **Memory:** the history is four RGBA16F images the size of the Scene Target, 66 MB at 1080p, freed when TAA turns off (the GPU idles once).
- **Disocclusion by depth** allows for the camera's own step: a surface the camera backs away from keeps its history, one moving away by itself faster than 10% of its distance a Frame loses it.
- **A still thing that is gone at once** (removed, teleported, or a character's first step) counts as missed by the jitter, so its history stays and only the clipping clears it: at once on a plain sky, but before a textured hillside the model's ghost was three times that of depth alone after one Frame and still 1.7 times after 16. Removing the sample's whole forest in one Frame left dark edges along the hills behind it for about a quarter of a second.
- **Moving silhouettes still restart:** a crown that sways, or passes the background by parallax, faster than the limit blinks as a still one did before #320.
- **Hi-Z:** the pyramid is built from jittered depth and tested with the unjittered projection, so a sphere's box can be up to half a pixel off. Bounding spheres are conservative, so at most a sliver of an object can be missed for a Frame.
- **Fades and cut-out dither** are not reactive. Their thresholds step with the jitter phase (N2b, [foliage.md](foliage.md#msaa)), so a still pixel averages to its coverage over eight Frames; in fast motion the clipping can still hold a phase's pattern for a Frame or two. GTAO's noise steps with the phase too ([sky-ambient.md](sky-ambient.md#occlusion)).
- **Sky objects** (the sun's disc, the moon and the stars) are drawn unjittered, so their edges are as sharp, and as aliased, as without TAA.

## Tests

A bar one texel wide that shows for single Frames at 50% must show in every row and be gone within ten Frames (`Something_fleeting_…`); without anything fleeting the View must take the first resolve. `TemporalAaTests` renders the backlit tree of `FoliageTests` with each of the eight phases alone, each right after a cut, and averages them with Karis's weights into a supersampled reference. From a cut, eight Frames must converge on it: under a third of one Frame's mean error and under 0.01 in the blended space. A cut then gives exactly its phase alone. A camera yawing 0.4 px a Frame for eight Frames, reprojected by the tree's motion and the sky's turn, must stay under 1.5 times one Frame's error against the reference at its last pose: 1.1 times on the RTX 5090, where a reprojection the wrong way measured 2.3 times. At 50%, once converged, the still tree's pixels must hold still from Frame to Frame, and with the camera turning the resolve by blocks must match the one by pixels (`TemporalAa.PerPixel`). Before a checkered wall, a box that moves 4 px a Frame must leave no ghost where it was, and an inset View that goes must leave the View under it exactly its phase alone. The converged tree has goldens in both presets, `taa-foliage` and `taa-foliage-anime`, which the gpu-tests workflow captures. A Frame under TAA allocates nothing, and each row ends with no validation error and no validation warning: a shader's texture format that differs from its view's, as the material target's once did, is only a warning. Every other renderer golden keeps TAA off.
