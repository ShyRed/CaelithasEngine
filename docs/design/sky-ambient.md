# Sky ambient

The light that does not come straight from the sun: the sky's, the moon's, the night's floor, and what hides each from a surface. Built in M3 slice 21. The sources are [sky-ambient.md](../research/sky-ambient.md) and [sky-ambient-sources.md](../research/sky-ambient-sources.md). The mechanics are in `SkyIrradiance` (the CPU mirror), `AtmospherePass`, `SkyRadiance`, `AmbientOcclusion`, `Canopy`, `ViewPass.Ambient` and the shaders `sky-light.slang`, `ambient.slang`, `gtao.slang` and `canopy.slang`.

## Decisions at a glance

| Decision | Value | Why |
| --- | --- | --- |
| Diffuse sky | L2 spherical harmonics per View per Frame, from the View's Sky-View Table | Nine colours; under 3% mean error for any sky (Ramamoorthi and Hanrahan) |
| Projection | 2,048 Fibonacci directions over the upper hemisphere, one workgroup per View, bilinear reads | Equal solid angles, so no per-texel weights for the table's squared mapping |
| Below the horizon | One ground colour: its albedo times the direct light on level ground and the sky above it | Exact in L2: `0.5 L (1 − z)` |
| Mirror | The terms odd in the sky's local y are 0 for the clear sky | The table holds half a turn, mirrored about the sun's vertical; clouds break the mirror |
| Night floor | 0.002 lux × `SkyBrightness.Airglow`, isotropic, in band 0 | Starlight and airglow; the ground is never black |
| Specular sky | An 8-mip chain on the Sky-View Table, `lod = 7 · perceptual roughness` | Free beside the table; no cube capture |
| Split sum | Slice 14's DFG table, not the analytic fit | The table was there already, and exact |
| Specular occlusion | Lagarde's `saturate(pow(NoV + a, exp2(−16 r − 1)) − 1 + a)`, `r` = GGX alpha | Rough surfaces fall back to `a` |
| Horizon | Filament's `min(1 + r·n, 1)²` on the vertex normal | Normal maps do not reflect the ground |
| Moonlight | A second directional light | Moonlit nights without a second shadow map |
| Caster | The stronger of sun and moon after transmittance, swapped once the other is 5% stronger; its shadow fades in from equal light to twice the other's | Twilight swaps without a step, and a ratio near 1 does not redraw the cascades every Frame |
| Occlusion | XeGTAO (MIT) at half resolution from the pre-pass's depth and normals, between the pre-pass and the shading; bent normals, multi-bounce at the diffuse colour | Contact shading; 0.5 m scale; no Frame of lag |
| Canopy | Crowns from the CPU Scatter, splatted into a 1 km map around the first View; full cover lets through a measured floor light per layer, after multi-bounce (N9c) | Forest floors shaded at scale, which GTAO cannot see, as dark as real stands |

## Sky light

Each Frame, after the Sky-View Tables, the Atmosphere pass projects each View's table and writes an `AmbientLight` for it into a per-slot buffer: nine coefficients with each band's `A_l / π` and basis constant folded in, the ground's radiance, and the horizon. A white Lambertian surface facing `n` shows `shWhite(sh, n)`, clamped at 0. Everything is in Scene Target units, so pre-exposed. Without an Atmosphere the Views pass writes a flat one, `DirectionalLight.Color × Ambient` in band 0 and as the ground.

The same pass copies each View's table into its layer of `SkyRadiance`, a 192 × 108 RGBA16F array with 8 mips of 2 × 2 averages. Specular reads it in the mirror direction, in the table's own mapping, and blends to the ground colour below the horizon over `0.02 + 0.5 r²` radians. The mips are box filters, not GGX convolutions, and the `n = v = r` assumption is the split sum's: grazing reflections are a little sharp.

