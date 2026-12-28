# Render Scale and the upscaler seam

Status: built in N2c of the [nature foundation](../plans/nature-foundation.md) · Package: `CaelithasEngine.Rendering` (`RenderingSettings.RenderScale`, `Renderer.PostTarget`, `TargetSize.Scaled`, `TemporalAa`, `Upscaling`, `IUpscaler`; `taa.slang`)

The **Render Scale** is the share of the output's width and height the Views draw at while TAA is on. TAA's resolve then upscales them to the output (TAAU). On a 3060-class GPU, which costs about 5.3 times the RTX 5090 per pass ([nature-calibration.md](../research/nature-calibration.md)), it is the main lever for the budget: the walk's target is High at 67% to 1080p. The **upscaler seam** takes exactly the inputs of AMD's FSR 3.1, so FSR can replace TAA's resolve as a plug-in (N2d). Research and measurements: [nature-render-scale.md](../research/nature-render-scale.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Setting | `RenderingSettings.RenderScale`, 1 by default, clamped to 0.5 to 1, in effect only while TAA is on | TAA is the upscaler; without it the Views draw at 100% |
| Sizes | Each axis `round(output · scale)`, at least 1 px | 67% of 1920 × 1080 is 1286 × 724 |
| Scaled targets | The Scene Target, depth, normals, materials and motion are `TargetSize.Scaled`; GTAO's half-size images and the Hi-Z pyramid follow the depth target | Every per-pixel pass before the resolve costs about the area ratio |
| Post Target | A new output-size target: TAA resolves into it, or `scene copy` copies the Scene Target into it while TAA is off. Exposure, Glare, bloom, local exposure and the final pass read it | The Scene Target stays what the Scene passes draw into, whatever its size |
| Jitter phases | At least FSR's `ceil(8 r²)` for the ratio of widths, in whole periods of 8: 8, 24 and 32 at 100, 67 and 50% | About eight samples per output pixel a cycle; each cut-out and fade offset comes equally often (DLSS also takes 24 near 67%) |
| Reconstruction | At 100%, the pixel's own texel at a weight of 1, as N2a. Upscaling, the 3 × 3 render samples around the nearest one, weighted 1 inside the pixel's box and down to 0 at 0.75 px, the Frame counting as their weight sum | FSR 2's and Filament's weight-driven blend; converges to the box filter 100% converges to |
| Mip bias | Texture gradients times `render / output`, a bias of `log2(render / output)`, plus the upscaler's offset | The output's mips at any scale; FSR's −1 extra is FSR's to ask for |
| Motion | A pixel moving a pixel a Frame or more averages at most 8 samples, 16 when still | Fewer resamplings of a moving history, after TSR's velocity clamp |
| Sharpening | `taa sharpen`: RCAS from the history just written into the Post Target, 0.25 at 100%, rising to 0.5 at 67% and below; `RenderingSettings.Sharpness` sets it, 0 to 1, for TAA and a plug-in alike (N4a), and the sample's Quality table does | Wins back the motion softness N2a measured and the upscale's; never feeds the history |
| Seam | `IUpscaler`, public since N2d: `Renderer.AddUpscaler` adds a plug-in by name, `RenderingSettings.Upscaler` picks it | TAA's resolve, AMD's FSR 3.1 ([fsr-upscaler.md](fsr-upscaler.md)) and a test fake fill it |

## Passes

Between the Scene passes and `exposure`:

- **`post clear`** (`PostPhases.TemporalAaClear`): clears the Post Target to the scene's clear colour unless the Views' areas tile the output, so a View that leaves part of it uncovered, such as an inset alone, never shows an undefined pixel there. It records nothing when they tile.
- **`taa`** (`PostPhases.TemporalAa`): `Upscaling.Record` turns each View's `TemporalView` into an `UpscalerView` and calls the upscaler. TAA's resolve reads the Scene Target, depth, motion and material targets at the Render Scale, and writes the Post Target and its history at the output's size.
- **`taa sharpen`** (`PostPhases.TemporalAaSharpen`): RCAS over each View's area of the history the resolve wrote, into the Post Target, keeping its alpha. Its own pass, so N4a times it apart.
- **`scene copy`**, in `taa`'s place while TAA is off: a plain copy, so every non-TAA golden is unchanged. It replaces N2a's `taa source` copy, which the resolve no longer needs: it reads the Scene Target and writes another image.

