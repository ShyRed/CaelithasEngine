# Sky ambient research (CaelithasEngine) - 2026-12

Date: 2026-12-14. Legend: [V] = fetched and checked this session (URL given); [S] = secondary source (named); [M] = from memory, re-verify. Also [calc] = our arithmetic, [A] = analysis.

Scope: skylight and moonlight on a Surface and on meshes, a starlight and airglow floor, occlusion under trees, the exposure band once the ground is lit, and tests, including one that measures aerial perspective on a Surface. Today the shaders apply a Lambert sun plus a flat ambient fraction, so the ground is black before sunrise. The tables, the sun's colour and the Moon's illuminance are in [atmosphere.md](atmosphere.md), [sky-rendering.md](sky-rendering.md) and [sky-objects.md](sky-objects.md); the meter is in [auto-exposure.md](auto-exposure.md). Not repeated here.

## 1. How Unreal lights the ground from the sky

**Findings**
- [V] A Sky Light with Real Time Capture gives dynamic diffuse and specular lighting, and takes in the Sky Atmosphere. The 4.27 page gives about 1.465 ms for a full 128x128 capture per Frame, and time slicing spreads it out. https://dev.epicgames.com/documentation/en-us/unreal-engine/sky-light?application_version=4.27 (via search summary, [S]); https://dev.epicgames.com/documentation/unreal-engine/sky-lights-in-unreal-engine?lang=en-US
- [V] "Lower Hemisphere Is Solid Color" sets all light from below the horizon to one colour. It stops leaking and is right on a planet where the ground blocks the sky. Same URLs.
- [V] The sky is about 20% of the light on a white diffuse surface under a zenith sun. The Moon is a second light with no multi-scattering; Epic gives 0.26 lux. The lower hemisphere can look black unless something fills it. https://dev.epicgames.com/documentation/en-us/unreal-engine/sky-atmosphere-component-in-unreal-engine
- [V] The Hillaire EGSR 2020 paper abstract lists cheap tables and a multi-scattering approximation. It says nothing about Sky Light capture; the PDF is too large to fetch. https://diglib.eg.org/items/8a3e5350-18b3-46bd-9274-3add5af88c75
- [V] Hillaire's sample code is MIT and has no ambient capture. https://github.com/sebh/UnrealEngineSkyAtmosphere

**For us**
- [A] A capture to a cube, then a filter, is the costly route. We already hold a per-View sky-view table (192 x 108, in-scatter of both lights) that covers the sphere. Project that to SH, and skip the cube.
- [A] Take the sky's in-scatter for the upper hemisphere. Below the horizon use one colour: `albedo_ground * (E_sun cos z + E_sky) / pi`, Epic's lower hemisphere idea. Do not read the table's below-horizon texels as sky.

## 2. SH irradiance from the sky-view table

**Findings**
- [V] Nine coefficients (three bands) give average error about 1% and maximum below 5% on natural lighting; irradiance is a quadratic polynomial in the normal. Ramamoorthi and Hanrahan 2001. https://cseweb.ucsd.edu/~ravir/papers/envmap/envmap.pdf (via search summary).
- [V] Filament pre-convolves with the cosine and pre-scales, so the coefficients are colours; two bands make it a 4x4 matrix-vector product. No texture fetch, "orders of magnitude" faster than an irradiance cube. https://google.github.io/filament/Filament.md.html
- [calc] A constant radiance L on the upper hemisphere has irradiance `pi L (1 + n.z) / 2` at every normal, exactly in L2: the step function's even Legendre terms above l = 0 integrate to zero, and the cosine kernel zeroes odd l above 1. So a hemisphere sky is an exact test.
- [calc] Projecting 192 x 108 = 20,736 texels to 9 x 3 coefficients is about 0.56 million multiply-adds, one workgroup with a shared-memory reduction. [A] A few microseconds of work, but one group has latency; assume 0.01-0.03 ms until measured.
- [V] Bruneton's irradiance table is 64 x 16, for a horizontal surface only. See [atmosphere.md](atmosphere.md#1-models-and-trade-offs). Use it as a cross-check of the SH at `n = up`, not as the ambient.

**For us**
- [A] Update every Frame, no time slicing: the table is smooth and already per View. UE slices because it renders a cube; we do not.
- [A] The View constants ring (112 bytes today) gains 9 x float4 (144 bytes) of SH, the Moon's direction and colour, and the floor. The workgroup that writes the sun and Moon illuminance also writes this.