**Clouds (N10b).** The Sky-View Table holds no clouds. The clouds pass keeps, per View, 128 directions of the upper hemisphere: each the clouds' change to its clear radiance, their own light less what they hide. It refreshes one direction in 8 a Frame, under the flat layer every fourth Frame, with a short march beside its trace (every direction on a cut, a Recipe change or a turn of the casting light by a degree; the kept ones rescaled with the exposure), and after the trace phases have read the clear sky light it adds the change, projected the same way, to the `AmbientLight`: all nine coefficients, so the terms odd in y may be nonzero. The ground's direct light dims by the clouds' mean transmittance over the sky. `sh[0].w`, the exposure's open light, stays the clear sky's, so in a cloud's shadow the ground meters 1 to 2 EV under it ([exposure.md](exposure.md#metering)). The specular sky stays clear. For the sea's reflection the pass also sums the change into three bands of height, each a mean and a turn towards x and y (`AmbientLight.clouds`), with the air in front of the clouds in it. The harmonics leave that air out, so clouds light the ground a little too warm.

The moon does not add to the Sky-View Table, which holds the sun's in-scatter only. A moonlit sky's glow is missing; the night floor covers part of it.

## Moonlight and the caster

The moon's light is its disc's: the sunlit part from the phase law plus earthshine, times `SkyBrightness.Moonlight`, times the air's transmittance at its altitude. The View constants carry two lights. The caster is the one whose luminance is greater in the first View. The other takes over once it is 1.05 times as strong, so a ratio hovering near 1 does not swap the caster, and redraw every cascade, each Frame. Its shadow strength is `smoothstep(1, 2, E_caster / E_other)`, 0 while the caster is the weaker, so at the crossing in twilight both are unshadowed and neither steps. The strength applies after the Shading Preset's `shadow`, so Anime's threshold keeps its shape while the shadow fades. The other light is never shadowed. The shadow cascades follow the caster.

## Occlusion

**GTAO.** A port of XeGTAO's main pass. `RenderingSettings.AmbientOcclusion` picks Off, Low (1 slice × 2 steps), Medium (2 × 2, default) or High (3 × 3). It runs in the Views pass between each View's depth pre-pass and its shading ([depth-prepass.md](depth-prepass.md)), at half resolution: 4 MIPs of view-space depth, the main pass with XeGTAO's defaults (radius 0.5 m × 1.457, falloff 0.615, final power 2.2), and one 5 × 5 depth-aware blur. Under TAA (N2b) its noise is XeGTAO's spatio-temporal noise stepped by the View's jitter phase, each preset takes one slice fewer (none under one) and the blur shrinks to 3 × 3: TAA's history accumulates the eight phases with the shaded colour ([nature-temporal-dither.md](../research/nature-temporal-dither.md); cost in [nature-results-core.md](../plans/nature-results-core.md#n2b-temporal-dither-fades-and-gtao)). A View's first Frame after a cut, with no history, keeps the full preset and the still noise. It stores the bent normal and the visibility as R8G8B8A8 in an R32_UINT image. Its normal is the pre-pass's normal target at the pixel its depth MIP 0 takes, the top-left of each 2 × 2: the interpolated vertex normal (an Impostor's baked one), flipped on back faces, without normal maps, as XeGTAO advises over normals rebuilt from depth (N1b, [nature-gtao-prepass.md](../research/nature-gtao-prepass.md)). Under MSAA the pre-pass's last scope resolves depth to the nearest sample and the normal to sample 0, so at an edge they may name different surfaces; where sample 0 holds no surface, the normal faces the camera. A compute resolve was judged not worth it for half-resolution occlusion.

**Where something moves past (#645).** TAA's history averages that noise only where it holds the same occlusion. Where an arm, a horse's leg or a door has just moved off a surface there is none, and where it is about to arrive the occlusion changes faster than the history follows. At High, cloth beside a swinging arm showed grain: 4.5% of its brightness off behind the arm and 7.7% before it. So under TAA a pass beside the depth MIPs (`gtaoSeen`) says for each texel how little TAA has of it, and the main pass takes more slices there. It knows of no kinds of things.

- **Uncovered:** it counts for how many Frames a surface has shown. The count starts at 0 where the place it was at, by the pre-pass's motion, showed another depth (more than 0.3% off) that moved otherwise on the screen (0.1 px a Frame or more), and where it came in over the View's edge. Parallax counts: a camera passing a trunk uncovers the meadow. With 1%, a hand 2 cm off a coat was taken for the coat.
- **Changing:** eight taps within 0.3 m look for something nearer that moves past, and it counts by how far it goes in a Frame against how far away it is. Slow things and parallax count for nothing.
- **More slices, no other blur** (`FreshSurfaces`, a row per quality): 12 in place of 2 at High, 6 in place of 1 at Medium; after uncovering for 4 Frames, fading out by the eighth. A wider blur that keeps to the normals made the new surface look unlike what it turned into.
- **A most it can cost:** all additional slices of a View together are at most what 15% of its texels would take, so 1.5 a texel at High. If more is new, each takes less.
- **What sways is left out:** grass, flowers and foliage, by the material byte's bit. Nobody sees grain on a blade, and a meadow took most of that share: 30% of the View was new to a camera following a walker. Without them it is about 0.1% in meadow and forest and up to 21% in a fast turn. A cloak, a banner, a mane or a door isn't marked so and takes part.
- **Against more slices everywhere:** on the cloth of a walking person, beside 64 slices and in levels of 255, 2 slices are 0.68 off, 4 are 0.43, 6 are 0.34 and this is 0.31.
- **TAA's own test can't serve:** it starts at 10% of the distance ([temporal-aa.md](temporal-aa.md#disocclusion)), and an arm passes some 3% before the body. A plug-in upscaler shows nobody its history.
- **Memory:** 16 bytes a half-resolution texel, 33 MB at 4K and 15 MB at a Render Scale of 67%; none without TAA or with occlusion off, as at the sample's Low.

The shading reads the same Frame's result at its own point, projected into its View's half-resolution area: the four nearest texels, bilinear, each kept only where its depth is within 6% (plus 2 cm) of the point's, a depth-aware upsample. Where none match the point is unoccluded. Every View's passes write the area its own shading then reads before a later View draws, so one set of images serves every View, and an inset never changes what the View beneath it reads. A resize or a quality change shows occlusion in its first Frame. The bent normal turns the shading normal by as much as it turned the geometric one. Visibility goes through Jimenez's multi-bounce (2016, equation 10) at the surface's diffuse colour, and into Lagarde's specular occlusion.

**Canopy.** A game gives `Renderer.AddCanopy` a crown shape per Scatter layer (`CanopyShape`: radius and top height at scale 1, and the transmittance `T` of its full cover) and calls `CanopyLayer.Place` for each Node its Scatter places. `ScatterCanopy.Crowns` turns the placed instances into crowns, a pure function of the chunk. The renderer keeps each Node's crowns in a small buffer. In the cull pass it splats those within reach into a 512² map of 2 m texels around the first View's camera, on the plane square to the body's radius: per texel, the greatest optical depth `cover · −ln T`, the highest top, and the highest crown base, half the tree's height below its top. A 7 × 7 window then gives, in RGBA16F, the mean of the light the texels let through, `exp(−depth)`, and the highest top and base. A crown covers its disc fully to 70% of its radius, then fades to its edge. The map is redrawn only when its centre moves a texel or a Node changes. A point `h` metres above the plane sees `T̄ ^ saturate((top − h) / (top − base))` of the sky, fading to 1 over the map's outer 32 texels.

`T` is a closed stand's measured floor light, the share of the open sky's light on the floor in full leaf: closed old beech 0.013, young dense Norway spruce about 0.04, closed silver birch 0.15 ([nature-forest-light.md](../research/nature-forest-light.md)); 0.05 by default. It is a layer's, not a renderer constant, because species differ tenfold and a game may scatter them as separate layers. A point in a gap or at an edge sees a mix of open and covered sky, so the window averages light, not its log: half the cover lets `(1 + T) / 2` through. Down through a crown the light falls as Beer and Lambert have it in leaf area, which the same measurements fit, from 1 at its top to `T` at its base: closed stands' crowns span about half the height (`CanopyShape.CrownRatio`, beech stands 0.47 to 0.50), so a crown's upper half is shell and only what stands beneath gets the floor's light. A floor sensor counts the canopy's inter-reflection, so the canopy multiplies both ambient lobes after GTAO's multi-bounce, not inside it: full cover shows `T` of the open sky whatever the ground's albedo. Before N9c a fixed `exp(−1.6)` went through multi-bounce at the ground's albedo, so full cover over ground of 0.5 showed 0.35, 27 times a beech stand's light.

One canopy at a time; a second needs the first removed.

## Shading Presets

Both take `ambient(s, AmbientSample, dfg)`. Photoreal shades both lobes as above. Anime uses the harmonics' mean over the sphere (`AmbientSample.average`, band 0) times the visibility, so its flat shading stays flat.

## Exposure

With the sky lighting the ground, the meter no longer has to expose for the bright part of the picture: it takes the 10th to 90th percentile and counts the sky a tenth ([exposure.md](exposure.md#metering)).

## Costs

Measured on the local RTX 5090 at 2560 × 1440 (`Bench`): see [m3-results-light.md](../plans/m3-results-light.md#21-sky-ambient).

## Tests

- `SkyIrradianceTests`: a uniform sky lights every normal alike, a hemisphere gives `π L (1 + n·z) / 2`, and a dawn sky is within 3% mean and 9% maximum of brute force.
- `AtmosphereTests`: the GPU's harmonics of its own table match `SkyIrradiance` within 1%; a moonlit pixel within 10%; Aerial Perspective on patches at 1, 8 and 64 km; GTAO darkens a crease, and follows its block in the very Frame the block moves; a closed beech crown leaves the ground beneath it 0.013 of the open sky, within 0.001.
- `AmbientOcclusionTests`: what an arm, a hand almost on the cloth and a passing camera have just uncovered, and what is about to be hidden, is within a few percent of the same Frames with 64 slices.

## Not done

- The moon's glow in the sky and its in-scatter on the Aerial Perspective.
- Reflection probes; a GGX-convolved specular chain.
- A canopy per View, and more than one canopy.
- The sun's light that leaves pass to the floor beneath, which tints real shade green ([nature-forest-light.md](../research/nature-forest-light.md#1-what-reaches-a-closed-forests-floor)); the canopy dims the sky's blue light only. A transmittance per variant within a layer.
- The canopy in the Aerial Perspective's in-scatter: shade at 30 to 100 m keeps a veil of 1 to 5% as if under open sky.
