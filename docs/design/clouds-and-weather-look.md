# Clouds and the look of weather

Status: the volumetric low layer is built (N10a), from a Recipe; cloud shadows and the flat layer are N10b; reading the Weather Map and the rest of the weather look arrive in the Weather look phase ([roadmap.md](roadmap.md)) · Packages: `CaelithasEngine.Rendering` (`AtmospherePass`, `clouds.slang`), `CaelithasEngine.Procedural` (`CloudRecipe`)

What the clouds and the wet and snowy surfaces look like, and what they may cost. The weather itself (wind, precipitation, storms) is Gameplay Output and lives in [climate-and-weather.md](climate-and-weather.md); everything here is Visual Output built from it ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)). Split out of [atmosphere-and-sky.md](atmosphere-and-sky.md), which was at its size limit. Research: [weather-rendering.md](../research/weather-rendering.md), [nature-cumulus.md](../research/nature-cumulus.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Layers | One volumetric low layer and one 2D high layer on an Earth-like body; each body lists its own layers | Horizon's split holds at planet scale; Venus and Mars need other decks |
| Layer list | Later: `AtmosphereDesc` holds base, top, optical thickness, colour and particle kind per layer, derived by default, overrides win ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)), with the weather core and a Version bump then. Until then `CloudRecipe` holds the one low layer, in Earth's metres | Altitudes follow the Atmosphere, not fixed metres; the desc is Gameplay Output and stays unchanged until weather needs it |
| Orbit | The same shell march at a coarser step; a textured shell on Low | An unrelated 2D look pops on approach |
| Input | The **Weather Map**: 6 × 512² RGBA16F (coverage, precipitation, cloud type), built on the GPU from the Gameplay fields | One input for clouds, rain, fog and wind |
| Coverage today | `AtmosphereInstance.Clouds`, a `CloudRecipe` (coverage, type, base, top, extinction, Seed), until weather exists; ADR 0030's `Weather.At` and the Weather Map replace its coverage and type, and its wind replaces `Renderer.Wind` | N10a lands before the weather core |
| History | Clouds keep their own history, not TAA's | TAA reprojects cloud pixels by the camera's turn alone, so wind-moved clouds ghost |
| Wet and snowy surfaces | WetLevel and SnowLevel per pixel, extra inputs to the existing shading step | No new materials; levels carry history |
| Budget | Inside each preset's existing share (below) | Weather adds no frame time of its own |

## Clouds

