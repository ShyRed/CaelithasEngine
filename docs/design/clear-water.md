# Clear water

Status: built; `RenderingSettings.ClearWater` is off unless a game sets it, and the sample has it on, `Blended` at Low and `Bent` above · Package: `CaelithasEngine.Rendering` (`ClearWater`, `ClearWaterRules`, `SceneBehind`, `TerrainDraw.Water.cs`, `ViewPass.RecordClearWater`; `water.slang` with `CLEAR`, `behind.slang`), `CaelithasEngine.Universe` (`LiquidKind.BackscatterShare`)

One sees a liquid's bed and what stands in it, fading with depth by that liquid's own values. Why it is drawn late: [ADR 0034](../adr/0034-see-through-surfaces-draw-late-in-their-view.md). The rest of the water: [water.md](water.md).

## The order

A View with liquid one can see into draws everything solid, its bed included, through the pre-pass, GTAO, contact shadows and shading. Then, still in the `views` pass: the copy of colour and depth (`Bent` only), the liquid's own pre-pass (depth, normal, material, motion) and its shading where it won.

- **Whatever follows the pass finds the liquid's surface,** as with opaque liquid: sky, mist, effects, glare, TAA.
- **Hi-Z, GTAO and contact shadows see the bed.** So this liquid reads neither of the last two; a leg's small contact shadow on the surface is lost.
- **All liquid of such a View draws late,** deep liquid too: the Skirts of an opaque neighbour would stand in the clear one as walls.
- **By what is near, not by what is in the picture:** a View sees into its liquid if some with a bed one sees lies within the reach, or, `Bent`, any at all within 200 m, whichever way the eye looks. So turning changes nothing, and `Bent` shows a swimmer or a hull over deep water too. `Blended` would show nothing of them there, as it goes by the bed's depth, and so doesn't pay for it.
- **Any other View draws as ever,** to the bit: from orbit, high over deep sea, without liquid, in Anime, under MSAA (where depth and G-buffer would have to resolve twice).
- **`CLEAR` is a define,** not a constant, so the opaque liquid's shader is compiled from the text it always had.

## How an image fades

Per channel, with absorption a, back-scatter b' and all scattering b = b' / `BackscatterShare`:

| What | Fades by | Why |
| --- | --- | --- |
| The bed's brightness | a + b', down and up | Light scattered forwards still arrives |
| The bed's image | a + b', down; a + b, up | Light scattered aside on its way to the eye carries no image |

Scattering is some 50 to 200 times back-scattering, so an image goes long before the brightness does. What the image loses is replaced by the light of the water and the bed around it, as reckoned for opaque liquid: by the bed's depth, not by that of what floats in the liquid, or a blue cloak half a metre down would turn as brown as a muddy floor there. So a bed that looks as reckoned looks the same either way, and a deep one need not be drawn:

- **How deep:** to where 2% of the image is left (`ClearWaterRules.SightDepth`), by the liquid alone: 3.8 m in `LiquidKind.Water`. A drowned Node whose shallowest place is deeper keeps its bed undrawn. A bed drawn for this alone casts no shadow.
- **How flat and how far:** the image goes over into the reckoned floor as the eye looks flatter, where the reflection wins, and towards the reach.

| | `Blended` | `Bent` |
| --- | --- | --- |
| Reads | Nothing: dual-source blending, a share for each channel | A copy of colour and depth |
| Depth of what is seen | The bed's under the surface point, from the mesh | Its own |
| Reach; sine of the eye's angle from none to all | 150 m; 0.12 to 0.30 | 1,500 m; 0.04 to 0.10 |
| For | A GPU with little bandwidth | The rest |

**The bend** follows the ray that the rippled surface refracts through the copied depth, in 8 steps, to the first thing it meets. The steps are short near the surface and grow with the square: with even ones a hand just under it floated apart from its arm. It goes half as far again as the bed lies under the surface point, but no deeper than an image comes from: over 40 m of water each step would pass a swimmer by metres. Where that lies above the level or before the water, the pixel itself is taken, which is always behind it. Where the ray would leave the picture, mostly at its lower edge, it bends by less, down to not at all at the edge, over three times the way it would go: the bed is stretched there by half at most. Depth is read evenly between pixels, which is exact on a plane: by whole pixels the shore broke into dots.

**Nothing behind** (`Bent`, depth 0: no bed drawn there) means the reckoned floor. `Blended` can't tell, and a straight look through shallow liquid may go on past a ledge, so there every bed within 200 m is drawn, however deep. A river drawn by its line lies on dry ground, without a bed of its own: nothing shows through it, and it keeps the reckoned floor in both.

## What a game sets

`RenderingSettings.ClearWater`, and on its `LiquidKind` the absorption, the back-scatter and the share. An acid that swallows red and blue within decimetres and hardly scatters is the second liquid in `ClearWaterTests`.

## Known limits

- `Blended` takes the bed's depth for everything in the water, so a leg just under the surface is as dark as the bed, and over deep water a swimmer ends at the surface.
- One reckoned floor colour for a body: a white bed turns to that colour with depth.
- What a bank hides can't be seen by a bent ray, and the view from under water isn't drawn.
- Each Node has one kind of liquid. Clear and muddy water side by side come next.
- **Caustics** are the next step for the look: the copied depth already says where the bed is.

## Tests

`ClearWaterTests`: what is left of the contrast of plates on a bed of four depths, for each channel, in water and acid, against the formula on the CPU; a plate just under the surface over a deep bed, from above, at a slant and nearly flat; an eye that turns away from the shallows; a beach of the reckoned colour looks as with opaque liquid, also where it breaks off; a steady Frame allocates nothing; no changed bit and no copy where there is nothing to see into; a View over another one sees only its own.