## 3. Moonlight and the floor

**Findings**
- [calc] Full Moon 0.31 lux ([sky-objects.md](sky-objects.md)) against about 0.002 lux for a clear moonless night with airglow: 155 times. Moonlit white diffuse: `0.31 / pi = 0.099 cd/m2`.
- [V] A clear moonless night sky with airglow is about 2 mlux; 0.2 mlux without. Airglow is 60-70% of it, zodiacal light 25-30%. https://en.wikipedia.org/wiki/Orders_of_magnitude_(illuminance) ; [S] search summary of https://arxiv.org/pdf/2101.01500 . Low-airglow dark sky luminance 2e-4 cd/m2 (MNRAS, https://academic.oup.com/mnras/article/446/3/2895/2892638).
- [calc] An isotropic floor of 0.002 lux is `L = 6.4e-4 cd/m2`, and a surface of albedo 0.2 shows `1.3e-4`: EV100 about -9 at `L = 2^(EV-3)`. The dawn scene's -4 clamp shows it black, as real eyes nearly do.
- [V] Epic's Moon is a second sun-like light with no multi-scattering. Same Sky Atmosphere page.

**For us**
- [A] A second directional term in the mesh and Surface shaders: colour is the Moon's per-channel illuminance after transmittance (already reddened near the horizon) times its brightness multiplier, times `cos`. No extra tint.
- [A] One shadow caster per Frame: the stronger of sun and Moon after transmittance, with a cross-fade over a few Frames where they cross in twilight (civil twilight 3.4 lux against 0.3 lux, [atmosphere.md](atmosphere.md)). No second cascade set.
- [A] The floor is an isotropic term `0.002 lux / pi`, added to the SH's band 0. A Brightness Multiplier for it joins the others.
- [A] The sky-view's Moon in-scatter reaches the SH for free, so moonlit sky glow lights the ground.

## 4. Specular ambient

**Findings**
- [V] Split sum: `L ~ [f0 DFG1 + f90 DFG2] * LD`; a prefiltered mip cube for LD, mip `8 * perceptualRoughness` for 256^2; a two-channel LUT or analytic fit for DFG (Karis, Narkowicz). https://google.github.io/filament/Filament.md.html (Karis 2013 notes were too big to fetch: https://blog.selfshadow.com/publications/s2013-shading-course/karis/s2013_pbs_epic_notes_v2.pdf)
- [V] Horizon term: `min(1 + dot(r, n), 1)^2`. Lagarde's specular occlusion: `clamp(pow(NoV + ao, exp2(-16 r - 1)) - 1 + ao, 0, 1)`. Same Filament page.

**For us**
- [A] The sky's in-scatter is smooth (no discs; Sky Objects draw them later). So LD at roughness r is a mip of the sky-view table. Give the table a full mip chain (8 mips for 192 x 108, a few microseconds) and look up by direction and `r`. Sun and Moon speculars stay analytic. No cube.
- [A] A mirror-like Surface (water) wants the true sky; it reads the table at mip 0.

## 5. Occlusion under trees

**Findings**
- [V] GTAO: 0.5 ms at 1080p on a PS4; multi-bounce fit for coloured occlusion; a specular occlusion (GTSO); bent normals from the visibility cone. Jimenez et al. 2016. https://research.activision.com/publications/2020-03/practical-real-time-strategies-for-accurate-indirect-occlusion (search summary)
- [M] Multi-bounce: `a = 2.0404 albedo - 0.3324`, `b = -4.7951 albedo + 0.6417`, `c = 2.7552 albedo + 0.6903`, `ao' = max(ao, ((ao a + b) ao + c) ao)`. Re-verify against the paper.
- [V] XeGTAO is MIT. High is 18 samples per pixel; Medium about two-thirds of High, Low two-thirds of that. 0.56 ms at 1080p High on an RTX 2060; 1.4 ms at 4K on an RTX 3070. Bent normals add about 25%. It leans on TAA for temporal accumulation. https://github.com/GameTechDev/XeGTAO
- [calc] Half resolution, Medium: `0.56 * 0.25 * 0.67 = 0.09 ms` at 1080p, about 0.17 ms at 1440p, if cost scales with pixels. Unmeasured on our hardware.
- [A] GTAO sees only what is in the depth buffer and a few metres around. A forest's shade comes from a canopy tens of metres across.

