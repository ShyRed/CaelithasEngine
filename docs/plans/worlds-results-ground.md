# Worlds: ground results

What the slices that shape and change the ground built and measured. The plan: [worlds.md](worlds.md); the runtime path before them: [worlds-results-runtime.md](worlds-results-runtime.md).

## W2e. Fine ground replaces coarse, drawn

**Built, first part, headless:** exact ground is now coarse ground and what the stages changed (`BodyRegions.Version` 2, new golden hash), and a body's drawn ground goes in steps from one set of solves to the next ([exact-ground.md](../design/exact-ground.md#what-is-drawn-meanwhile)).

**One ground at every step.** Four regions, three of them around a cube corner, one after another, with solves that differ on purpose. At each step the Nodes of the regions around that corner, from whole faces down to 14 levels under a region, have the same bits wherever two of them meet. Nodes a step calls final are the exact ground to the bit, and no later step touches them. Asked for all at once, the ground ends the same.

**Built, second part:** the terrain follows the steps ([terrain-change.md](../design/terrain-change.md)), and the sample's `--body` runs ask for the ground around the player. All of it changes from one Frame to the next, once every Node in use has been built again.

**To look at it before there is erosion,** `--body 47:trial` puts a stand-in on the regions. It changes land by about as much as the spike W0b measured: 14 to 21 m in the middle, up to 318 to 501 m for 95% of the places, with a tail cut off at 2.5 km. It is no erosion and looks like none.

**On the GPU,** in a scene of hills and a shallow sea of 256 × 144 pixels: while some Nodes are built again, the picture is on average 0.001 of 255 steps from the one before; afterwards 0.000 from that of a terrain made from the new ground. The two grounds are 16 apart.

**A terrain that never changes pays nothing,** but only since its shaders leave the code out ([measured](../design/terrain-change.md)): with it they took an integrated GPU 1.2 ms more.

**How far the ground moves in the picture,** worked out over places all around the eye at 1920 × 1080, High, with the stand-in:

| | The change comes | Places move by at most | 95% under |
| --- | --- | --- | --- |
| Asked for at `orbit`, before the way down | 400 km up | 0.3 px | 0.2 px |
| Asked for only when a descent of 20 s begins | 102 km up | 3.8 px | 1.4 px |
| Somebody stands at `belt`, before steep mountains | On foot, after 3.9 s | 126 px | 75 px |
| The same `inland` | On foot | 0.2 px | 0.2 px |

So a descent that is asked for in time keeps the 2 pixels for the ground itself. Ground that comes late needs the fade.

**The coast moves more, and it is what one sees from space.** With a first stand-in that let low land sink under the sea, a tenth of the coast seen from `orbit` moved by more than 35 pixels. Water wears land down to the sea and no farther, so the stand-in now keeps every cell of land as land. Then half of the coast stays where it is and 90% within 4 pixels, but single bays and ponds change by up to 59, as noise dips under the sea in low land. W5c has to hold the coast at least as well; asking from farther out (W2f) makes the rest smaller.

**Built, third part, the fade:** once every Node in use holds both grounds, all go from the old to the new over 2 s, heights, normals and colours by one weight, and whoever stands there rides along ([terrain-change.md](../design/terrain-change.md)). The worst case above, 126 px, then takes 2 s instead of one Frame. The snow line doesn't climb the slope: grass turns to snow where it stands.

**The same scene on the GPU:** half way, the picture is on average 0.37 of 255 steps from that of a hill half as high, 12.1 and 11.6 from those before and after. The motion the pre-pass writes is within 1.3% of a value worked out by hand, and 0 once the fade is over.

**It nearly missed 30 fps.** The first version redrew every cached shadow cascade in every Frame: 42 ms at p95 on an integrated GPU at Low. Now they take turns, one a Frame, and a real fade takes 30.8 ms at p95 ([measured](../design/terrain-change.md#what-it-costs)).

**What the clips showed:** on flat land the fade was worse than no fade. The ground rose by 4 m with the eye on it, its textures slid past underneath, and TAA smeared them. They stay on the ground now ([terrain-change.md](../design/terrain-change.md#what-the-weight-moves)).

**What a new test found:** the finest level under the camera went by the ground before the step, so rising ground would have gone coarse under the player for the whole fade.
