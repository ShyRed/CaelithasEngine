# Foliage

How trees, bushes and grass move in the wind and take the light, and how the Views anti-alias their cut-outs. Built in M3 slice 17 ([plan](../plans/m3-slices-rendering.md#17-foliage-rendering)). Research: [foliage-shading-and-wind.md](../research/foliage-shading-and-wind.md), [foliage-msaa-and-cards.md](../research/foliage-msaa-and-cards.md) and [flora-wind.md](../research/flora-wind.md). The mechanics are in `wind.slang` and its CPU mirror `FoliageWind`, `shading.slang`'s `foliageTransmission` and `ViewPass.Msaa`. Grass blades have their own doc: [grass-blades.md](grass-blades.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Wind input | A GPU wind map derived from `IAtmosphere.Wind(position, altitude, time)` (Visual Output). `Renderer.Wind`, a direction in a Reference Frame, a speed and gusts, stays only as an override for tests and fixed scenes; still air by default until the weather core lands (M4) | One wind for grass, trees, clouds and particles ([climate-and-weather.md](climate-and-weather.md), [research](../research/procedural-weather.md)) |
| Wind data | The Wind Word per vertex, the mesh's stiffness and top per mesh, a position and slot hash per instance | No vertex data beyond slice 7's 4 bytes ([flora-wind.md](../research/flora-wind.md)) |
| Motion | Trunk bend from height squared, keeping each point's distance from the root; limb sway and bob by lever squared and size; leaf flutter along the normal | Crysis's three layers (GPU Gems 3, chapter 16) |
| Time | Every wave a whole number of cycles per 64 s; the clock wraps there in double on the CPU | Seamless wrap, and float keeps its precision forever |
| Culling | A Foliage mesh's sphere grows by the most this Frame's wind moves a vertex (`windMargin`) | The frustum and Hi-Z never drop a leaf that shows |
| Hi-Z | Foliage-kind instances draw in the foliage phase and never feed the pyramid | Animated depth would occlude falsely ([gpu-culling.md](gpu-culling.md)) |
| Shadows | Cascade 0 sways as the Views do; the cached cascades (from 1 on, and on Low cascade 0 too) keep the rest pose, and a swaying receiver looks them up where it rests | The cached cascades must not redraw for the wind, nor flicker over the leaves (N9a) |
| Impostor hand-over | The wind calms an instance to still between twice its Impostor's switch height and the top of the fade band into it | The still Impostor fades in over a still mesh |
| Leaves | `Material.Foliage`: wrapped transmission on the far side's normal, times a forward GGX lobe | Unreal's Two Sided Foliage; a material flag, under every Shading Preset |
| Anti-aliasing | `RenderingSettings.Msaa`: off, 2× or 4×, resolved at the end of the Views pass | Cut-outs get alpha-to-coverage; every later pass reads one sample |
| Sky behind MSAA | The Scene Target's alpha is a surface's share of the pixel; the Atmosphere blends its haze and sky by it | A leaf's edge keeps its share against the sky |
| Cut-outs | Alpha-to-coverage by hand under MSAA: the shader writes the sample mask; the dither without it; fades always dither | The hardware's would store coverage as alpha, which the sky reads |

## Wind

Once the weather core exists, a GPU wind map derived from `IAtmosphere.Wind` sets the air; today `Wind(Frame, Direction, Speed, Gusts)`, which then stays as the override for tests and fixed scenes, sets it for every View. Its strength is the speed over 10 m/s, capped at 3. Each View's constants carry it in the camera frame's axes. `placementOf` turns it into the mesh's axes through the group's turn and the instance's rotation and keeps its part across the mesh's up axis, once an instance where the cull can ([gpu-culling.md](gpu-culling.md#placements)). The vertex shader (`windMoved`) then moves each vertex in the mesh's own units before the instance's scale.

- **Trunk:** the lean at the top is 3% of the height per unit of strength squared, drag growing with speed squared, at most half the height, between 0.75 and 1 times the mean as the trunk sways. A vertex bends by its height over the mesh's top, squared, and then goes back to its old distance from the root, so the tree does not stretch.
- **Limbs:** sway downwind and back by 4% of the height times the Wind Word's size and lever squared per unit of strength; a big limb's wave is slower than a small one's; a vertical bob of 0.3 of that.
- **Leaves:** 3 cm of flutter along the normal at the card's tip per unit of strength, on a phase from the leaf's position.
- **Gusts:** two slow waves scale everything by 1 ± gusts.
- **Waves:** each wave's angle wraps to one turn before `sin`, as the leaves' 224 cycles a period would hand it 1,400 radians.
- **Stiffness:** `Mesh.WindStiffness` (a Recipe's, through `Renderer.CreateMesh(TreeBundle, ...)`) divides the response: 1 by default, 1.5 for the sample's bushes, and 0 means still.
- **Phase:** each instance's is a hash of its position's bits, which a Scatter instance keeps wherever the camera is, plus its pool slot's, which tells MeshInstances apart.

**Motion:** the pre-pass sways each vertex again at the last Frame's clock and wind, and with the last camera's distance in the calm, so TAA sees the leaves where they were ([depth-prepass.md](depth-prepass.md#motion)). A held clock (`ViewPass.WindSeconds`) has none.

`FoliageWind` mirrors the shader's maths, and two CsCheck properties on it are the slice's bars. No vertex moves further than `windMargin`, the amount the cull grows the mesh's sphere by. A vertex moves no faster than its fastest wave allows, across the clock's wrap too.

Normals do not turn with the bend. At these angles the lighting change is below what the cards' own noise shows.

**Shadows:** cascade 0 draws its casters swayed, from the same constants, except on Low, where it is cached and still like the rest. The cascades from 1 on are cached and redraw only what changes ([shadow-cache.md](shadow-cache.md#refresh)), so their casters keep the rest pose; a tree casts its still Caster Level there. A Foliage vertex hands its fragments its move in the wind, and in those cascades a receiver looks its shadow up where it rests. Caster and receiver then agree, and a leaf's shadow sways with it instead of flickering over it. A leaf's lighting in them is its rest pose's, shifted with it.

## Hand-over to the Impostor

An Impostor does not move. A mesh with one is calmed by its height on the camera's screen, measured as the cull measures it, from its sphere's centre: full wind at twice its Impostor's switch height, none at the top of the fade band into the Impostor (1.1 times the switch). In the shadow cascades the first View's camera decides. So the mesh is already still when the Impostor starts to fade in. The Impostor's material takes `Foliage` when any of its mesh's materials has it. Its atlas cannot tell leaf from bark, so its bark shines through too. Seen backlit, that is the colour gap at the switch.

## Leaves

`Material.Foliage` sets bit 3 of the record's flags. A lit surface then carries a transmission colour in `SurfaceData.transmission`: its diffuse colour, dimmed where reflection and transmission together would pass more than the light. `IShadingModel.transmitted` returns what the light behind passes through. `lightSurface` adds it beside `shade` and `ambient`, so slice 21's sky light changes the same one place.

- **Photoreal:** `foliageTransmission`, Unreal's wrap `(0.5 − n·l) / 2.25` on the flipped normal, times Unreal's GGX lobe (alpha squared 0.36) around the light's direction through the leaf. The lobe is scaled to 1 at its peak and floored at 0.25, so the term is bounded at 1.5 / 2.25 = 2/3 of the light, with the light straight behind the leaf.
- **Anime:** one flat tone, 0.35 of the transmission colour, where Photoreal's term passes a fifth of its peak (0.133).
- Back faces already flip their normal ([materials.md](materials.md#vertices-and-pipelines)). Shadows dim the transmitted light as they dim the reflected.
- Not done: specular occlusion. The foliage vertex has no ambient occlusion byte, as the Wind Word took the colour slot.

## MSAA

With more than one sample per pixel, the Views pass draws into its own multisampled colour and depth. It owns these outside the render graph, so changing the setting never rebuilds the graph. The pass resolves them into the graph's Scene Target and depth target. The sky, sky objects, Glare, bloom, local exposure and the exposure histogram all read one sample, as before.

- **Hi-Z:** the pyramid's first level reduces the multisampled depth itself, every sample of each 2 × 2 pixels, so it stays conservative whatever the resolve keeps.
- **Depth** resolves at each View's last pre-pass scope, with the stencil and the thin G-buffer, for its GTAO, its lines and the passes after. It keeps the nearest sample (`MAX` under reversed-Z) where the device offers that with independent stencil resolve, otherwise sample 0. A pixel a surface covers only in part then keeps that surface's depth, which the Atmosphere hazes it by.
- **Colour** resolves, with the hardware average, at each View's last scope and again after its Anime lines.
- **Sky:** the Scene Target's alpha is the share of a pixel a surface covers. Under an Atmosphere the scene clears to transparent black, every surface writes alpha 1, and the resolve averages it. The Atmosphere then draws twice per View: its haze, `src · dst.alpha + dst · T`, then its sky, `src · (1 − dst.alpha) + dst`. The sun, moon and stars add by `1 − dst.alpha` too. Without MSAA alpha is 1 or 0 and the result is the one-draw composite's, bit for bit. A pixel half leaf, half sky is half each, hazed for the leaf's depth; with the sample-0 resolve its leaf share may go unhazed.
- **Pipelines:** changing the setting waits for the device once, then rebuilds every pipeline that draws into the Views' targets: meshes, hulls, sky fill, Impostors, lines and terrain. Shadow casters stay single-sampled.
- **Cut-outs:** under MSAA, a cut-out writes its own sample mask: its sharpened coverage times the samples, dithered to whole samples, a run turned by a hash of its depth so two cards over a pixel tend to cover different samples. It writes alpha 1. Hardware alpha-to-coverage would write the coverage as alpha, which the sky reads. Without MSAA it dithers. A Detail Level fade dithers in both cases.
- **Dither under TAA** (N2b): a cut-out's threshold (interleaved gradient noise) and a fade's dither (R2) each add an offset per jitter phase, so over TAA's eight phases a still pixel takes eight stratified thresholds and the history averages it to its coverage within 1/8: soft coverage instead of a fixed pattern. The cut-out's offsets are the eighths in bit-reversed order; the fade's are sixteenths 3k mod 8, the order an exponential history ripples least on. Both levels of a fade share each Frame's value, so a pixel still shows exactly one. Without TAA, and in shadow cascades, the offset is 0 and each pixel keeps one threshold, as before ([nature-temporal-dither.md](../research/nature-temporal-dither.md)).
- **Samples:** a device gets the setting's count, or the other one it offers (4× for 2× on lavapipe, which has no 2×), or none. The attachment limits, the sampled-depth limit and both formats' image properties decide.
- **Deviations from the research:** the colour resolve is the hardware average, not a luminance-weighted compute pass. Every Scene Target writer already caps light at 32,768, and MJP found custom resolves slower.

## Measured

On the RTX 5090: see [m3-results-foliage.md](../plans/m3-results-foliage.md#17-foliage-rendering).

## Not yet

- Wind from the Atmosphere (the GPU wind map from `IAtmosphere.Wind`, built with M4's weather core), and gust fronts that travel across a forest. Gusts are per instance in time, not in space.
- Normals that turn with the bend; a second vertex stream for rigid limb rotation ([flora-wind.md](../research/flora-wind.md)).
- Specular occlusion for leaves; a separate transmission colour per material. The Twig Generator's baked Leaf Cluster atlas already carries thickness and transmittance through every layer ([flora-surfaces.md](flora-surfaces.md#twigs-and-the-leaf-cluster-atlas)), which a material cannot pass yet; its overlap shading rides in the occlusion channel and its normals are unified, so cards light as one dome.
- An Impostor that sways or tells leaf from bark.
- A luminance-weighted colour resolve; MSAA for Impostor cards' cut-outs, which still dither. TAA is built ([temporal-aa.md](temporal-aa.md)), and turns MSAA off.