**For us**
- [A] Two scales. Fine: half-resolution GTAO with bent normals (already in [rendering.md](../design/rendering-scene.md#lighting)), which multiplies the SH lookup, and the multi-bounce fit.
- [A] Coarse: the Scatter of trees knows each crown's position and radius. Rasterise them into a canopy-cover heightfield per Surface Chunk (one texel per 2 m, R8), a pure function of the Recipe and Seed like the Scatter itself (ADR 0006). The Surface shader multiplies sky irradiance by `exp(-k cover)`; Impostor trees carry a baked crown value. `k` is a tuning constant with no source.

## 6. Exposure band once the ground is lit

**Findings**
- [V] Epic suggests Low Percent 70-80 and High 80-95. [M] Epic's defaults are 80 and 98.3; re-verify. https://dev.epicgames.com/documentation/en-us/unreal-engine/auto-exposure-in-unreal-engine
- [calc] At dawn the sky fills the upper half and the ground the lower, so the 75th percentile sits in the sky until the ground is lit.

**For us**
- [A] Keep the high end at 95, so the sun's splat stays out. Lower the low end only as far as the goldens allow: try 60, then retune `Compensation` until the noon golden keeps its EV100 (12.96 at sunrise is the existing check).
- [A] The -4 EV floor stays.

## 7. Tests

**Findings**
- [calc] A pixel on a wall facing the camera is `L_d = T(d) L_0 + S(d)`, with `T` the transmittance and `S` the in-scatter along the ray. Render a black-albedo patch to read `S`, and a bright one to read `T L_0 + S`, with `L_0` read at the near distance.

**For us**
- [A] `SkyIrradianceReference` (headless, Procedural.Tests): one theory, rows for a uniform sky (`E = pi L` at every normal), the hemisphere sky (`pi L (1 + n.z) / 2`, exact), and the dawn sky from `AtmosphereReference` against brute-force cosine integration (within 3% mean, 5% maximum, the paper's bounds). Extend `AtmosphereTests` with the GPU SH against it by PSNR.
- [A] Moonlit Surface: a flat patch of known albedo under the Moon at a known altitude, fixed Exposure; assert the pixel is `a/pi (E_moon sin h + E_sky + E_floor)` within 5%. Regenerate the night and moonrise goldens: the ground is now visible, an intended change.
- [A] Aerial perspective on a Surface (closes the gap in [exposure.md](../design/exposure.md#dawn-tuning)): a camera-facing wall patch of fixed pixel size at 1, 8 and 64 km, black and white albedo. Assert `S` within 3% and `T` within 2% of `AtmosphereReference` integrated along the ray, and `T` falling with distance.

## Choices this drives

- **Diffuse skylight:** project the per-View sky-view table to L2 SH each Frame in the light-buffer workgroup (about 0.01-0.03 ms, unmeasured). Upper hemisphere from the table, below the horizon one colour from the ground albedo and the sun. Evaluated per pixel as a quadratic in the (bent) normal. Replaces the flat ambient fraction. No cube, no time slicing.
- **Specular ambient:** mip chain on the sky-view table as LD, analytic DFG, Lagarde specular occlusion, horizon term. No prefiltered cube.
- **Moonlight:** a second directional term from the Moon's illuminance after transmittance and brightness multiplier. One shadow caster, the stronger light, with a cross-fade in twilight. Plus an isotropic 0.002 lux floor.
- **Occlusion:** half-resolution XeGTAO (MIT) Medium with bent normals and multi-bounce, about 0.09-0.17 ms by [calc]; plus a per-Surface Chunk canopy-cover heightfield from the Scatter for forest-scale shade. Sky ambient itself stays well under 0.1 ms; with GTAO the total is under 0.2 ms. If GTAO runs over, drop to Low.
- **Meter:** high 95, low 75 to 60, retune `Compensation` against the goldens; keep the -4 EV floor.
- **Tests:** the SH reference theory, a moonlit pixel test, regenerated night goldens, and the black/white wall aerial-perspective test.
- **Design docs to update:** [atmosphere-and-sky.md](../design/atmosphere-and-sky.md) (Sun on meshes, Not yet), [views-and-depth.md](../design/views-and-depth.md#the-mesh-path) (View constants size), [rendering.md](../design/rendering-scene.md#lighting) (ambient), [exposure.md](../design/exposure.md) (Not done: percentile default).
