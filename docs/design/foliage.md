# Foliage

How trees, bushes and grass move in the wind and take the light, and how the Views anti-alias their cut-outs. Built in M3 slice 17 ([plan](../plans/m3-slices-rendering.md#17-foliage-rendering)). Research: [foliage-shading-and-wind.md](../research/foliage-shading-and-wind.md), [foliage-msaa-and-cards.md](../research/foliage-msaa-and-cards.md) and [flora-wind.md](../research/flora-wind.md). The mechanics are in `wind.slang` and its CPU mirror `FoliageWind`, `shading.slang`'s `foliageTransmission` and `ViewPass.Msaa`.

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Wind input | `Renderer.Wind`: a direction in a Reference Frame, a speed and gusts; still air by default | One Zone's air; the Atmosphere drives it later |
| Wind data | The Wind Word per vertex, the mesh's stiffness and top per mesh, a position and slot hash per instance | No vertex data beyond slice 7's 4 bytes ([flora-wind.md](../research/flora-wind.md)) |
| Motion | Trunk bend from height squared, keeping each point's distance from the root; limb sway and bob by lever squared and size; leaf flutter along the normal | Crysis's three layers (GPU Gems 3, chapter 16) |
| Time | Every wave a whole number of cycles per 64 s; the clock wraps there in double on the CPU | Seamless wrap, and float keeps its precision forever |
| Culling | A Foliage mesh's sphere grows by the most this Frame's wind moves a vertex (`windMargin`) | The frustum and Hi-Z never drop a leaf that shows |
| Hi-Z | Foliage-kind instances draw in the foliage phase and never feed the pyramid | Animated depth would occlude falsely ([gpu-culling.md](gpu-culling.md)) |
| Shadows | Cascades 0 and 1 sway as the Views do; cascades 2 and 3 keep the rest pose | Far cascades are cached; the wind must not redraw them |
| Impostor hand-over | The wind calms an instance to still between twice its Impostor's switch height and the switch | The still Impostor takes over from a still mesh |
| Leaves | `Material.Foliage`: wrapped transmission on the far side's normal, times a forward GGX lobe | Unreal's Two Sided Foliage; a material flag, under every Shading Preset |
| Anti-aliasing | `RenderingSettings.Msaa`: off, 2× or 4×, resolved at the end of the Views pass | Cut-outs get alpha-to-coverage; every later pass reads one sample |
| Cut-outs | Alpha-to-coverage under MSAA; the dither without it; fades always dither | Coverage patterns are the vendor's and need not be complementary |

## Wind

`Wind(Frame, Direction, Speed, Gusts)` sets the air for every View. Its strength is the speed over 10 m/s, capped at 3. Each View's constants carry it in the camera frame's axes. The vertex shader turns it into the mesh's axes through the group's turn and the instance's rotation, keeps its part across the mesh's up axis, and moves the vertex in the mesh's own units before the instance's scale.

- **Trunk:** the lean at the top is 3% of the height per unit of strength squared, drag growing with speed squared, between 0.75 and 1 times the mean as the trunk sways. A vertex bends by its height over the mesh's top, squared, and then goes back to its old distance from the root, so the tree does not stretch.
- **Limbs:** sway downwind and back by 4% of the height times the Wind Word's size and lever squared per unit of strength; a big limb's wave is slower than a small one's; a vertical bob of 0.3 of that.
- **Leaves:** 3 cm of flutter along the normal at the card's tip per unit of strength, on a phase from the leaf's position.
- **Gusts:** two slow waves scale everything by 1 ± gusts.
- **Stiffness:** `Mesh.WindStiffness` (a Recipe's, through `Renderer.CreateMesh(TreeBundle, ...)`) divides the response: 1 by default, 1.5 for the sample's bushes, and 0 means still.
- **Phase:** each instance's is a hash of its position's bits, which a Scatter instance keeps wherever the camera is, plus its pool slot's, which tells MeshInstances apart.

`FoliageWind` mirrors the shader's maths, and two CsCheck properties on it are the slice's bars. No vertex moves further than `windMargin`, the amount the cull grows the mesh's sphere by. A vertex moves no faster than its fastest wave allows, across the clock's wrap too.

Normals do not turn with the bend. At these angles the lighting change is below what the cards' own noise shows.

## Hand-over to the Impostor

An Impostor does not move. A mesh with one is calmed by its height on the camera's screen: full wind at twice its Impostor's switch height, none at the switch. In the shadow cascades the first View's camera decides. So the mesh is already still when the Impostor fades in. The Impostor's material takes `Foliage` when any of its mesh's materials has it. Its atlas cannot tell leaf from bark, so its bark shines through too. Seen backlit, that is the colour gap at the switch.

## Leaves

`Material.Foliage` sets bit 3 of the record's flags. A lit surface then carries a transmission colour in `SurfaceData.transmission`: its diffuse colour, dimmed where reflection and transmission together would pass more than the light. `IShadingModel.transmitted` returns what the light behind passes through. `lightSurface` adds it beside `shade` and `ambient`, so slice 21's sky light changes the same one place.

- **Photoreal:** `foliageTransmission`, Unreal's wrap `(0.5 − n·l) / 2.25` on the flipped normal, times Unreal's GGX lobe (alpha squared 0.36) around the light's direction through the leaf. The lobe is scaled to 1 at its peak and floored at 0.25, so it is bounded at 0.44 of the light.
- **Anime:** one flat tone, 0.35 of the transmission colour, where Photoreal's term passes a fifth of its peak.
- Back faces already flip their normal ([materials.md](materials.md#vertices-and-pipelines)). Shadows dim the transmitted light as they dim the reflected.
- Not done: specular occlusion. The foliage vertex has no ambient occlusion byte, as the Wind Word took the colour slot.

## MSAA

With more than one sample per pixel, the Views pass draws into its own multisampled colour and depth. It owns these outside the render graph, so changing the setting never rebuilds the graph. The pass resolves them into the graph's Scene Target and depth target. The sky, sky objects, Glare, bloom, local exposure and the exposure histogram all read one sample, as before.

- **Depth** resolves at the end of every rendering scope, because the Hi-Z pyramid and the Anime lines read it between scopes. It keeps the farthest sample (`MIN` under reversed-Z) where the device offers that with independent stencil resolve, otherwise sample 0. `MIN` keeps the pyramid conservative, and it lets the Atmosphere see sky through a partly covered pixel.
- **Colour** resolves, with the hardware average, at each View's last scope and again after its Anime lines.
- **Pipelines:** changing the setting waits for the device once, then rebuilds every pipeline that draws into the Views' targets: meshes, hulls, sky fill, Impostors, lines and terrain. Shadow casters stay single-sampled.
- **Cut-outs:** under MSAA, a cut-out returns its sharpened coverage as alpha, and its pipeline turns alpha into sample coverage. Without MSAA it dithers as before. A Detail Level fade dithers in both cases.
- **Samples:** a device gets the most it offers, up to the setting's: the attachment limits and both formats' image properties decide.
- **Deviations from the research:** the colour resolve is the hardware average, not a luminance-weighted compute pass. Every Scene Target writer already caps light at 32,768, and MJP found custom resolves slower. Against the sky, a part-covered pixel resolves as sky, so silhouettes against it stay as sharp as without MSAA.

## Measured

On the RTX 5090: see [m3-results-foliage.md](../plans/m3-results-foliage.md#17-foliage-rendering).

## Not yet

- Wind from the Atmosphere, and gust fronts that travel across a forest. Gusts are per instance in time, not in space.
- Normals that turn with the bend; a second vertex stream for rigid limb rotation ([flora-wind.md](../research/flora-wind.md)).
- Specular occlusion for leaves; a separate transmission colour per material.
- An Impostor that sways or tells leaf from bark.
- A luminance-weighted colour resolve; MSAA for Impostor cards' cut-outs, which still dither; TAA.
