# M3 results: foliage

What slice 17 of [m3-slices-rendering.md](m3-slices-rendering.md) built, measured and changed from its plan. Split out of [m3-results-materials.md](m3-results-materials.md), which keeps slices 14 to 16, to keep each under the size limit.

## 17. Foliage rendering

**Result:** Built ([foliage.md](../design/foliage.md); research in [foliage-shading-and-wind.md](../research/foliage-shading-and-wind.md) and [foliage-msaa-and-cards.md](../research/foliage-msaa-and-cards.md)).
- **Wind:** `Renderer.Wind` sets a direction, speed and gusts. `wind.slang` moves a Foliage vertex in the mesh's axes from its Wind Word. The trunk bends by height squared and keeps each point's distance from the root; limbs sway and bob by lever squared and size; leaves flutter along the normal. Stiffness comes from `Mesh.WindStiffness`, which `Renderer.CreateMesh(TreeBundle, ...)` sets. Each instance has its own phase from its position and pool slot. Every wave is a whole number of cycles per 64 s, so the clock wraps there without a jump.
- **Culling:** the cull grows a Foliage mesh's sphere by the most the Frame's wind moves a vertex (`windMargin`). Foliage-kind MeshInstances now draw in the foliage phase, so they never feed Hi-Z.
- **Shadows and Impostors:** shadow cascades 0 and 1 sway as the Views do. Cascades 2 and 3 keep the rest pose, as they are cached, and a swaying receiver looks them up where it rests, so its shadow sways with it. A mesh with an Impostor calms to still between twice its Impostor's switch height and the top of the fade band into it, measured from its sphere's centre as the cull measures it.
- **Leaves:** `Material.Foliage` adds Unreal-style wrapped transmission through a new `IShadingModel.transmitted`, summed in `lightSurface`. Anime gives it as a flat tone. An Impostor inherits the flag.
- **MSAA:** `RenderingSettings.Msaa` (off, 2× or 4×; 2× takes 4× on a device without it) multisamples the Views pass into its own targets and resolves them at each View's last scope, before the sky and post. Depth resolves to the nearest sample (MAX where offered with independent stencil resolve, else sample 0); the Hi-Z pyramid reads the multisampled depth itself. Cut-outs write their own sample mask, alpha-to-coverage by hand. The Scene Target's alpha is the share of each pixel a surface covers, and the Atmosphere blends its haze and its sky, the sun, moon and stars by it, so a leaf's edge keeps its share against the sky.
- **Tests:** two CsCheck properties on the CPU mirror `FoliageWind`: no vertex moves past the cull margin, and motion is continuous in time and across the clock's wrap. A GPU test under validation matches a backlit tree's goldens `foliage-still`, `foliage-wind` (a held moment, which must move it), `foliage-msaa` (4×, which it checks ran), `foliage-anime` and `foliage-msaa-sky` (4× under an Atmosphere), and checks that a swaying, multisampled Frame allocates nothing. The foliage bit, the 64-byte push constants and `FoliageWind`'s and the swaying cascades' constants are rows of the existing shader twin tests. CI's lavapipe (Mesa 26.2.4) runs 4× with the sample-0 depth resolve, as the nightly reports; the RTX 5090 takes the nearest-sample one. The goldens come from nightly runs 49781376837 and 49786422379.

Measured on the RTX 5090 in Release with no other GPU work running. Each figure is the `views` pass's fastest Frame over 300 Frames, in three alternating rounds after a warm-up. Medians and p95 swung with the GPU's clocks, by up to 2× within a round. The scene is 1,600 broadleaf trees at 400 a hectare (Level 0 leaf cards with 256² maps, Impostors past the switch), seen from 1.7 m inside the forest, a 14 m/s wind with gusts 0.5, Photoreal. The review's fixes (one resolve per View, Hi-Z from the multisampled depth, the sky by coverage, far-cascade receivers at rest) were measured against the first version in the same session; first version → final.

| Views pass | 1920 × 1080 | 2560 × 1440 |
| --- | --- | --- |
| Still air, MSAA off | 0.65–0.67 → 0.67–0.80 ms | 1.12–1.19 → 0.98–1.11 ms |
| Wind, MSAA off | 0.67–0.69 → 0.69–0.77 ms | 0.97 → 0.98–1.13 ms |
| Wind, 2× | 0.99–1.00 → 0.83–0.84 ms | 1.42–1.43 → 1.16 ms |
| Wind, 4× | 1.10–1.12 → 0.93–0.94 ms | 1.56–1.58 → 1.30–1.31 ms |

The wind costs at most 0.02 ms in the Views pass and about 0.01 ms in the `shadows` pass (0.18–0.23 ms median either way), as its maths runs per vertex; the far receivers' rest-pose lookup shows no cost above the noise. 4× MSAA costs 0.26 ms at 1080p and 0.32 ms at 1440p on this forest, 13% of the milestone's 2.5 ms, and 2× about 60% of that: resolving once per View instead of after every rendering scope saved 0.16 to 0.27 ms. Under an Atmosphere at 1440p the `sky` and `sky objects` passes take 0.064–0.068 ms together, against 0.043–0.049 ms in one draw with depth tests: the sky's second draw and sky objects over the whole View cost 0.02 ms.

The far cascades were checked on the RTX 5090 through a long lens at crowns 150 to 260 m away, in cascades 2 and 3, still and at eight moments of a 25 m/s wind. With the rest-pose lookup the crowns' mean luminance under the wind stays within 0.15/255 of still air's (86.54–86.80 against 86.68); without it, it rose by 0.25–0.52 as leaves swung out of their own rest pose's shadow, and the crowns' self-shadow no longer lined up with their limbs.

The per-pixel cost of foliage was measured on twenty full-screen layers of a masked, double-sided Foliage card of 512 triangles. The nearest layer hides the rest by early depth, so this is one shaded foliage pixel: 0.07–0.12 ns at both sizes, swaying or not. 4× MSAA added about 0.1 ms at 1440p. Slice 14 measured an opaque layer at 0.04–0.08 ns.

Deviations:
- The colour resolve is the hardware average, not the research's luminance-weighted compute pass. On a device with only the sample-0 depth resolve, a part-covered pixel's surface share may go unhazed.
- Detail Level fades and Impostor cards still dither under MSAA. Alpha-to-coverage serves Static and Foliage cut-outs only; rendering.md's line that it replaces the fade's dither is corrected.
- Normals do not turn with the bend. There is no specular occlusion for leaves, as the foliage vertex has no ambient occlusion byte. Gusts vary per instance in time, not as fronts across the forest.
- The Impostor's bark shines through as its leaves do, since the atlas does not tell them apart; seen backlit, that is the colour gap at the switch.
- `Mesh.WindStiffness` under 0.1 sways as 0.1 does, as near-zero stiffness made the response unbounded. The Recipes' doc "0 does not move" holds.
- Foliage-kind MeshInstances moved from the early and late phases to the foliage phase, so a tree no longer hides what is behind it in the pyramid.
