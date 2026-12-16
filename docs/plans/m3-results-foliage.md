# M3 results: foliage

What slice 17 of [m3-slices-rendering.md](m3-slices-rendering.md) built, measured and changed from its plan. Split out of [m3-results-materials.md](m3-results-materials.md), which keeps slices 14 to 16, to keep each under the size limit.

## 17. Foliage rendering

**Result:** Built ([foliage.md](../design/foliage.md); research in [foliage-shading-and-wind.md](../research/foliage-shading-and-wind.md) and [foliage-msaa-and-cards.md](../research/foliage-msaa-and-cards.md)).
- **Wind:** `Renderer.Wind` sets a direction, speed and gusts. `wind.slang` moves a Foliage vertex in the mesh's axes from its Wind Word. The trunk bends by height squared and keeps each point's distance from the root; limbs sway and bob by lever squared and size; leaves flutter along the normal. Stiffness comes from `Mesh.WindStiffness`, which `Renderer.CreateMesh(TreeBundle, ...)` sets. Each instance has its own phase from its position and pool slot. Every wave is a whole number of cycles per 64 s, so the clock wraps there without a jump.
- **Culling:** the cull grows a Foliage mesh's sphere by the most the Frame's wind moves a vertex (`windMargin`). Foliage-kind MeshInstances now draw in the foliage phase, so they never feed Hi-Z.
- **Shadows and Impostors:** shadow cascades 0 and 1 sway as the Views do; cascades 2 and 3 keep the rest pose. A mesh with an Impostor calms to still between twice its Impostor's switch height and the switch.
- **Leaves:** `Material.Foliage` adds Unreal-style wrapped transmission through a new `IShadingModel.transmitted`, summed in `lightSurface`. Anime gives it as a flat tone. An Impostor inherits the flag.
- **MSAA:** `RenderingSettings.Msaa` (off, 2× or 4×) multisamples the Views pass into its own targets and resolves them before the sky and post. Depth resolves at every scope's end (MIN where offered), colour at each View's last scope. Cut-outs use alpha-to-coverage.
- **Tests:** two CsCheck properties on the CPU mirror `FoliageWind`: no vertex moves past the cull margin, and motion is continuous in time and across the clock's wrap. A GPU test under validation shows the wind moving a backlit tree from its still pose, then takes the goldens `foliage-wind` (a held moment), `foliage-msaa` (4×) and `foliage-anime`, and checks that a swaying, multisampled Frame allocates nothing. The foliage bit and the 64-byte push constants are rows of the existing shader tests.

Measured on the RTX 5090 in Release with no other GPU work running. Each figure is the `views` pass's fastest Frame over 300 Frames, in three alternating rounds after a warm-up. Medians and p95 swung with the GPU's clocks, by up to 2× within a round. The scene is 1,600 broadleaf trees at 400 a hectare (Level 0 leaf cards with 256² maps, Impostors past the switch), seen from 1.7 m inside the forest, a 14 m/s wind with gusts 0.5, Photoreal.

| Views pass | 1920 × 1080 | 2560 × 1440 |
| --- | --- | --- |
| Still air, MSAA off | 0.65–0.67 ms | 0.95–1.10 ms |
| Wind, MSAA off | 0.67–0.68 ms | 0.93–1.10 ms |
| Wind, 2× | 1.00 ms | 1.40–1.43 ms |
| Wind, 4× | 1.10–1.11 ms | 1.51 ms |

The wind costs at most 0.02 ms in the Views pass and about 0.01 ms in the `shadows` pass (0.17–0.20 ms median either way), as its maths runs per vertex. 4× MSAA costs 0.44 ms at 1080p and 0.55 ms at 1440p on this forest, 18% of the milestone's 2.5 ms; 2× costs three quarters of that. Part of it is the depth resolve after each of the three rendering scopes per View, which the Hi-Z build needs.

The per-pixel cost of foliage was measured on twenty full-screen layers of a masked, double-sided Foliage card of 512 triangles. The nearest layer hides the rest by early depth, so this is one shaded foliage pixel: 0.07–0.12 ns at both sizes, swaying or not. 4× MSAA added about 0.1 ms at 1440p. Slice 14 measured an opaque layer at 0.04–0.08 ns.

Deviations:
- The colour resolve is the hardware average, not the research's luminance-weighted compute pass, and the Hi-Z reads the resolved depth, not the multisampled one. Against the sky, a part-covered pixel resolves as sky, as the Atmosphere composites per pixel, so those silhouettes stay as sharp as without MSAA.
- Detail Level fades and Impostor cards still dither under MSAA. Alpha-to-coverage serves Static and Foliage cut-outs only; rendering.md's line that it replaces the fade's dither is corrected.
- Normals do not turn with the bend. There is no specular occlusion for leaves, as the foliage vertex has no ambient occlusion byte. Gusts vary per instance in time, not as fronts across the forest.
- Far trees' own shadows in cascades 2 and 3 are off by at most their sway, as those cascades keep the rest pose.
- The Impostor's bark shines through as its leaves do, since the atlas does not tell them apart; seen backlit, that is the colour gap at the switch.
- `Mesh.WindStiffness` under 0.1 sways as 0.1 does, as near-zero stiffness made the response unbounded. The Recipes' doc "0 does not move" holds.
- Foliage-kind MeshInstances moved from the early and late phases to the foliage phase, so a tree no longer hides what is behind it in the pyramid.