- **Shells:** each layer is a spherical shell between its base and top altitudes. Low layers are marched; high layers are textures scrolled by the wind map. Earth-like: low from the surface to about 2 km, a high layer from about 6 km. Layer lists for other bodies come with their presets, each with its Reference Set.
- **The low layer (N10a, built):** the `clouds` pass after `atmosphere` marches it into a buffer a third of the Scene Target's width and height (a quarter left edges soft), one pixel of each 4 × 4 block a Frame in Bayer order, with coarse steps through clear air and 50 m steps inside cloud (Schneider 2015). Density (N10c): the weather noise's coverage grades towards each patch's middle and domes the cloud's top there; a profile that rises all the way up and stops short of 1 lets the Perlin-Worley shape volume, part Worley cells and varying twice as fast with height, carve every cloud, so clouds are domes with leaning sides, not patches extruded into boxes; the detail volume erodes the edges, deeper towards the top and part folded into creases, and a power under 1 above the wisps gives a thin, dense skin. Light: the sun or the moon, whichever casts the shadows, through six cone samples, the first 10 m out so a billow shades its neighbour, and one far one (Beer), a two-lobe Henyey-Greenstein phase and four multiple-scattering octaves (Hillaire 2016); the View's sky light, sky above and ground below, more where the cloud is thin and less under the cloud 150 m above. Mechanics: `AtmospherePass.Clouds.cs`.
- **Noise volumes:** a 128³ shape over 4.8 km, a 32³ detail over 0.4 km and a 256² weather noise over 38.4 km, baked on the GPU from the GPU noise when the Seed of the first View that draws clouds changes: Visual Output, so a change bumps `AtmospherePass.CloudsLookRevision`. One rung, no Ladder; the Stand-in is a clear sky; no Gameplay stage; clouds join no Readiness step, so they never hold back the forest's ([ADR 0031](../adr/0031-nothing-waits-for-a-whole-set.md)). The noise is anchored per body and drifts with the wind accumulated each Frame, so clouds stay put as the camera walks.
- **Look today:** domed, lobed fair-weather cumulus (N10c, [#249](https://github.com/ShyRed/CaelithasEngine/issues/249)); side-lit creases are still lighter than in photographs ([#259](https://github.com/ShyRed/CaelithasEngine/issues/259)). Known artefacts: a faint comb at a cloud's top edge during a turn ([#245](https://github.com/ShyRed/CaelithasEngine/issues/245)); a bright sky pulls the auto exposure down, so clouds and ground land darker than in photographs ([#248](https://github.com/ShyRed/CaelithasEngine/issues/248)).
- **Composite:** the sky composite upsamples the buffer by Catmull-Rom, clamped to the 2 × 2 texels around, behind every surface and over far surfaces the clouds stand in front of (there only where they hide the surface; the sky objects read one bilinear tap), inside the Aerial Perspective at the clouds' transmittance-weighted distance. The sun disc, moon, stars and glow dim by the clouds' transmittance, and so does the glare.
- **From orbit:** the same density function at a larger step, so the ground-to-space change does not pop. The limb march stays M9's. Venus-like and gas-giant bodies show only the shell.
- **Weather Map:** rebuilt on the GPU every few seconds from the Weather function and Climate fields, six faces of 512². It is Visual Output: no hash pins it and nothing flows back to the simulation.
- **History:** the clouds' own, never TAA's: while the camera moves the traced pixel is written whole, through its texel's centre; while it holds still, each visit's ray passes through another of the texel's 3 × 3 Scene Target pixels and blends in at 1 / min(k + 1, 9) for visit k, so after 144 Frames a texel holds their box average and edges no longer step on the buffer's grid (N10c, [#249](https://github.com/ShyRed/CaelithasEngine/issues/249)); a ghost on a still camera then fades over about nine visits instead of one. A wind carrying the clouds more than one buffer pixel a cycle writes the traced pixels whole, as while moving, since each Frame's resampling of a long-held history blurs them; the sample's 7 m/s breeze moves about a quarter of one. The rest is reprojected from the last Frame's buffer by the camera's move and turn and the wind's advance at the clouds' distance, Catmull-Rom clamped to its footprint and rescaled by the exposure's change. It restarts, tracing every pixel, on a cut, a missed Frame, or a change of area, size, body, description or Recipe. TAA then sees clouds that move less than a pixel a Frame ([temporal-aa.md](temporal-aa.md)).
- **Shadows (N10b):** a Beer shadow map of the same shell dims the sun on terrain and meshes and in the sky ambient ([sky-ambient.md](sky-ambient.md)). On Low the flat layer is the mask. Until then terrain is not dimmed under a cloud and the sky light ignores the clouds.

## Budgets

Caps inside the shares of [visual-foundation-budget.md](../research/visual-foundation-budget.md); N10a's measured cost is in [nature-results-world.md](../plans/nature-results-world.md). `RenderingSettings.Clouds` (`CloudQuality`) turns the layer off; the sample keeps it at High and Ultra:

| Preset and machine | Clouds | Other weather | Form |
| --- | --- | --- | --- |
| High, laptop RTX 3070 (115 W) | at most 1.0 ms, shadows included; N10a's low layer 0.35 ms p50 (measured); N10c's in [nature-results-world.md](../plans/nature-results-world.md) | at most 0.7 ms | volumetric low layer, 2D high layer, streak rain |
| Medium | inside the same shares | | flat layers, low and high |
| Low, AMD integrated GPU | all weather together at most 0.5 ms | | flat clouds, image-space rain |

Ultra may add a half-resolution trace, a second volumetric layer and lens drops.

## Wet and snowy surfaces

**WetLevel** and **SnowLevel** (0 to 1 per pixel) are two more inputs to the shading step in the existing materials, not new materials. Wetness darkens the albedo by Lagarde's porosity rule (porosity is one more per-`Material` scalar, defaulted from physics) and raises glossiness; puddles add a flattened normal where ground is flat and low. Snow is a world-up mask broken by noise and height. The levels come from the Gameplay wetness and snow depth fields, with a per-client decaying detail for drawn puddles. This replaces the terrain's fixed stand-in snow line with one from Climate. Building it into [materials.md](materials.md) and [terrain-materials.md](terrain-materials.md) is later work in the Weather look phase; those docs do not change yet.

## Tests

A Gpu test of cloud coverage against the Recipe (`AtmosphereTests`: seen from below, within 0.1) and, later, against the Weather Map; goldens trace every cloud pixel each Frame (`CloudsEveryPixel`); allocation-free passes; a camera pan with a wind-moved cloud shows no ghost, judged at the Camera Stops on a real GPU; budgets are logged and held in Bench, never asserted in tests.

## Open questions

- Whether the Weather Map's 512² faces are enough for storm edges at orbit.
- Several bodies with clouds share one set of noise volumes, the first drawing View's Seed: enough until a body needs its own look.
- Whether Medium needs its own preset or shares Low's flat layers.
