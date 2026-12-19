# Clouds and the look of weather

Status: designed, not built; clouds are the Nature foundation's N10 (Recipe coverage first), reading the Weather Map and the rest of the weather look arrive in the Weather look phase ([roadmap.md](roadmap.md)) · Package: `CaelithasEngine.Rendering` (passes), `CaelithasEngine.Universe` (`AtmosphereDesc` layers)

What the clouds and the wet and snowy surfaces look like, and what they may cost. The weather itself (wind, precipitation, storms) is Gameplay Output and lives in [climate-and-weather.md](climate-and-weather.md); everything here is Visual Output built from it ([ADR 0029](../adr/0029-exact-determinism-covers-gameplay-output.md)). Split out of [atmosphere-and-sky.md](atmosphere-and-sky.md), which was at its size limit. Research: [weather-rendering.md](../research/weather-rendering.md).

## Decisions at a glance

| Topic | Decision | Why |
| --- | --- | --- |
| Layers | One volumetric low layer and one 2D high layer on an Earth-like body; each body lists its own layers | Horizon's split holds at planet scale; Venus and Mars need other decks |
| Layer list | `AtmosphereDesc` holds base, top, optical thickness, colour and particle kind per layer, derived by default, overrides win ([ADR 0023](../adr/0023-physics-derives-defaults-overrides-win.md)) | Altitudes follow the Atmosphere, not fixed metres |
| Orbit | The same shell march at a coarser step; a textured shell on Low | An unrelated 2D look pops on approach |
| Input | The **Weather Map**: 6 × 512² RGBA16F (coverage, precipitation, cloud type), built on the GPU from the Gameplay fields | One input for clouds, rain, fog and wind |
| Coverage today | From a Recipe, until weather exists; N10 reads the Weather Map from then on | N10 lands before the weather core |
| History | Clouds keep their own history, not TAA's | TAA reprojects cloud pixels by the camera's turn alone, so wind-moved clouds ghost |
| Wet and snowy surfaces | WetLevel and SnowLevel per pixel, extra inputs to the existing shading step | No new materials; levels carry history |
| Budget | Inside each preset's existing share (below) | Weather adds no frame time of its own |

## Clouds

- **Shells:** each layer is a spherical shell between its base and top altitudes. Low layers are marched; high layers are textures scrolled by the wind map. Earth-like: low from the surface to about 2 km, a high layer from about 6 km. Layer lists for other bodies come with their presets, each with its Reference Set.
- **From orbit:** the same density function at a larger step, so the ground-to-space change does not pop. The limb march stays M9's. Venus-like and gas-giant bodies show only the shell.
- **Weather Map:** rebuilt on the GPU every few seconds from the Weather function and Climate fields, six faces of 512². It is Visual Output: no hash pins it and nothing flows back to the simulation.
- **History:** the cloud buffer is reprojected by its own pass (one pixel in 16 a Frame at quarter resolution), advecting by the wind map. The TAA's reactive path is not used for it ([temporal-aa.md](temporal-aa.md)).
- **Shadows:** a Beer shadow map of the same shell dims the sun on terrain and meshes and in the sky ambient ([sky-ambient.md](sky-ambient.md)). On Low the flat layer is the mask.

## Budgets

Caps inside the shares of [visual-foundation-budget.md](../research/visual-foundation-budget.md), to be measured:

| Preset and machine | Clouds | Other weather | Form |
| --- | --- | --- | --- |
| High, laptop RTX 3070 (115 W) | at most 1.0 ms, shadows included | at most 0.7 ms | volumetric low layer, 2D high layer, streak rain |
| Medium | inside the same shares | | flat layers, low and high |
| Low, AMD integrated GPU | all weather together at most 0.5 ms | | flat clouds, image-space rain |

Ultra may add a half-resolution trace, a second volumetric layer and lens drops.

## Wet and snowy surfaces

**WetLevel** and **SnowLevel** (0 to 1 per pixel) are two more inputs to the shading step in the existing materials, not new materials. Wetness darkens the albedo by Lagarde's porosity rule (porosity is one more per-`Material` scalar, defaulted from physics) and raises glossiness; puddles add a flattened normal where ground is flat and low. Snow is a world-up mask broken by noise and height. The levels come from the Gameplay wetness and snow depth fields, with a per-client decaying detail for drawn puddles. This replaces the terrain's fixed stand-in snow line with one from Climate. Building it into [materials.md](materials.md) and [terrain-materials.md](terrain-materials.md) is later work in the Weather look phase; those docs do not change yet.

## Tests

A Gpu test of cloud coverage against the Recipe and, later, against the Weather Map; allocation-free passes; a camera pan with a wind-moved cloud shows no ghost, judged at the Camera Stops on a real GPU; budgets are logged and held in Bench, never asserted in tests.

## Open questions

- Whether the Weather Map's 512² faces are enough for storm edges at orbit, measured in N10.
- Whether Medium needs its own preset or shares Low's flat layers.