`Renderer.SceneTarget` is what a Scene pass draws into, at the Render Scale; `Renderer.PostTarget` is what a post pass reads or writes. The Glare's depth taps run in the depth target's pixels and its quad in the Post Target's.

## The seam

`IUpscaler` (`Views/Upscaling.cs`) gets per View (`UpscalerView`) what FSR 3.1's `ffxDispatchDescUpscale` takes:

- its area of the inputs and of the output;
- its jitter in render pixels, +y down, never (0, 0);
- the motion scale to render pixels, the render size, for motion from this Frame to the last;
- the pre-exposure (`Exposure.Scale`) and the frame time in ms;
- the near plane, with an infinite far plane, and the vertical field of view;
- reset and sharpness.

It also gets the colour, depth, motion, reactive and output targets (`UpscalerTargets`, their formats fixed). Depth is reversed-Z with an infinite far plane (FSR's `DEPTH_INVERTED | DEPTH_INFINITE`), and colour is linear HDR, pre-exposed. The upscaler states its extra mip bias (`MipBiasOffset`: 0 for TAA, −1 for FSR). TAA's resolve also reads what FSR does not get: each View's turn and projections, for the sky's motion, and the material byte for the Anime outline's reactivity.

While a plug-in upscales (N2d, [fsr-upscaler.md](fsr-upscaler.md)):

- **`upscaler inputs`** (`PostPhases.UpscalerInputs`, before `post clear`) writes the sky's motion where nothing drew, as TAA's resolve turns it, and the reactive mask: 0.5 on an Anime hull's line, as TAA raises its weight there, and the Fleeting Mask's share, up to 0.9 ([temporal-aa.md](temporal-aa.md#fleeting-things)).
- **The first View** goes to the plug-in when it starts at the corner of the inputs and the output; every other View, such as an inset, goes to TAA's resolve after it, which is bound only while some View needs it (`Upscaling.Takes`, `NeedsFallback`).
- **Sharpening:** the plug-in sharpens its own View as strongly as `taa sharpen` would; `taa sharpen` sharpens only the Views TAA's resolve took this Frame.
- **Swapping** (`Upscaling.Swap`): a change of `RenderingSettings.Upscaler` idles the GPU (a few times: the swap, the new plan, the bind), releases the plug-in or TAA's resolve it replaces and binds the new one at the next plan. A plug-in's history restarts whenever it did not upscale the Frame before. Frames before and after allocate nothing.
- **Fallback:** a plug-in whose creation or `Bind` throws `InvalidOperationException` logs one warning, and TAA's resolve upscales for the rest of the run (`UpscalerPlugins`). A name nobody has added yet logs one warning too, and TAA upscales until a plug-in is added under it.
- **Mip bias:** the upscaler's offset applies while TAA is on, to every View: an inset TAA resolves beside FSR samples FSR's −1 too.

## Known limits

- **67% is a little softer than 100% when still:** at a non-integer ratio each output pixel sees an unstratified subset of the phases, so its converged estimate keeps a fixed difference from 100%'s. On the test tree the still error doubles (0.0125 against 0.0064) at 93% of its detail before sharpening, 100% after.
- **A Render Scale change** resizes the scaled targets and restarts TAA's history; the GPU idles once.
- **GTAO's half-size texels** are still up to a pixel off at an odd View offset, as N1b left them: a full-screen View has none at any scale.
- **RCAS at an inset's edge:** an earlier View's sharpening reads the history inside a later, overlapping View, a one-pixel ring. A View FSR upscales has none: FSR sharpens before the inset is drawn over it.
- **A resize Frame** prepares the Views and the Glare at the size before the resize, a Frame stale, as before N2c.

## Tests

- `RenderScaleTests` checks the sizes, phase counts, mip bias, jitter range and an `UpscalerView` against FSR's contract.
- `RenderGraphTests` checks that a `Scaled` target follows the render size.
- `TemporalAaTests`, at 50%, checks that every target before the resolve is half the output and the Post Target is the output.
- A recording fake, added and picked by name, receives FSR-shaped dispatches.
- `UpscalerPluginsTests` (headless): a plug-in that cannot load, or a name nobody added, leaves TAA with one warning.
- The still tree upscaled from 50% converges on the 100% reference: 0.017 against one 50% Frame's 0.035 on the RTX 5090.
- At 67% the tree matches the `taa-foliage-67` golden and a Frame allocates nothing.
- An inset View leaves the rest of the Post Target the clear colour, not the last Frames' sky; with TAA off every target is the output's size again.
